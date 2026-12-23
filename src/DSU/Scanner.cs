using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DSU;

/// <summary>Finds installed programs: registry (all hives/views), Store apps, portable folders.</summary>
public static class Scanner
{
    const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledApp> Scan(IEnumerable<string> portableFolders)
    {
        var list = RegistryApps();
        var seen = list.Select(a => a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var a in ScanStore())
            if (seen.Add(a.Name + "|" + a.Version)) list.Add(a);

        return MergeDuplicates(list).Concat(ScanPortable(portableFolders))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static List<InstalledApp> RegistryApps()
    {
        var list = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ReadRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, InstallScope.Machine, list, seen);
        ReadRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, InstallScope.Machine, list, seen);
        ReadRegistry(RegistryHive.CurrentUser, RegistryView.Registry64, InstallScope.User, list, seen);
        ReadRegistry(RegistryHive.CurrentUser, RegistryView.Registry32, InstallScope.User, list, seen);
        return list;
    }

    /// <summary>
    /// One program often has two uninstall entries (e.g. 64-bit + 32-bit key, or a stale one
    /// from an older version). Same name → one row: the newest version, with the folder,
    /// icon and uninstaller taken from whichever entry has them.
    /// </summary>
    static IEnumerable<InstalledApp> MergeDuplicates(List<InstalledApp> list)
    {
        foreach (var g in list.GroupBy(a => (a.Name.Trim().ToLowerInvariant(), a.Scope == InstallScope.Portable)))
        {
            if (g.Count() == 1) { yield return g.First(); continue; }
            var best = g.OrderByDescending(a => a.Version, Comparer<string>.Create(Classifier.CompareVersions))
                        .ThenByDescending(a => !string.IsNullOrEmpty(a.InstallLocation)).First();
            yield return new InstalledApp
            {
                Name = best.Name,
                Version = best.Version,
                SuggestedUrl = best.SuggestedUrl,
                Publisher = best.Publisher.Length > 0 ? best.Publisher : g.Select(a => a.Publisher).FirstOrDefault(p => p.Length > 0) ?? "",
                Scope = best.Scope,
                PackageFamilyName = best.PackageFamilyName,
                PackageArchitecture = best.PackageArchitecture,
                BundleVersion = best.BundleVersion,
                InstallLocation = !string.IsNullOrEmpty(best.InstallLocation) ? best.InstallLocation
                    : g.Select(a => a.InstallLocation).FirstOrDefault(l => !string.IsNullOrEmpty(l)),
                IconPath = !string.IsNullOrEmpty(best.IconPath) ? best.IconPath
                    : g.Select(a => a.IconPath).FirstOrDefault(l => !string.IsNullOrEmpty(l)),
                UninstallString = !string.IsNullOrEmpty(best.UninstallString) ? best.UninstallString
                    : g.Select(a => a.UninstallString).FirstOrDefault(l => !string.IsNullOrEmpty(l)),
                Recognized = g.Any(a => a.Recognized),
            };
        }
    }

    static void ReadRegistry(RegistryHive hive, RegistryView view, InstallScope scope, List<InstalledApp> list, HashSet<string> seen)
    {
        try
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var u = b.OpenSubKey(UninstallPath);
            if (u == null) return;
            foreach (var sub in u.GetSubKeyNames())
            {
                try
                {
                    using var k = u.OpenSubKey(sub);
                    if (k == null) continue;
                    var name = (k.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (k.GetValue("ParentKeyName") != null) continue;
                    if (k.GetValue("ReleaseType") is string rt &&
                        (rt.Contains("Update", StringComparison.OrdinalIgnoreCase) || rt.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    var ver = (k.GetValue("DisplayVersion") as string)?.Trim() ?? "";
                    var folder = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                    var icon = (k.GetValue("DisplayIcon") as string)?.Trim();
                    var binary = InstalledBinary.Inspect(name, folder, icon, k.GetValue("UninstallString") as string);
                    if (InstalledBinary.Unknown(ver) && binary.Version != null) ver = binary.Version;
                    if (!seen.Add(name + "|" + ver)) continue;
                    list.Add(new InstalledApp
                    {
                        Name = name,
                        Version = ver,
                        SuggestedUrl = CustomSources.SuggestUrl(k.GetValue("URLUpdateInfo") as string)
                            ?? CustomSources.SuggestUrl(k.GetValue("URLInfoAbout") as string),
                        Publisher = (k.GetValue("Publisher") as string)?.Trim() ?? "",
                        Scope = scope,
                        InstallLocation = folder, IconPath = icon,
                        PackageArchitecture = binary.Arch,
                        UninstallString = (k.GetValue("UninstallString") as string)?.Trim(),
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>Store apps via one short PowerShell call (only on each check, not in the background).</summary>
    static List<InstalledApp> ScanStore()
    {
        var res = new List<InstalledApp>();
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -Command \"$bundles = @{}; Get-AppxPackage -PackageTypeFilter Bundle -ErrorAction SilentlyContinue | ForEach-Object { $bundles[$_.PackageFamilyName] = [string]$_.Version }; Get-AppxPackage | Where-Object { $_.SignatureKind -eq 'Store' -and -not $_.IsFramework } | Select-Object Name,Version,InstallLocation,PackageFamilyName,PackageFullName,@{n='Arch';e={[string]$_.Architecture}},@{n='Bundle';e={$bundles[$_.PackageFamilyName]}} | ConvertTo-Json -Compress\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p == null) return res;
            // A stuck PowerShell must not hold the whole check.
            var read = p.StandardOutput.ReadToEndAsync();
            if (!read.Wait(TimeSpan.FromMinutes(2)))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return res;
            }
            var json = read.Result;
            if (string.IsNullOrWhiteSpace(json)) return res;
            using var doc = JsonDocument.Parse(json);
            IEnumerable<JsonElement> items = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray()
                : new[] { doc.RootElement };
            foreach (var e in items)
            {
                var name = e.TryGetProperty("Name", out var n) ? n.GetString() : null;
                if (string.IsNullOrEmpty(name)) continue;
                var loc = e.TryGetProperty("InstallLocation", out var l) ? l.GetString() : null;
                var (display, logo) = ReadAppxManifest(loc);
                var family = e.TryGetProperty("PackageFamilyName", out var f) ? f.GetString() : null;
                var parts = e.TryGetProperty("PackageFullName", out var full) ? full.GetString()?.Split('_') : null;
                var arch = e.TryGetProperty("Arch", out var cpu) ? cpu.GetString() : null;
                if (parts is { Length: 5 })
                {
                    family ??= parts[0] + "_" + parts[4];
                    arch = parts[2];
                }
                var bundle = e.TryGetProperty("Bundle", out var b) ? b.GetString() : null;
                res.Add(new InstalledApp
                {
                    Name = display ?? PrettyStoreName(name),
                    Version = e.TryGetProperty("Version", out var v) ? v.GetString() ?? "" : "",
                    Scope = InstallScope.Store,
                    PackageArchitecture = arch,
                    BundleVersion = Version.TryParse(bundle, out _) ? bundle : RegisteredBundle(family),
                    PackageFamilyName = family,
                    InstallLocation = loc,
                    IconPath = logo,
                });
            }
        }
        catch { }
        return res;
    }

    static readonly string[] SkipExe = { "unins", "uninst", "update", "crash", "helper", "setup", "install", "report", "elevat", "service" };

    static bool IsPortableCandidate(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        // Product names like RevoUninstaller and IObitUninstaller are legitimate tools.
        return !name.StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
            !Regex.IsMatch(name, @"(?:^|[-_. ])(?:setup|install|installer|update|updater)(?:$|[-_. 0-9])|(?:helper|crashpad_handler|crashreporter|service|elevate)$", RegexOptions.IgnoreCase);
    }

    internal static string PortableVersion(string file, string version)
    {
        // mp3DirectCut encodes release 2.40 as 2.4.0.0 in its PE version resource.
        if (!Path.GetFileName(file).Equals("mp3DirectCut.exe", StringComparison.OrdinalIgnoreCase))
            return version;
        return Regex.Replace(version, @"^2\.(\d)\.(\d)\.0$", "2.${1}${2}");
    }

    static string PortableIdentity(InstalledApp app)
    {
        var path = app.IconPath!;
        // Sysinternals ships the same tool in x86, x64 and ARM64 variants.
        var stem = Path.GetFileNameWithoutExtension(path);
        var basic = Regex.Replace(stem, @"(?:64a?|32)$", "", RegexOptions.IgnoreCase);
        if (basic.Length > 0 && (app.Name.Equals(basic, StringComparison.OrdinalIgnoreCase)
            || app.Name.Equals(stem, StringComparison.OrdinalIgnoreCase)))
            return Path.Combine(app.InstallLocation!, basic) + "|" + app.Version + "|" + app.Publisher;
        return path;
    }

    // A selected directory can contain standalone tools as well as one folder per app.
    internal static List<InstalledApp> ScanPortable(IEnumerable<string> roots)
    {
        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        void Add(string? exe)
        {
            if (exe == null || !seen.Add(exe)) return;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exe);
                var version = string.IsNullOrWhiteSpace(info.ProductVersion) ? info.FileVersion : info.ProductVersion;
                apps.Add(new InstalledApp
                {
                    Name = string.IsNullOrWhiteSpace(info.ProductName) ? Path.GetFileNameWithoutExtension(exe) : info.ProductName.Trim(),
                    Version = PortableVersion(exe, (version ?? "").Trim().Split(' ', '+')[0]),
                    Publisher = info.CompanyName?.Trim() ?? "",
                    Scope = InstallScope.Portable,
                    InstallLocation = Path.GetDirectoryName(exe),
                    IconPath = exe,
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or BadImageFormatException) { }
        }
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.exe", options))
                    if (IsPortableCandidate(file))
                        Add(file);
                foreach (var dir in Directory.EnumerateDirectories(root, "*", options))
                    Add(PickMainExe(dir, true) ?? PickMainExe(Path.Combine(dir, "bin"), true));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return apps.GroupBy(PortableIdentity, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(a => a.IconPath!.Length).First()).ToList();
    }

    // Query bundles registered for the current user if PowerShell omitted the parent.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int FindPackagesByPackageFamily(string family, uint filters, ref uint count,
        IntPtr names, ref uint length, IntPtr buffer, IntPtr properties);

    static string? RegisteredBundle(string? family)
    {
        if (string.IsNullOrWhiteSpace(family)) return null;
        const uint Bundle = 0x80;
        const int InsufficientBuffer = 122;
        uint count = 0, length = 0;
        if (FindPackagesByPackageFamily(family, Bundle, ref count, IntPtr.Zero,
            ref length, IntPtr.Zero, IntPtr.Zero) != InsufficientBuffer ||
            count != 1 || length is 0 or > 1024) return null;
        var memory = Marshal.AllocHGlobal(IntPtr.Size + (int)length * sizeof(char));
        try
        {
            if (FindPackagesByPackageFamily(family, Bundle, ref count, memory,
                ref length, memory + IntPtr.Size, IntPtr.Zero) != 0 || count != 1) return null;
            var parts = Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory))?.Split('_');
            return parts is { Length: 5 } && parts[3] == "~" && Version.TryParse(parts[1], out _)
                ? parts[1] : null;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    static string PrettyStoreName(string id)
    {
        var s = id.Contains('.') ? id[(id.IndexOf('.') + 1)..] : id;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '.' || c == '_') { sb.Append(' '); continue; }
            bool split = i > 0 && char.IsUpper(c) &&
                         (char.IsLower(s[i - 1]) || (i + 1 < s.Length && char.IsLower(s[i + 1]) && char.IsUpper(s[i - 1])));
            if (split) sb.Append(' ');
            sb.Append(c);
        }
        var r = sb.ToString().Trim();
        return r.Length > 0 ? r : id;
    }

    /// <summary>Readable name and logo file of a Store app (names like "ms-resource:…" are skipped).</summary>
    static (string? name, string? logo) ReadAppxManifest(string? loc)
    {
        try
        {
            if (string.IsNullOrEmpty(loc)) return (null, null);
            var man = Path.Combine(loc, "AppxManifest.xml");
            if (!File.Exists(man)) return (null, null);
            var x = System.Xml.Linq.XDocument.Load(man);
            var props = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "Properties");
            var dn = props?.Elements().FirstOrDefault(e => e.Name.LocalName == "DisplayName")?.Value?.Trim();
            if (dn != null && dn.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) dn = null;
            var logo = props?.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value?.Trim();
            string? file = null;
            if (!string.IsNullOrEmpty(logo))
            {
                var exact = Path.Combine(loc, logo);
                if (File.Exists(exact)) file = exact;
                else
                {
                    // Real files carry a scale suffix: StoreLogo.scale-100.png
                    var dir = Path.GetDirectoryName(exact)!;
                    var pattern = Path.GetFileNameWithoutExtension(logo) + ".*" + Path.GetExtension(logo);
                    if (Directory.Exists(dir))
                    {
                        var c = Directory.GetFiles(dir, pattern);
                        file = c.FirstOrDefault(f => f.Contains("scale-100", StringComparison.OrdinalIgnoreCase)) ?? c.FirstOrDefault();
                    }
                }
            }
            return (string.IsNullOrEmpty(dn) ? null : dn, file);
        }
        catch { return (null, null); }
    }

    public static string? PickMainExe(string dir, bool portable = false)
    {
        try
        {
            var exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => portable ? IsPortableCandidate(f) : !SkipExe.Any(s => Path.GetFileName(f).Contains(s, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (exes.Count == 0) return null;
            var folder = Path.GetFileName(dir);
            var byName = exes.FirstOrDefault(f =>
                folder.StartsWith(Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileNameWithoutExtension(f).StartsWith(folder, StringComparison.OrdinalIgnoreCase));
            return byName ?? exes.OrderByDescending(f => new FileInfo(f).Length).First();
        }
        catch { return null; }
    }

    /// <summary>Loose name comparison between registry names and winget names (winget may cut names with "…").</summary>
    public static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.TrimEnd('…'))
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    public static bool SameApp(string a, string b)
    {
        var x = Norm(a); var y = Norm(b);
        if (x.Length == 0 || y.Length == 0) return false;
        if (x == y) return true;
        // prefix match, but only for meaningful lengths
        return (x.Length >= 5 && y.StartsWith(x)) || (y.Length >= 5 && x.StartsWith(y));
    }
}
