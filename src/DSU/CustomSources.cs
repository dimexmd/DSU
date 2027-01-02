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
    // Registry data is untrusted. Suggest a public HTTPS address without fetching it.
    internal static string? SuggestUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 500 ||
            !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback ||
            !Regex.IsMatch(uri.IdnHost, @"\A[a-z0-9.-]+\.[a-z]{2,}\z", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(uri.IdnHost, @"\.(?:localhost|internal|local|lan|home|corp|test|invalid)$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(uri.AbsolutePath, @"\.(?:exe|msi|msix|zip|bat|cmd|ps1)/?$", RegexOptions.IgnoreCase))
            return null;
        if (uri.IdnHost == "github.com")
        {
            var m = Regex.Match(uri.AbsolutePath, @"^/([\w-]+)/([\w.-]+)(?:/|$)");
            if (!m.Success) return null;
            return "https://github.com/" + m.Groups[1].Value + "/" + m.Groups[2].Value;
        }
        return "https://" + uri.IdnHost + uri.AbsolutePath;
    }

    internal static string Uncertain(List<string> versions) => versions.Count == 0
        ? Loc.T("src_none") : Loc.F("src_uncertain", string.Join(", ", versions.Take(6)));

    internal static string Review(InstalledApp app) =>
        (app.Publisher.Length > 0 ? app.Publisher + Environment.NewLine : "") +
        Loc.F("src_review", app.SuggestionProvider ?? Loc.T("src_registry"));

    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 4_000_000 };
        // some sites answer only to a normal browser
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) DSU/" + SelfUpdate.Current);
        return c;
    }

    static readonly Regex GitHubRepo = new(@"github\.com/([^/\s]+)/([^/\s#?]+)", RegexOptions.IgnoreCase);
    static readonly Regex VersionLike = new(@"(?<![\d.])\d+(?:\.\d+){1,3}(?![\d.])");

    /// <summary>Newest version from the source and the link to download it.</summary>
    public static async Task<(string? version, string url, List<string> candidates)> CheckAsync(CustomSource src, string installed, CancellationToken ct = default, string? product = null)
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
            // 404 = no releases. Anything else (rate limit, server error) is a failed check, not "no version".
            if (resp.StatusCode != System.Net.HttpStatusCode.NotFound) resp.EnsureSuccessStatusCode();
            else return (null, $"https://github.com/{owner}/{repo}/releases", new());
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var page = doc.RootElement.GetProperty("html_url").GetString() ?? $"https://github.com/{owner}/{repo}/releases";
            var v = VersionLike.Match(tag) is { Success: true } tv ? tv.Value : VersionLike.Match(name) is { Success: true } nv ? nv.Value : null;
            return (v, page, v != null ? new() { v } : new());
        }

        var html = await Http.GetStringAsync(src.Url, ct);
        return ReadPage(html, installed, src.Url, product);
    }

    internal static (string? version, string url, List<string> candidates) ReadPage(string html, string installed, string url, string? product = null)
    {
        var timeout = TimeSpan.FromMilliseconds(500);
        const RegexOptions flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        var metadata = Regex.Matches(html,
            @"[""']softwareVersion[""']\s*:\s*[""']v?(\d+(?:\.\d+){1,3})[""']", flags, timeout)
            .Select(m => m.Groups[1].Value).Distinct().Take(2).ToList();
        var text = Regex.Replace(html, @"<(script|style)\b[^>]*>[\s\S]*?</\1\s*>|<!--[\s\S]*?-->", " ", flags, timeout);
        text = System.Net.WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", " ", flags, timeout));
        var productLabel = !string.IsNullOrWhiteSpace(product) && product.Length <= 120
            ? Regex.Escape(product.Trim()) + @"\s+|" : "";
        var labels = Regex.Matches(text,
            @"\b(?:" + productLabel + @"latest version|current version|stable release|version|версия|versiunea|v)\s*[:=-]?\s*v?(\d+(?:\.\d+){1,3})(?![\d.\w-]|\s*(?:alpha|beta|rc\b|rc\d|preview|MB|GB|МБ|ГБ))", flags, timeout)
            .Select(m => m.Groups[1].Value).Distinct().Take(13).ToList();
        var candidates = metadata.Concat(labels).Concat(VersionLike.Matches(text).Select(x => x.Value))
            .Distinct().Take(12).ToList();
        var values = metadata.Concat(labels).Distinct().ToList();
        // Only explicit, unambiguous release data. Never choose the largest number on a page.
        var pick = values.Count == 1 ? Pick(values, installed) : null;
        return (pick, url, candidates);
    }

    public static string? Pick(List<string> found, string installed)
    {
        if (found.Count != 1 || !Version.TryParse(installed.TrimStart('v', 'V'), out var local) ||
            !Version.TryParse(found[0], out var remote) || remote.Major < local.Major ||
            (long)remote.Major > (long)local.Major + 5) return null;
        return found[0];
    }
}
