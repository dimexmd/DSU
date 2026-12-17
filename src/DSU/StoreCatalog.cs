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

    public static async Task ScanAsync(IEnumerable<InstalledApp> apps)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            await Parallel.ForEachAsync(apps.Where(a => a.Scope == InstallScope.Store),
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = budget.Token },
                async (app, ct) => await CheckAsync(app, ct));
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested) { }
    }

    public static async Task<string?> CheckAsync(InstalledApp app, CancellationToken ct = default)
    {
        if (app.PackageFamilyName is not { Length: > 0 } family ||
            !Version.TryParse(app.BundleVersion ?? app.Version, out var installed)) return null;
        try
        {
            var market = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var options = $"market={Uri.EscapeDataString(market)}&languages=en-US";
            using var lookup = JsonDocument.Parse(await Client.GetByteArrayAsync(
                $"lookup?alternateId=PackageFamilyName&Value={Uri.EscapeDataString(family)}&{options}", ct));
            var ids = lookup.RootElement.GetProperty("BigIds");
            if (ids.GetArrayLength() != 1 || ids[0].GetString() is not { } id ||
                !Regex.IsMatch(id, "^[a-zA-Z0-9]{12,14}$")) return null;
            using var product = JsonDocument.Parse(await Client.GetByteArrayAsync($"{id}?{options}", ct));
            var latest = SelectVersion(product.RootElement, family, app.BundleVersion != null,
                app.PackageArchitecture, Environment.OSVersion.Version);
            return latest != null && latest >= installed ? latest.ToString() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
    }

    internal static Version? SelectVersion(JsonElement root, string family, bool bundle, string? arch, Version os)
    {
        if (string.IsNullOrEmpty(arch)) return null;
        long windows = ((long)os.Major << 48) | ((long)os.Minor << 32) | ((long)os.Build << 16) | (long)Math.Max(0, os.Revision);
        Version? best = null;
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
                    !p.TryGetProperty("Architectures", out var architectures) ||
                    !architectures.EnumerateArray().Any(a => arch.Equals(a.GetString(), StringComparison.OrdinalIgnoreCase)) ||
                    !p.TryGetProperty("PlatformDependencies", out var platforms) ||
                    !platforms.EnumerateArray().Any(d =>
                        d.GetProperty("PlatformName").GetString() is "Windows.Desktop" or "Windows.Universal" &&
                        d.GetProperty("MinVersion").TryGetInt64(out var min) && min <= windows)) continue;
                if (best == null || v > best) best = v;
            }
        }
        return best;
    }
}
