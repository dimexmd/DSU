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

    public sealed record Release(Version Version, string Tag, string? AssetUrl, string PageUrl, string Notes = "", string? Digest = null);
    public enum Phase { Download, Replace, Restart }
    public record Transfer(Phase Stage, long Bytes, long Total, double Rate)
    {
        public int Percent => Total > 0 ? (int)Math.Clamp(Bytes * 100d / Total, 0, 100) : -1;
    }

    static HttpClient NewClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DSU", Current.ToString()));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    public enum CheckResult { NewVersion, UpToDate, NoReleases }

    static readonly System.Text.RegularExpressions.Regex TagVer = new(@"^v?(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?");

    /// <summary>The 4th number orders builds of one version: test.N = N, the release itself = above any test.</summary>
    const int StableRank = 1_000_000;

    static int CurrentRank =>
        Build.StartsWith("test") && int.TryParse(new string(Build.Where(char.IsDigit).ToArray()), out var n) ? n : StableRank;

    /// <summary>
    /// Looks at the releases of dimexmd/dsu. With <paramref name="includeTest"/> test builds
    /// (pre-releases "vX.Y.Z-test.N") count too. Network errors are thrown.
    /// </summary>
    public static async Task<(CheckResult result, Release? release)> CheckAsync(bool includeTest, CancellationToken ct = default)
    {
        using var http = NewClient();
        var resp = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases?per_page=100", ct);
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
            int rank = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : StableRank;
            var ver = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), rank);
            string? asset = null, digest = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
                if (string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase) &&
                    a.GetProperty("state").GetString() == "uploaded")
                {
                    asset = a.GetProperty("browser_download_url").GetString();
                    digest = a.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
                }
            // The release page appears minutes before the build uploads its files: not an update yet.
            if (asset == null) continue;
            var page = r.GetProperty("html_url").GetString() ?? $"https://github.com/{Repo}/releases";
            if (best == null || ver > best.Version) best = new Release(ver, tag, asset, page,
                r.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "", digest);
        }
        if (best == null) return (CheckResult.NoReleases, null);
        // 1.1.0-test.25 → test.26 → 1.1.0 → 1.1.1-test.1 …
        var cur = new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build), CurrentRank);
        return best.Version > cur ? (CheckResult.NewVersion, best) : (CheckResult.UpToDate, null);
    }

    /// <summary>
    /// Downloads the new exe next to the current one, swaps them (a running exe can be renamed)
    /// and restarts. Returns false if the folder isn't writable — then the release page is opened.
    /// </summary>
    public static async Task<bool> ApplyAsync(Release r, Action<Transfer> report,
        Func<Task<bool>>? confirm = null, CancellationToken ct = default)
    {
        var exe = Environment.ProcessPath!;
        if (r.AssetUrl == null) { OpenUrl(r.PageUrl); return false; }
        var newFile = exe + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            using (var http = NewClient())
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                var token = timeout.Token;
                using var resp = await http.GetAsync(r.AssetUrl, HttpCompletionOption.ResponseHeadersRead, token);
                resp.EnsureSuccessStatusCode();
                await using var input = await resp.Content.ReadAsStreamAsync(token);
                await using var file = new FileStream(newFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                await Download(input, file, resp.Content.Headers.ContentLength ?? 0, r.Digest, report, token);
            }
            if (confirm != null && !await confirm()) return false;
            ct.ThrowIfCancellationRequested();
            report(new(Phase.Replace,0,0,0));
            await Task.Run(() => Swap(exe, newFile, () =>
            {
                using var process = Process.Start(new ProcessStartInfo(exe, "--after-update") { UseShellExecute = false })
                    ?? throw new InvalidOperationException(exe);
            }));
            report(new(Phase.Restart,0,0,0));
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            OpenUrl(r.PageUrl);
            return false;
        }
        finally { try { File.Delete(newFile); } catch { } }
    }

    internal static async Task Download(Stream input, Stream output, long total, string? digest,
        Action<Transfer> report, CancellationToken ct)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var timer = Stopwatch.StartNew();
        var buf = new byte[81920];
        long done = 0, last = 0;
        int n;
        Transfer Status() => new(Phase.Download, done, total, done / Math.Max(.01, timer.Elapsed.TotalSeconds));
        while ((n = await input.ReadAsync(buf, ct)) > 0)
        {
            await output.WriteAsync(buf.AsMemory(0,n), ct);
            hash.AppendData(buf,0,n);
            done += n;
            if (timer.ElapsedMilliseconds - last >= 100)
            {
                report(Status());
                last = timer.ElapsedMilliseconds;
            }
        }
        if (done == 0 || (total > 0 && done != total)) throw new EndOfStreamException();
        if (digest?.StartsWith("sha256:",StringComparison.OrdinalIgnoreCase)==true &&
            !Convert.ToHexString(hash.GetHashAndReset()).Equals(digest[7..],StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256");
        report(Status());
    }

    internal static void Swap(string exe, string staged, Action launch)
    {
        var backup = exe + ".old";
        File.Delete(backup);
        // Windows permits renaming a running image even when replacing it in place is denied.
        File.Move(exe, backup);
        try
        {
            File.Move(staged, exe);
            launch();
        }
        catch
        {
            File.Move(backup, exe, overwrite:true);
            throw;
        }
    }

    internal static void VerifyTransfer()
    {
        var bytes = new byte[200000];
        var digest = "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        Transfer? last = null;
        using var output = new MemoryStream();
        Download(new MemoryStream(bytes),output,bytes.Length,digest,t=>last=t,default).GetAwaiter().GetResult();
        if(last?.Percent!=100 || output.Length!=bytes.Length) throw new InvalidDataException("Download");
        try
        {
            Download(new MemoryStream(bytes),Stream.Null,0,"sha256:bad",_=>{},default).GetAwaiter().GetResult();
            throw new InvalidOperationException("Bad digest accepted");
        }
        catch(InvalidDataException) { }
        var dir=Directory.CreateTempSubdirectory("DSU-test-");
        try
        {
            var target=Path.Combine(dir.FullName,"app");
            var staged=target+".new";
            File.WriteAllText(target,"old");
            File.WriteAllText(staged,"new");
            try { Swap(target,staged,()=>throw new IOException("Launch failed")); }
            catch(IOException) { }
            if(File.ReadAllText(target)!="old") throw new InvalidOperationException("Rollback");
            File.WriteAllText(staged,"new");
            Swap(target,staged,()=>{});
            if(File.ReadAllText(target)!="new" || File.ReadAllText(target+".old")!="old")
                throw new InvalidOperationException("Replace");
        }
        finally { dir.Delete(true); }
    }

    /// <summary>Deletes the previous version after an update. It may still be closing: a few tries, one second apart.</summary>
    public static void CleanupOld() => _ = Task.Run(async () =>
    {
        var old = Environment.ProcessPath + ".old";
        for (int i = 0; i < 10; i++)
        {
            try
            {
                if (File.Exists(old)) File.Delete(old);
                return;
            }
            catch { await Task.Delay(1000); }
        }
    });

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
