using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace DSU;

/// <summary>DSU updates itself from GitHub releases of dimexmd/dsu.</summary>
public static class SelfUpdate
{
    const string Repo = "dimexmd/dsu";

    public static Version Current =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);

    static string Meta(string key) =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value ?? "";

    /// <summary>"lite" = needs .NET 10, "full" = everything inside.</summary>
    public static string Variant => Meta("DsuVariant") is { Length: > 0 } v ? v : "lite";
    public static string Build => Meta("DsuBuild");
    public static string AssetName => Variant == "full" ? "DSU-full.exe" : "DSU.exe";

    public static string DisplayVersion
    {
        get
        {
            var v = $"{Current.Major}.{Current.Minor}.{Current.Build}";
            if (Build.StartsWith("test")) v += $" ({Build})";
            return v + (Variant == "full" ? " · full" : "");
        }
    }

    public sealed record Release(Version Version, string Tag, string? AssetUrl, string PageUrl);

    static HttpClient NewClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DSU", Current.ToString()));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    public enum CheckResult { NewVersion, UpToDate, NoReleases }

    static readonly System.Text.RegularExpressions.Regex TagVer = new(@"^v?(\d+)\.(\d+)\.(\d+)");

    /// <summary>
    /// Looks at the releases of dimexmd/dsu. With <paramref name="includeTest"/> test builds
    /// (pre-releases "vX.Y.Z-test.N") count too. Network errors are thrown.
    /// </summary>
    public static async Task<(CheckResult result, Release? release)> CheckAsync(bool includeTest, CancellationToken ct = default)
    {
        using var http = NewClient();
        var resp = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases?per_page=20", ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));

        Release? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.GetProperty("draft").GetBoolean()) continue;
            if (r.GetProperty("prerelease").GetBoolean() && !includeTest) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            var m = TagVer.Match(tag);
            if (!m.Success) continue;
            var ver = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            string? asset = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
                if (string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
                    asset = a.GetProperty("browser_download_url").GetString();
            var page = r.GetProperty("html_url").GetString() ?? $"https://github.com/{Repo}/releases";
            if (best == null || ver > best.Version) best = new Release(ver, tag, asset, page);
        }
        if (best == null) return (CheckResult.NoReleases, null);
        var cur = new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build));
        return best.Version > cur ? (CheckResult.NewVersion, best) : (CheckResult.UpToDate, null);
    }

    /// <summary>
    /// Downloads the new exe next to the current one, swaps them (a running exe can be renamed)
    /// and restarts. Returns false if the folder isn't writable — then the release page is opened.
    /// </summary>
    public static async Task<bool> ApplyAsync(Release r, CancellationToken ct = default)
    {
        var exe = Environment.ProcessPath!;
        if (r.AssetUrl == null) { OpenUrl(r.PageUrl); return false; }
        var newFile = exe + ".new";
        try
        {
            using (var http = NewClient())
            {
                http.Timeout = TimeSpan.FromMinutes(10);
                await using var s = await http.GetStreamAsync(r.AssetUrl, ct);
                await using var f = File.Create(newFile);
                await s.CopyToAsync(f, ct);
            }
            var old = exe + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            File.Move(newFile, exe);
            Process.Start(new ProcessStartInfo(exe, "--after-update") { UseShellExecute = false });
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            try { File.Delete(newFile); } catch { }
            OpenUrl(r.PageUrl);
            return false;
        }
    }

    public static void CleanupOld()
    {
        try
        {
            var old = Environment.ProcessPath + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch { }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
