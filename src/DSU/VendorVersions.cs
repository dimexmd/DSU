using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSU;

// Release numbers are informational. Never turn a vendor page into an installer.
internal static class VendorVersions
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 4_000_000 };
    const string TeamViewer = "https://www.teamviewer.com/en/download/windows/";
    const string Mozilla = "https://product-details.mozilla.org/1.0/";

    static string? Product(InstalledApp app)
    {
        if (app.Scope == InstallScope.Portable || app.SupportEnded ||
            !Regex.IsMatch(app.Version, @"^\d+(\.\d+){1,3}$")) return null;
        if (app.Name.Equals("TeamViewer", StringComparison.OrdinalIgnoreCase) &&
            app.Version.StartsWith("15.", StringComparison.Ordinal)) return "TeamViewer";
        // Match stable localized builds only. ESR, Developer Edition and beta use other channels.
        var m = Regex.Match(app.Name, @"^(?:Mozilla )?(Firefox|Thunderbird)(?: \((?:x86|x64|arm64)(?: [a-z-]+)?\))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        return m.Groups[1].Value.Equals("Firefox", StringComparison.OrdinalIgnoreCase) ? "Firefox" : "Thunderbird";
    }

    static async Task<string?> Fetch(string product, Dictionary<string, Task<string>> pages, CancellationToken ct)
    {
        if (PublisherFeeds.All.TryGetValue(product, out var feed))
        {
            Task<string> request;
            lock (pages)
            {
                if (!pages.TryGetValue(feed.Url, out request!))
                    pages[feed.Url] = request = Http.GetStringAsync(feed.Url, ct);
            }
            return PublisherFeeds.Read(product, await request);
        }
        if (product.Contains('/')) return await SourceCatalog.LatestAsync(product, ct);
        if (product == "TeamViewer")
        {
            var html = (await Http.GetStringAsync(TeamViewer, ct)).Replace("\\\"", "\"");
            var match = Regex.Match(html, @"""versionNumber""\s*:\s*\{\s*""value""\s*:\s*""(15\.\d+\.\d+)""\s*\}\s*,\s*""downloadItemsList""");
            return match.Success ? match.Groups[1].Value : null;
        }
        var url = Mozilla + product.ToLowerInvariant() + "_versions.json";
        using var json = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
        var version = json.RootElement.GetProperty("LATEST_" + product.ToUpperInvariant() + "_VERSION").GetString();
        return version != null && Regex.IsMatch(version, @"^\d+\.\d+(\.\d+)?$") ? version : null;
    }

    static readonly SemaphoreSlim Slots = new(4);

    internal static async Task<ScanStatus> CheckAsync(IEnumerable<InstalledApp> apps, CancellationToken ct,
        IReadOnlyList<InstalledApp>? previous = null, CheckReport? report = null, bool force = false)
    {
        var candidates = apps.ToArray();
        if (candidates.Length == 0) return ScanStatus.Skipped;
        await SourceCatalog.RefreshAsync(ct);
        var groups = candidates.GroupBy(a => Product(a) ?? SourceCatalog.Match(a))
            .Where(g => g.Key != null).ToArray();
        if (groups.Length == 0) return ScanStatus.Skipped;

        var pages = new Dictionary<string, Task<string>>();
        var failures = new string?[groups.Length];
        var results = await Task.WhenAll(groups.Select(async (group, index) =>
        {
            var key = group.Key!;
            var repo = key.Contains('/') || PublisherFeeds.All.ContainsKey(key) ? key : null;
            var last = previous?.FirstOrDefault(a => a.VendorVersion != null && (a.VendorKey ?? Product(a)) == key);
            var (lastVersion, lastChecked) = (last?.VendorVersion, last?.VendorCheckedUtc ?? default);
            var saved = !force && lastChecked <= DateTime.UtcNow &&
                DateTime.UtcNow - lastChecked < TimeSpan.FromHours(6) ? last : null;
            var version = saved == null ? null : lastVersion;
            if (version == null)
            {
                await Slots.WaitAsync(ct);
                try
                {
                    version = await Fetch(key, pages, ct);
                    if (version == null) failures[index] = Loc.T("vendor_parse");
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    failures[index] = ex switch
                    {
                        OperationCanceledException => Loc.T("vendor_timeout"),
                        HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
                        HttpRequestException => Loc.T("vendor_network"),
                        JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException =>
                            Loc.T("vendor_parse"),
                        _ => ex.GetType().Name
                    };
                }
                finally { Slots.Release(); }
            }
            ct.ThrowIfCancellationRequested();
            // The site didn't answer: keep the last known version, with its old time, so the next check asks again.
            var shown = version ?? lastVersion;
            var checkedUtc = version == null && lastVersion != null || saved != null ? lastChecked : DateTime.UtcNow;
            foreach (var app in group)
            {
                // AIDA64's registry entry may omit the build component.
                app.VendorVersion = key == "aida" && shown != null && app.Version.Count(c => c == '.') == 1
                    ? string.Join(".", shown.Split('.').Take(2)) : shown;
                app.VendorKey = repo;
                app.VendorCheckedUtc = checkedUtc;
            }
            return version == null ? ScanStatus.Error : saved == null ? ScanStatus.Finished : ScanStatus.Cached;
        }));
        var issues = groups.Select((group, i) => failures[i] == null ? null :
            $"{group.First().Name} — {failures[i]}").OfType<string>().ToArray();
        report?.SetVendorDetails(results.Length, issues);
        return issues.Length == results.Length ? ScanStatus.Error :
            issues.Length > 0 ? ScanStatus.Partial :
            results.All(s => s == ScanStatus.Cached) ? ScanStatus.Cached : ScanStatus.Finished;
    }

    internal static ProgramRow? Offer(InstalledApp app)
    {
        if (app.VendorVersion is not { Length: > 0 } version ||
            Classifier.CompareVersions(version, app.BundleVersion ?? app.Version) <= 0) return null;
        if (app.VendorKey is { } repo && SourceCatalog.Match(app) == repo)
            return new ProgramRow
            {
                App = app, Name = app.Name, WebVersion = version, SourceText = SourceCatalog.Label(repo),
                Status = Classifier.IsSelfUpdatingName(app.Name) ? RowStatus.SelfUpdate : RowStatus.WebUpdate,
                WebUrl = SourceCatalog.ReleasePage(repo)
            };
        if (Product(app) is not { } product) return null;
        return new ProgramRow
        {
            App = app, Name = app.Name, WebVersion = version, SourceText = product == "TeamViewer" ? product : "Mozilla",
            Status = product == "TeamViewer" ? RowStatus.WebUpdate : RowStatus.SelfUpdate,
            WebUrl = app.Scope == InstallScope.Store ? null : product switch
            {
                "TeamViewer" => TeamViewer,
                "Firefox" => "https://www.mozilla.org/firefox/releases/",
                _ => "https://www.thunderbird.net/thunderbird/releases/"
            }
        };
    }
}
