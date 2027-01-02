using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSU;

// Display Catalog describes published packages. Store decides rollout and entitlement.
internal static class StoreCatalog
{
    static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        BaseAddress = new Uri("https://displaycatalog.mp.microsoft.com/v7.0/products/"),
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 8 * 1024 * 1024
    };

    public static async Task ScanAsync(IEnumerable<InstalledApp> apps, CancellationToken cancellation = default)
    {
        var packages = apps.Where(a => a.Scope == InstallScope.Store && !a.IsWingetSource && !a.RetiredStoreApp).ToArray();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await Parallel.ForEachAsync(packages,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = budget.Token },
                async (app, ct) =>
                {
                    var version = await CheckAsync(app, ct);
                    if (version != null || !NoAnswer(app.CatalogDiagnostic)) app.CatalogVersion = version;
                });
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested) { }
        cancellation.ThrowIfCancellationRequested();
        foreach (var app in packages) app.CatalogDiagnostic ??= "scan:timeout";
        try
        {
            var lines = packages.Select(a => $"{a.PackageFamilyName} app={a.Version} bundle={a.BundleVersion ?? "-"} arch={a.PackageArchitecture} catalog={a.CatalogVersion ?? "-"} result={a.CatalogDiagnostic ?? "budget"}");
            var header = $"{DateTimeOffset.Now:O} DSU={SelfUpdate.DisplayVersion} Windows={Environment.OSVersion.Version} market={RegionInfo.CurrentRegion.TwoLetterISORegionName}";
            await File.WriteAllLinesAsync(Path.Combine(Settings.DataDir, "store-catalog.txt"), lines.Prepend(header));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static async Task<string?> CheckAsync(InstalledApp app, CancellationToken ct = default)
    {
        app.CatalogDiagnostic = "metadata";
        if (app.PackageFamilyName is not { Length: > 0 } family ||
            !Version.TryParse(app.BundleVersion ?? app.Version, out var installed)) return null;
        var stage = "lookup";
        try
        {
            var market = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var options = $"market={Uri.EscapeDataString(market)}&languages=en-US";
            using var lookup = JsonDocument.Parse(await Client.GetByteArrayAsync(
                $"lookup?alternateId=PackageFamilyName&Value={Uri.EscapeDataString(family)}&{options}", ct));
            app.CatalogDiagnostic = "no-unique-product";
            var ids = lookup.RootElement.GetProperty("BigIds");
            if (ids.GetArrayLength() != 1 || ids[0].GetString() is not { } id ||
                !Regex.IsMatch(id, "^[a-zA-Z0-9]{12,14}$")) return null;
            stage = "product";
            using var product = JsonDocument.Parse(await Client.GetByteArrayAsync($"{id}?{options}", ct));
            stage = "parse";
            var latest = SelectVersion(product.RootElement, family, app.BundleVersion != null,
                app.PackageArchitecture, Environment.OSVersion.Version, installed.Major);
            if (latest == null)
            {
                var bundle = app.BundleVersion == null
                    ? SelectVersion(product.RootElement, family, true, app.PackageArchitecture, Environment.OSVersion.Version) : null;
                app.CatalogDiagnostic = bundle == null ? "no-compatible-package" : $"missing-bundle:{bundle}";
            }
            else app.CatalogDiagnostic = latest < installed ? $"older:{latest}" : "ok";
            return latest?.ToString();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            app.CatalogDiagnostic = stage + ":" + (ex switch
            {
                HttpRequestException h => h.StatusCode?.ToString() ?? h.HttpRequestError.ToString(),
                OperationCanceledException => "timeout",
                _ => ex.GetType().Name
            });
            return null;
        }
    }

    /// <summary>The Store catalog could not be reached (no network, timeout, server error): the last known version stays.</summary>
    internal static bool NoAnswer(string? diagnostic) => diagnostic != null &&
        Regex.IsMatch(diagnostic, "^(?:lookup|product|scan):") && !diagnostic.EndsWith(":NotFound", StringComparison.Ordinal);

    internal static bool IsRealtek(string? family) =>
        string.Equals(family, "RealtekSemiconductorCorp.RealtekAudioControl_dt26b99r8h8gj", StringComparison.OrdinalIgnoreCase);

    internal static Version? SelectVersion(JsonElement root, string family, bool bundle, string? arch, Version os, int? installedMajor = null)
    {
        if (string.IsNullOrEmpty(arch)) return null;
        long windows = ((long)os.Major << 48) | ((long)os.Minor << 32) | ((long)os.Build << 16) | (long)Math.Max(0, os.Revision);
        Version? best = null;
        long bestRank = -1;
        foreach (var entry in root.GetProperty("Product").GetProperty("DisplaySkuAvailabilities").EnumerateArray())
        {
            var sku = entry.GetProperty("Sku");
            if (sku.GetProperty("SkuType").GetString() != "full" ||
                !sku.GetProperty("Properties").TryGetProperty("Packages", out var packages) ||
                packages.ValueKind != JsonValueKind.Array) continue;
            foreach (var p in packages.EnumerateArray())
            {
                if (!p.TryGetProperty("PackageFamilyName", out var name) ||
                    !family.Equals(name.GetString(), StringComparison.OrdinalIgnoreCase) ||
                    !p.TryGetProperty("PackageFullName", out var full) || full.GetString()?.Split('_') is not { Length: 5 } parts ||
                    (bundle ? parts[3] != "~" : parts[3] != "") ||
                    !Version.TryParse(parts[1], out var v) || v.Revision < 0 ||
                    (installedMajor.HasValue && IsRealtek(family) && v.Major != installedMajor.Value) ||
                    !p.TryGetProperty("Architectures", out var architectures) ||
                    !architectures.EnumerateArray().Any(a => arch.Equals(a.GetString(), StringComparison.OrdinalIgnoreCase)) ||
                    !p.TryGetProperty("PlatformDependencies", out var platforms) ||
                    !platforms.EnumerateArray().Any(d =>
                        d.GetProperty("PlatformName").GetString() is "Windows.Desktop" or "Windows.Universal" &&
                        d.GetProperty("MinVersion").TryGetInt64(out var min) && min <= windows)) continue;
                // Publishers can switch from year-based versions to smaller numbers.
                // Prefer Store rank among compatible packages, then version for ties.
                long rank = p.TryGetProperty("PackageRank", out var field) &&
                    long.TryParse(field.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                    ? value : 0;
                if (rank > bestRank || (rank == bestRank && v > best))
                {
                    bestRank = rank;
                    best = v;
                }
            }
        }
        return best;
    }
}
