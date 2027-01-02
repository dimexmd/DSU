using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSU;

// The catalog supplies identifiers only. No remote expressions, executable URLs or commands.
internal static class SourceCatalog
{
    internal sealed record Rule(string Name, string Publisher, string? Repo, string? Feed, string? Winget);
    sealed record Catalog(int Schema, int Revision, Rule[] Rules);
    const string Address = "https://raw.githubusercontent.com/dimexmd/DSU/main/sources.json";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 256 * 1024
    };
    static readonly SemaphoreSlim Gate = new(1);
    static readonly Regex Repository = new(@"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z");
    static readonly StringComparer Eq = StringComparer.OrdinalIgnoreCase;
    static readonly string CachePath = Path.Combine(Settings.DataDir, "sources.json");
    static DateTime nextCheck;
    static Catalog current = Load();

    static Catalog Parse(byte[] bytes)
    {
        var catalog = JsonSerializer.Deserialize<Catalog>(bytes, Json);
        if (catalog is not { Schema: 1, Revision: > 0, Rules.Length: > 0 and <= 1000 } ||
            catalog.Rules.Any(r => r == null || string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 120 ||
                string.IsNullOrWhiteSpace(r.Publisher) || r.Publisher.Length > 160 || (r.Feed != null
                    ? r.Repo != null || !PublisherFeeds.All.ContainsKey(r.Feed)
                    : !Repository.IsMatch(r.Repo ?? ""))) ||
            catalog.Rules.DistinctBy(r => r.Name + "\n" + r.Publisher, Eq).Count() != catalog.Rules.Length)
            throw new InvalidDataException();
        return catalog;
    }

    static Catalog Load()
    {
        using var stream = typeof(SourceCatalog).Assembly.GetManifestResourceStream("DSU.sources.json")!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var builtIn = Parse(buffer.ToArray());
        try
        {
            var file = new FileInfo(CachePath);
            if (file.Exists && file.Length <= 256 * 1024)
            {
                var saved = Parse(File.ReadAllBytes(CachePath));
                if (saved.Revision >= builtIn.Revision && file.LastWriteTimeUtc <= DateTime.UtcNow)
                    nextCheck = file.LastWriteTimeUtc.AddDays(1);
                if (saved.Revision > builtIn.Revision) return saved;
            }
        }
        catch { /* Ignore incomplete local copies. */ }
        return builtIn;
    }

    internal static async Task RefreshAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (DateTime.UtcNow < nextCheck) return;
            var bytes = await Http.GetByteArrayAsync(Address, ct);
            var update = Parse(bytes);
            if (update.Revision < current.Revision) throw new InvalidDataException();
            ct.ThrowIfCancellationRequested();
            if (update.Revision > current.Revision) current = update;
            var temp = CachePath + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, CachePath, true);
            }
            finally { File.Delete(temp); }
            nextCheck = DateTime.UtcNow.AddDays(1);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { nextCheck = DateTime.UtcNow.AddHours(1); }
        finally { Gate.Release(); }
    }

    internal static string? Match(InstalledApp app)
    {
        if (app.Scope is not (InstallScope.Machine or InstallScope.User) || app.SupportEnded ||
            !Regex.IsMatch(app.Version, @"\Av?\d+(?:\.\d+){1,3}\z")) return null;
        // Preserve edition labels and runtime branches. Never match by a partial title.
        string name = Regex.Replace(app.Name, @" (?:(?:\(?(?:x64|x86|arm64|32-bit|64-bit|64-разрядная)\)?)|\(x64 edition\))$",
            "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        name = Regex.Replace(name, @"^K-Lite Codec Pack [\d.]+ Full$", "K-Lite Codec Pack Full");
        name = Regex.Replace(name, @"^(Microsoft (?:Windows Desktop|ASP.NET Core) Runtime) (?:- )?10\.0\.\d+$", "$1 10.0");
        var match = Regex.Match(name, @"^(.*?) (?:version |v)?(\d+(?:\.\d+){1,3})$");
        if (match.Success && !name.EndsWith(" Runtime 10.0", StringComparison.Ordinal) &&
            Classifier.CompareVersions(match.Groups[2].Value, app.Version) == 0)
            name = match.Groups[1].Value;
        var rule = current.Rules.FirstOrDefault(r => Eq.Equals(name, r.Name) &&
            (Eq.Equals(app.Publisher, r.Publisher) || (r.Winget != null && Eq.Equals(app.WingetId, r.Winget))));
        if (rule?.Feed is "desktop10" or "asp10" && !app.Version.StartsWith("10.0.")) return null;
        if (rule?.Feed is "chrome" or "edge" or "vlc" or "rar")
        {
            var arch = app.PackageArchitecture ?? Regex.Match(app.Name.ToLowerInvariant(),
                @"\b(x64|x86|arm64|64-bit|32-bit|64-разрядная)\b").Value;
            if (arch is "64-bit" or "64-разрядная") arch = "x64";
            if (arch == "32-bit") arch = "x86";
            if (arch == "x64") return rule.Feed;
            if (rule.Feed == "rar" || arch is not ("x86" or "arm64")) return null;
            return rule.Feed + "-" + arch;
        }
        return rule?.Feed ?? rule?.Repo;
    }

    internal static string Label(string key) => PublisherFeeds.All.TryGetValue(key, out var feed) ? feed.Label : "GitHub";

    internal static string? ReleasePage(string key) =>
        PublisherFeeds.All.TryGetValue(key, out var feed) ? feed.Page ?? feed.Url :
        Repository.IsMatch(key) ? $"https://github.com/{key}/releases/latest" : null;

    static async Task<HttpResponseMessage> AskAsync(Uri address, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd("DIMEX-Software-Updater/1.0");
        return await Http.SendAsync(request, ct);
    }

    internal static async Task<string?> LatestAsync(string repo, CancellationToken ct)
    {
        if (!Repository.IsMatch(repo)) return null;
        var address = new Uri($"https://api.github.com/repos/{repo}/releases/latest");
        using var first = await AskAsync(address, ct);
        // A renamed or moved repository answers with its new address. Follow it once, inside api.github.com only.
        var moved = (int)first.StatusCode is 301 or 302 or 307 or 308 && first.Headers.Location is { } to ? new Uri(address, to) : null;
        using var second = moved is { Scheme: "https", Host: "api.github.com" } ? await AskAsync(moved, ct) : null;
        var response = second ?? first;
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        var m = Regex.Match(tag, @"\A(?:v|release-)?(\d+(?:\.\d+){1,3})(?:rel)?\z", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }
}
