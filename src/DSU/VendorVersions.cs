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

    static async Task<string?> Fetch(string product, CancellationToken ct)
    {
        try
        {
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
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    internal static async Task<ScanStatus> CheckAsync(IEnumerable<InstalledApp> apps, CancellationToken ct)
    {
        var groups = apps.GroupBy(Product).Where(g => g.Key != null).ToArray();
        if (groups.Length == 0) return ScanStatus.Skipped;
        var results = await Task.WhenAll(groups.Select(async group =>
        {
            var version = await Fetch(group.Key!, ct);
            foreach (var app in group) app.VendorVersion = version;
            return version != null;
        }));
        return results.All(ok => ok) ? ScanStatus.Finished : ScanStatus.Error;
    }

    internal static ProgramRow? Offer(InstalledApp app)
    {
        if (app.VendorVersion is not { Length: > 0 } version || Product(app) is not { } product ||
            Classifier.CompareVersions(version, app.BundleVersion ?? app.Version) <= 0) return null;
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
