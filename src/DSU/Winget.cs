using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSU;

public static class Winget
{
    static string? _path;

    /// <summary>winget.exe location: PATH or the WindowsApps alias.</summary>
    public static string? FindExe()
    {
        if (_path != null && File.Exists(_path)) return _path;
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(alias)) return _path = alias;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "winget.exe");
                if (File.Exists(p)) return _path = p;
            }
            catch { }
        }
        return null;
    }

    /// <summary>"winget settings export" says that skipping the installer hash check is not allowed.</summary>
    internal static bool HashOverrideOff(string export) =>
        Regex.IsMatch(export, "\"InstallerHashOverride\"\\s*:\\s*false", RegexOptions.IgnoreCase);

    /// <param name="onSegment">Called for every piece of output between \r / \n — winget redraws its
    /// progress bar with \r, so this is how download progress is seen.</param>
    public static Task<(int code, string output)> RunAsync(string args, TimeSpan timeout,
        CancellationToken ct = default, Action<string>? onSegment = null) =>
        RunExeAsync(FindExe() ?? throw new FileNotFoundException("winget"), args, timeout, ct, onSegment);

    /// <summary>Runs a console tool hidden (winget, choco) and returns its exit code and output.</summary>
    public static async Task<(int code, string output)> RunExeAsync(string exe, string args, TimeSpan timeout,
        CancellationToken ct = default, Action<string>? onSegment = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = new Process { StartInfo = psi };
        var sb = new StringBuilder();
        p.Start();

        var readOut = Task.Run(async () =>
        {
            var buf = new char[2048];
            var seg = new StringBuilder();
            int n;
            while ((n = await p.StandardOutput.ReadAsync(buf, 0, buf.Length)) > 0)
            {
                lock (sb) sb.Append(buf, 0, n);
                if (onSegment == null) continue;
                for (int i = 0; i < n; i++)
                {
                    char c = buf[i];
                    if (c == '\r' || c == '\n')
                    {
                        if (seg.Length > 0) { try { onSegment(seg.ToString()); } catch { } seg.Clear(); }
                    }
                    else seg.Append(c);
                }
            }
        });
        var readErr = Task.Run(async () =>
        {
            var e = await p.StandardError.ReadToEndAsync();
            lock (sb) sb.Append(e);
        });

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        int code;
        try
        {
            await p.WaitForExitAsync(cts.Token);
            code = p.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            code = TimeoutCode;
        }
        try { await Task.WhenAll(readOut, readErr).WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        lock (sb) return (code, sb.ToString());
    }

    public static async Task<string?> GetVersionAsync()
    {
        try
        {
            var (code, output) = await RunAsync("--version", TimeSpan.FromSeconds(20));
            return code == 0 ? output.Trim() : null;
        }
        catch { return null; }
    }

    internal const string UserContextError = "0x8A15007D";
    public const int TimeoutCode = -1;

    const string Common = "--accept-source-agreements --disable-interactivity";

    public const string Store = "msstore";

    public static async Task<(bool Success, List<WingetEntry> Rows)> StoreUpgradesAsync(CancellationToken ct)
    {
        var (code, output) = await RunAsync($"upgrade --source {Store} --include-unknown {Common}", TimeSpan.FromMinutes(5), ct);
        SaveLast("winget-store.txt", output);
        // With one source winget can omit the Source column.
        return (code == 0, ParseTable(output, storeOnly: true)
            .Where(e => e.Available.Length > 0 && Regex.IsMatch(e.Id, "^[A-Za-z0-9]{12,14}$")).ToList());
    }

    public static async Task<List<WingetEntry>> GetUpgradesAsync(CancellationToken ct, Action? failed=null)
    {
        var (code, output) = await RunAsync($"upgrade --include-unknown {Common}", TimeSpan.FromMinutes(5), ct);
        ct.ThrowIfCancellationRequested();
        // "Nothing to update" is an answer, not a failure.
        if(code is not (0 or E_NO_APPLICABLE or E_NOT_INSTALLED)) failed?.Invoke();
        SaveLast("winget-upgrade.txt", output);
        return ParseTable(output).Where(e => e.Id.Length > 0 && e.Available.Length > 0).ToList();
    }

    /// <summary>"winget list" for one program: by exact id, or by name.</summary>
    public static async Task<List<WingetEntry>> ListOneAsync(string? id, string name, CancellationToken ct = default)
    {
        var filter = id != null ? $"--id \"{id}\" --exact" : $"--name \"{name.Replace("\"", "")}\"";
        var (_, output) = await RunAsync($"list {filter} {Common}", TimeSpan.FromMinutes(2), ct);
        return ParseTable(output);
    }

    public static async Task<List<WingetEntry>> GetListAsync(CancellationToken ct, Action? failed=null)
    {
        var (code, output) = await RunAsync($"list {Common}", TimeSpan.FromMinutes(5), ct);
        ct.ThrowIfCancellationRequested();
        if(code!=0) failed?.Invoke();
        SaveLast("winget-list.txt", output);
        return ParseTable(output);
    }

    /// <summary>Keeps winget's answer from the last check in the data folder (one small file, overwritten each time),
    /// so a program DSU missed can be looked up there.</summary>
    static void SaveLast(string file, string output)
    {
        try { File.WriteAllText(Path.Combine(Settings.DataDir, file), output); } catch { }
    }

    /// <summary>Full package ids (the table view cuts long ids with "…").</summary>
    public static async Task<List<string>> GetExportIdsAsync(CancellationToken ct)
    {
        var ids = new List<string>();
        var file = Path.Combine(Path.GetTempPath(), $"dsu-export-{Environment.ProcessId}.json");
        try
        {
            await RunAsync($"export -o \"{file}\" {Common}", TimeSpan.FromMinutes(5), ct);
            if (!File.Exists(file)) return ids;
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
            if (doc.RootElement.TryGetProperty("Sources", out var sources))
                foreach (var s in sources.EnumerateArray())
                    if (s.TryGetProperty("Packages", out var pk))
                        foreach (var p in pk.EnumerateArray())
                            if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is { Length: > 0 } v)
                                ids.Add(v);
        }
        catch { }
        finally { try { File.Delete(file); } catch { } }
        return ids;
    }

    /// <summary>
    /// Parses winget's text table. Headers are localized, so columns are found by position:
    /// Name, Id, Version, [Available], Source.
    /// </summary>
    public static List<WingetEntry> ParseTable(string text, bool storeOnly = false)
    {
        var res = new List<WingetEntry>();
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Select(l => { var i = l.LastIndexOf('\r'); return i >= 0 ? l[(i + 1)..] : l; })
            .ToList();
        int dash = lines.FindIndex(l => l.Trim().Length > 10 && l.Trim().All(c => c == '-'));
        if (dash < 1) return res;

        var header = lines[dash - 1];
        var cols = Regex.Matches(header, @"\S+").Select(m => m.Index).ToList();
        if (cols.Count < 4) return res;
        bool hasAvailable = storeOnly || cols.Count >= 5;

        for (int i = dash + 1; i < lines.Count; i++)
        {
            var l = lines[i];
            if (string.IsNullOrWhiteSpace(l)) break;          // end of the first table
            if (l.Length <= cols[1]) continue;                // footer line
            string Col(int c)
            {
                if (c >= cols.Count) return "";
                int s = cols[c];
                if (s >= l.Length) return "";
                int e = c + 1 < cols.Count ? Math.Min(cols[c + 1], l.Length) : l.Length;
                return l[s..e].Trim();
            }
            var e = new WingetEntry
            {
                Name = Col(0),
                Id = Col(1),
                Version = Col(2),
                Available = hasAvailable ? Col(3) : "",
                Source = storeOnly ? Store : hasAvailable ? Col(4) : Col(3),
            };
            if (e.Id.Length == 0 || e.Name.Length == 0) continue;
            res.Add(e);
        }
        return res;
    }

    /// <summary>Search by name: Name, Id, Version of the best matches.</summary>
    public static async Task<List<WingetEntry>> SearchAsync(string name, CancellationToken ct = default)
    {
        var (_, output) = await RunAsync($"search --name \"{name.Replace("\"", "")}\" --source winget {Common}", TimeSpan.FromMinutes(2), ct);
        return ParseTable(output).Select(e => new WingetEntry { Name = e.Name, Id = e.Id, Version = e.Version, Source = "winget" })
            .Where(e => !e.Id.EndsWith('…')).Take(15).ToList();
    }

    static readonly Regex ShowVersion = new(@"^\s*(?:Version|Версия|Versiune)\s*:\s*(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>Newest version of a package in winget, or null.</summary>
    public static async Task<string?> LatestVersionAsync(string id, CancellationToken ct = default)
    {
        var (code, output) = await RunAsync($"show --id \"{id}\" --exact --source winget {Common}", TimeSpan.FromMinutes(2), ct);
        if (code != 0) return null;
        var m = ShowVersion.Match(output);
        return m.Success ? m.Groups[1].Value : null;
    }

    static readonly Regex UrlLine = new(@"^\s*([^:\r\n]{2,60}?)\s*:\s*(https?://\S+)", RegexOptions.Multiline);

    // Resolve one exact package only. Never pass free-form registry text as command options.
    internal static async Task<string?> PublisherSiteAsync(InstalledApp app)
    {
        string query;
        if (app.WingetId is { } id && Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9.+_-]{1,150}\z"))
            query = $"--id \"{id}\"";
        else if (Regex.IsMatch(app.Name, @"\A[\p{L}\d][\p{L}\d ._()+&'-]{1,119}\z"))
            query = $"--name \"{app.Name}\"";
        else return null;
        try
        {
            var (code, output) = await RunAsync($"show {query} --exact --source winget {Common}", TimeSpan.FromSeconds(8));
            if (code != 0) return null;
            var fields = UrlLine.Matches(output);
            foreach (var labels in new[] { @"homepage|home page|домашняя страница|pagina principală|pagină de pornire|package url|url пакета",
                @"publisher url|url издателя|url-адрес издателя|url editor" })
                foreach (Match field in fields)
                    if (Regex.IsMatch(field.Groups[1].Value.Trim(), "^(" + labels + ")$", RegexOptions.IgnoreCase) &&
                        CustomSources.SuggestUrl(field.Groups[2].Value) is { } url) return url;
        }
        catch (Exception) { /* Keep the manual editor available when winget is offline. */ }
        return null;
    }

    /// <summary>Readable "winget show" text: from the "Found …" line on, without progress noise.</summary>
    public static async Task<string> ShowAsync(string id, CancellationToken ct = default)
    {
        var (code, output) = await RunAsync($"show --id \"{id}\" --exact {Common}", TimeSpan.FromMinutes(2), ct);
        if (code != 0) return "";
        var lines = output.Replace("\r\n", "\n").Split('\n')
            .Select(l => { var i = l.LastIndexOf('\r'); return i >= 0 ? l[(i + 1)..] : l; })
            .Where(l => l.Trim().Length > 1 && !l.Trim().All(c => c is '-' or '\\' or '|' or '/' or ' ' or '█' or '▒'))
            .ToList();
        return string.Join("\r\n", lines);
    }

    /// <summary>"Что нового": release notes link of the package, else its homepage.</summary>
    public static async Task<string?> ReleaseNotesUrlAsync(string id, CancellationToken ct = default)
    {
        var (code, output) = await RunAsync($"show --id \"{id}\" --exact --source winget {Common}", TimeSpan.FromMinutes(2), ct);
        if (code != 0) return null;
        var urls = UrlLine.Matches(output).Select(m => (label: m.Groups[1].Value.ToLowerInvariant(), url: m.Groups[2].Value)).ToList();
        static bool Has(string l, params string[] w) => w.Any(l.Contains);
        return urls.FirstOrDefault(u => Has(u.label, "note", "замет", "notă", "note de")).url
            ?? urls.FirstOrDefault(u => Has(u.label, "homepage", "home page", "домаш", "pagina", "package url", "url пакета")).url
            ?? urls.FirstOrDefault(u => Has(u.label, "publisher url", "издател", "editor")).url;
    }

    static string Flags(PackageOptions? o)
    {
        o ??= new PackageOptions();
        var f = o.Interactive ? "--interactive" : "--silent";
        if (o.Scope is "machine" or "user") f += " --scope " + o.Scope;
        if (o.SkipHash) f += " --ignore-security-hash";
        return f;
    }

    public static string InstallArgs(string id, PackageOptions? o = null, string source = "winget") =>
        $"install --id \"{id}\" --exact --source {(string.IsNullOrEmpty(source) ? "winget" : source)} {Flags(o)} --accept-package-agreements {Common}";

    /// <summary>Saves the list of installed packages winget knows (a "bundle") to a JSON file.</summary>
    public static Task<(int code, string output)> ExportAsync(string file) =>
        RunAsync($"export -o \"{file}\" {Common}", TimeSpan.FromMinutes(5));

    // The file may come from someone else and its ids end up in an elevated command line.
    static readonly Regex BundleId = new(@"\A[\p{L}\d][\p{L}\d.+_-]{0,199}\z");

    /// <summary>Reads a bundle (winget export format): (id, source) pairs. Unsafe ids are skipped.</summary>
    public static List<(string id, string source)> ReadBundle(string file)
    {
        var res = new List<(string, string)>();
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("Sources", out var sources)) return res;
        foreach (var s in sources.EnumerateArray())
        {
            var src = s.TryGetProperty("SourceDetails", out var d) && d.TryGetProperty("Name", out var n) ? n.GetString() ?? "winget" : "winget";
            if (s.TryGetProperty("Packages", out var pk))
                foreach (var p in pk.EnumerateArray())
                    if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is { Length: > 0 } v &&
                        BundleId.IsMatch(v) && BundleId.IsMatch(src))
                        res.Add((v, src));
        }
        return res;
    }

    public static string UpgradeArgs(string id, string source, PackageOptions? o = null) =>
        $"upgrade --id \"{id}\" --exact --source {(string.IsNullOrEmpty(source) ? "winget" : source)} {Flags(o)} --include-unknown --accept-package-agreements {Common}";

    // ---- error explanation ---------------------------------------------------------------

    /// <summary>For the journal: the command and the last meaningful lines winget printed.</summary>
    public static string Detail(string args, string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n')
            .Select(l => { var i = l.LastIndexOf('\r'); return (i >= 0 ? l[(i + 1)..] : l).Trim(); })
            .Where(l => l.Length > 1 && !l.Any(c => c is '█' or '▒') && !l.All(c => c is '-' or '\\' or '|' or '/' or ' '))
            .TakeLast(8);
        var text = "winget " + args.Replace(" " + Common, "") + "\r\n" + string.Join("\r\n", lines);
        return text.Length > 900 ? text[..900] + "…" : text;
    }

    public enum Outcome { Ok, Busy, Failed }

    const int E_INSTALL_FAILED = unchecked((int)0x8A150006);
    const int E_HASH = unchecked((int)0x8A150011);
    const int E_NO_APPLICABLE = unchecked((int)0x8A15002B);
    const int E_NO_INSTALLER = unchecked((int)0x8A150010);
    /// <summary>APPINSTALLER_CLI_ERROR_NO_APPLICATIONS_FOUND: for "upgrade" it means winget found no
    /// installed package with this id (in the chosen install type, if one was given).</summary>
    public const int E_NOT_INSTALLED = unchecked((int)0x8A150014);
    const int E_IN_USE = unchecked((int)0x8A150101);
    // winget replaces the installer's own 1618 / 3010 / 1641 / 1602 / 1638 with these codes.
    const int E_INSTALL_BUSY = unchecked((int)0x8A150102);
    const int E_FILE_IN_USE = unchecked((int)0x8A150103);
    const int E_REBOOT_FINISH = unchecked((int)0x8A150109);
    const int E_REBOOT_FIRST = unchecked((int)0x8A15010A);
    const int E_REBOOT_STARTED = unchecked((int)0x8A15010B);
    const int E_USER_CANCELLED = unchecked((int)0x8A15010C);
    const int E_OTHER_VERSION = unchecked((int)0x8A15010D);
    const int E_IN_USE_BY_APP = unchecked((int)0x8A150111);
    const int E_FILE_NOT_FOUND = unchecked((int)0x80070002);
    const int E_MSIX_IN_USE = unchecked((int)0x80073D02);
    const int E_CANCELLED = 1223;

    static readonly Regex InnerCode = new(
        @"(?:exit code|код(?:ом)? выхода|cod(?:ul)? de ie[sș]ire)\s*:?\s*(0x[0-9A-Fa-f]+|-?\d+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static int? ParseInner(string output)
    {
        var m = InnerCode.Match(output);
        if (!m.Success) return null;
        var s = m.Groups[1].Value;
        try
        {
            return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? unchecked((int)Convert.ToUInt32(s[2..], 16))
                : int.Parse(s);
        }
        catch { return null; }
    }

    /// <summary>Turns winget's exit code and output into an outcome and a Loc key.</summary>
    public static (Outcome outcome, string what, string arg) Explain(int code, string output)
    {
        if (code == 0) return (Outcome.Ok, "x_ok", "");
        if (code == TimeoutCode) return (Outcome.Failed, "x_timeout", "");

        int effective = code;
        if (code == E_INSTALL_FAILED && ParseInner(output) is int inner) effective = inner;

        return effective switch
        {
            1618 or E_INSTALL_BUSY => (Outcome.Busy, "x_busy_retry", ""),
            3010 or 1641 or E_REBOOT_FINISH or E_REBOOT_STARTED => (Outcome.Ok, "x_reboot", ""),
            E_REBOOT_FIRST => (Outcome.Failed, "x_reboot_first", ""),
            1602 or E_CANCELLED or E_USER_CANCELLED => (Outcome.Failed, "x_cancel", ""),
            1603 => (Outcome.Failed, "x_fatal", ""),
            1638 or E_OTHER_VERSION => (Outcome.Failed, "x_other_ver", ""),
            E_HASH => (Outcome.Failed, "x_hash", ""),
            E_NO_APPLICABLE or E_NO_INSTALLER => (Outcome.Failed, "x_noapplicable", ""),
            E_NOT_INSTALLED => (Outcome.Failed, "x_notinstalled", ""),
            E_IN_USE or E_FILE_IN_USE or E_IN_USE_BY_APP or E_MSIX_IN_USE => (Outcome.Failed, "x_inuse", ""),
            E_FILE_NOT_FOUND => (Outcome.Failed, "x_notfound", ""),
            _ => (Outcome.Failed, "x_unknown", $"0x{effective:X8}"),
        };
    }
}
