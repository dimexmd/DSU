using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSU;

/// <summary>User's own source for a program no catalog knows: a GitHub repository or a web page.</summary>
public sealed class CustomSource
{
    /// <summary>"github" or "page".</summary>
    public string Kind { get; set; } = "page";
    public string Url { get; set; } = "";
}

public static class CustomSources
{
    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        // some sites answer only to a normal browser
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) DSU/" + SelfUpdate.Current);
        return c;
    }

    static readonly Regex GitHubRepo = new(@"github\.com/([^/\s]+)/([^/\s#?]+)", RegexOptions.IgnoreCase);
    static readonly Regex VersionLike = new(@"(?<![\d.])\d+(?:\.\d+){1,3}(?![\d.])");

    /// <summary>Newest version from the source and the link to download it.</summary>
    public static async Task<(string? version, string url, List<string> candidates)> CheckAsync(CustomSource src, string installed, CancellationToken ct = default)
    {
        if (src.Kind == "github")
        {
            var m = GitHubRepo.Match(src.Url);
            if (!m.Success) return (null, src.Url, new());
            var owner = m.Groups[1].Value;
            var repo = m.Groups[2].Value.Replace(".git", "");
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/releases/latest");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return (null, $"https://github.com/{owner}/{repo}/releases", new());
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var page = doc.RootElement.GetProperty("html_url").GetString() ?? $"https://github.com/{owner}/{repo}/releases";
            var v = VersionLike.Match(tag) is { Success: true } tv ? tv.Value : VersionLike.Match(name) is { Success: true } nv ? nv.Value : null;
            return (v, page, v != null ? new() { v } : new());
        }

        var html = await Http.GetStringAsync(src.Url, ct);
        var text = Regex.Replace(html, @"<script[\s\S]*?</script>|<style[\s\S]*?</style>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", " ");
        var all = VersionLike.Matches(text).Select(x => x.Value).Distinct().ToList();
        var pick = Pick(all, installed);
        return (pick, src.Url, all.OrderByDescending(x => x, Comparer<string>.Create(Classifier.CompareVersions)).Take(12).ToList());
    }

    /// <summary>
    /// The newest number that looks like the installed version: same count of parts and the same
    /// first number (or a bigger one), so dates, sizes and phone numbers on the page are skipped.
    /// </summary>
    public static string? Pick(List<string> found, string installed)
    {
        int parts = installed.Count(c => c == '.') + 1;
        long major = long.TryParse(Regex.Match(installed, @"\d+").Value, out var mj) ? mj : -1;
        IEnumerable<string> c = found;
        if (installed.Length > 0)
        {
            var same = found.Where(v => v.Count(ch => ch == '.') + 1 == parts).ToList();
            if (same.Count > 0) c = same;
            if (major >= 0)
            {
                var near = c.Where(v => long.TryParse(v.Split('.')[0], out var m0) && m0 >= major && m0 <= major + 5).ToList();
                if (near.Count > 0) c = near;
            }
        }
        return c.OrderByDescending(x => x, Comparer<string>.Create(Classifier.CompareVersions)).FirstOrDefault();
    }
}
