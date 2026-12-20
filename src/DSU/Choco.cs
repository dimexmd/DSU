using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DSU;

/// <summary>A package installed through Chocolatey (read from its lib folder, no choco run needed).</summary>
public sealed class ChocoPackage
{
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    public string Title { get; init; } = "";
}

/// <summary>One line of "choco outdated".</summary>
public sealed class ChocoOutdated
{
    public string Id { get; init; } = "";
    public string Current { get; init; } = "";
    public string Available { get; init; } = "";
}

/// <summary>
/// Chocolatey installed on this PC (choco.exe): finds programs installed through it, asks which have
/// a newer package and updates them. Separate from <see cref="Chocolatey"/>, which only reads the
/// public catalog on the web for programs nobody manages.
/// </summary>
public static class Choco
{
    /// <summary>Source name stored in <see cref="UpdateItem.Source"/> / <see cref="JobItem.Source"/>.</summary>
    public const string Src = "choco";
    /// <summary>Shown in the "Источник" column.</summary>
    public const string Display = "Chocolatey";

    /// <summary>Readable source name: "choco" → "Chocolatey", others as they are.</summary>
    public static string? SourceName(string? source) => source == Winget.Store ? "Microsoft Store" : source == Src ? Display : source;

    static string? _path;

    /// <summary>Chocolatey's folder: %ChocolateyInstall% or C:\ProgramData\chocolatey.</summary>
    public static string? Root()
    {
        var env = Environment.GetEnvironmentVariable("ChocolateyInstall");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env;
        var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey");
        return Directory.Exists(def) ? def : null;
    }

    /// <summary>choco.exe, or null when Chocolatey is not installed. Only file checks, no process.</summary>
    public static string? FindExe()
    {
        if (_path != null && File.Exists(_path)) return _path;
        if (Root() is { } root && Path.Combine(root, "bin", "choco.exe") is var p && File.Exists(p)) return _path = p;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                var c = Path.Combine(dir.Trim(), "choco.exe");
                if (File.Exists(c)) return _path = c;
            }
            catch { }
        }
        return null;
    }

    public static Task<(int code, string output)> RunAsync(string args, TimeSpan timeout,
        CancellationToken ct = default, Action<string>? onSegment = null) =>
        Winget.RunExeAsync(FindExe() ?? throw new FileNotFoundException("choco"), args, timeout, ct, onSegment);

    public static async Task<string?> GetVersionAsync()
    {
        try
        {
            var (code, output) = await RunAsync("--version", TimeSpan.FromSeconds(30));
            var m = Regex.Match(output, @"\d+(\.\d+)+");
            return code == 0 && m.Success ? m.Value : null;
        }
        catch { return null; }
    }

    /// <summary>Helper packages that are not programs: Chocolatey's own extensions, Windows updates (KB…).</summary>
    public static bool IsHelper(string id) =>
        id.EndsWith(".extension", StringComparison.OrdinalIgnoreCase) ||
        id.StartsWith("chocolatey-", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(id, @"^kb\d{6,}", RegexOptions.IgnoreCase);

    /// <summary>"7zip.install" belongs to "7zip": the base package installs it and updates it too.</summary>
    public static string BaseId(string id)
    {
        foreach (var s in new[] { ".install", ".portable", ".commandline" })
            if (id.EndsWith(s, StringComparison.OrdinalIgnoreCase)) return id[..^s.Length];
        return id;
    }

    // A package receipt alone cannot confirm an update to a manually installed copy.
    internal static bool Confirmed(UpdateItem item, InstalledApp? original)
    {
        try
        {
            if (original?.Scope == InstallScope.Portable) return false;
            if (item.Mapped && original != null)
                return Scanner.RegistryApps().Any(a => a.Scope == original.Scope &&
                    Scanner.SameApp(a.Name, original.Name) &&
                    (string.IsNullOrWhiteSpace(original.InstallLocation) ||
                     string.Equals(a.InstallLocation, original.InstallLocation, StringComparison.OrdinalIgnoreCase)) &&
                    Classifier.CompareVersions(a.Version, original.Version) > 0);
            return Installed().Any(p => string.Equals(p.Id, item.Id, StringComparison.OrdinalIgnoreCase) &&
                p.Version.Length > 0 && (item.Available.Length == 0 || Classifier.CompareVersions(p.Version, item.Available) >= 0));
        }
        catch { return false; }
    }

    /// <summary>Packages in Chocolatey's lib folder (id, version, title from each .nuspec).</summary>
    public static List<ChocoPackage> Installed()
    {
        var res = new List<ChocoPackage>();
        if (Root() is not { } root) return res;
        var lib = Path.Combine(root, "lib");
        if (!Directory.Exists(lib)) return res;
        foreach (var dir in Directory.EnumerateDirectories(lib))
        {
            try
            {
                var file = Directory.EnumerateFiles(dir, "*.nuspec").FirstOrDefault();
                if (file == null) continue;
                var meta = XDocument.Load(file).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata");
                if (meta == null) continue;
                string V(string n) => meta.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim() ?? "";
                var id = V("id");
                if (id.Length == 0) continue;
                var title = V("title");
                res.Add(new ChocoPackage { Id = id, Version = V("version"), Title = title.Length > 0 ? title : id });
            }
            catch { }
        }
        return res;
    }

    /// <summary>
    /// "choco outdated": installed packages that have a newer version in the configured sources.
    /// Pinned packages and packages missing from the sources are left out. "7zip.install" is dropped
    /// when "7zip" is in the list too, since updating "7zip" updates both.
    /// </summary>
    public static async Task<List<ChocoOutdated>> GetOutdatedAsync(CancellationToken ct)
    {
        var (code, output) = await RunAsync("outdated -r --ignore-pinned --ignore-unfound", TimeSpan.FromMinutes(5), ct);
        ct.ThrowIfCancellationRequested();
        if (code is not (0 or 2)) throw new InvalidOperationException($"choco outdated: {code}");
        var list = ParsePiped(output);
        var ids = list.Select(o => o.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list.Where(o => !IsHelper(o.Id) && !(BaseId(o.Id) != o.Id && ids.Contains(BaseId(o.Id)))).ToList();
    }

    /// <summary>Checks one package: "choco upgrade id --noop" prints the same "id|current|available|pinned" line.</summary>
    public static async Task<ChocoOutdated?> CheckOneAsync(string id, CancellationToken ct = default)
    {
        var (_, output) = await RunAsync($"upgrade \"{id}\" --noop -r -y", TimeSpan.FromMinutes(2), ct);
        return ParsePiped(output).FirstOrDefault(o => o.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Lines "id|current|available|pinned" of choco's limited output.</summary>
    static List<ChocoOutdated> ParsePiped(string output)
    {
        var res = new List<ChocoOutdated>();
        foreach (var raw in output.Replace("\r\n", "\n").Split('\n'))
        {
            var p = raw.Trim().Split('|');
            if (p.Length < 3 || p[0].Length == 0 || p[0].Contains(' ')) continue;
            if (!Regex.IsMatch(p[1], @"^\d") || !Regex.IsMatch(p[2], @"^\d")) continue;
            if (p.Length >= 4 && p[3].Equals("true", StringComparison.OrdinalIgnoreCase)) continue;
            if (Classifier.CompareVersions(p[2], p[1]) <= 0) continue;
            res.Add(new ChocoOutdated { Id = p[0], Current = p[1], Available = p[2] });
        }
        return res;
    }

    /// <summary>"choco info": description, site, license of the package (program card).</summary>
    public static async Task<string> InfoAsync(string id, CancellationToken ct = default)
    {
        var (code, output) = await RunAsync($"info \"{id}\"", TimeSpan.FromMinutes(2), ct);
        if (code != 0) return "";
        var lines = output.Replace("\r\n", "\n").Split('\n')
            .Where(l => l.Trim().Length > 1 && !l.StartsWith("Chocolatey v", StringComparison.OrdinalIgnoreCase) &&
                        !Regex.IsMatch(l, @"^\d+ packages? found", RegexOptions.IgnoreCase))
            .Select(l => l.TrimEnd());
        return string.Join("\r\n", lines);
    }

    public static string PackageUrl(string id) => $"https://community.chocolatey.org/packages/{Uri.EscapeDataString(id)}";

    /// <summary>Update a package installed through Chocolatey.</summary>
    public static string UpgradeArgs(string id) => $"upgrade \"{id}\" -y --no-color";

    /// <summary>Install the Chocolatey package over a program installed by hand (the program then becomes a Chocolatey one).</summary>
    public static string InstallArgs(string id) => $"install \"{id}\" -y --no-color";

    /// <summary>For the journal: the command and the last meaningful lines choco printed.</summary>
    public static string Detail(string args, string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n')
            .Select(l => { var i = l.LastIndexOf('\r'); return (i >= 0 ? l[(i + 1)..] : l).Trim(); })
            .Where(l => l.Length > 1 && !l.StartsWith("Progress:", StringComparison.OrdinalIgnoreCase))
            .TakeLast(8);
        var text = "choco " + args.Replace(" --no-color", "") + "\r\n" + string.Join("\r\n", lines);
        return text.Length > 900 ? text[..900] + "…" : text;
    }

    /// <summary>
    /// Chocolatey passes the installer's own exit code on (feature usePackageExitCodes, on by default),
    /// so the Windows Installer codes mean the same as with winget.
    /// </summary>
    public static (Winget.Outcome outcome, string what, string arg) Explain(int code, string output)
    {
        if (code == Winget.TimeoutCode) return (Winget.Outcome.Failed, "x_timeout", "");
        if (code == 2 || (code == 0 && Regex.IsMatch(output,
            @"(?im)^\s*Chocolatey (?:installed|upgraded) 0/\d+ packages?\b")))
            return (Winget.Outcome.Failed, "x_choco_unchanged", "");
        if (code == 0) return (Winget.Outcome.Ok, "x_choco_ok", "");
        return code switch
        {
            1618 => (Winget.Outcome.Busy, "x_busy_retry", ""),
            3010 or 1641 => (Winget.Outcome.Ok, "x_reboot", ""),
            1602 or 1223 => (Winget.Outcome.Failed, "x_cancel", ""),
            1603 => (Winget.Outcome.Failed, "x_fatal", ""),
            1638 => (Winget.Outcome.Failed, "x_other_ver", ""),
            _ when Regex.IsMatch(output, @"not installed|is not found|was not found in the source", RegexOptions.IgnoreCase)
                => (Winget.Outcome.Failed, "x_choco_nopackage", ""),
            _ => (Winget.Outcome.Failed, "x_choco_fail", code.ToString()),
        };
    }
}
