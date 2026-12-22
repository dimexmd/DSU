using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace DSU;

internal static class InstalledBinary
{
    internal static bool Unknown(string value) => value.Trim().ToLowerInvariant() is
        "" or "unknown" or "неизвестно" or "неизвестная" or "necunoscut" or "necunoscută";

    // Inspect only local files. Registry strings are never executed.
    internal static (string? Arch, string? Version) Inspect(string name, string? folder, string? icon, string? uninstall)
    {
        string? expected = name.ToLowerInvariant() switch
        {
            "google chrome" => "chrome.exe",
            "microsoft edge" => "msedge.exe",
            "vlc media player" => "vlc.exe",
            "speedfan" or "speedfan (remove only)" => "speedfan.exe",
            _ when name.StartsWith("WinRAR ", StringComparison.OrdinalIgnoreCase) || name == "WinRAR" => "WinRAR.exe",
            _ => null
        };
        if (expected == null) return default;
        var files = new List<string>();
        if (!string.IsNullOrWhiteSpace(folder)) files.Add(Path.Combine(folder, expected));
        if (icon != null)
        {
            var path = Regex.Replace(icon, @",\s*-?\d+$", "").Trim().Trim('"');
            if (expected.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) files.Add(path);
        }
        if (expected == "speedfan.exe" && uninstall != null)
        {
            var match = Regex.Match(uninstall.Trim(), @"^""?([a-zA-Z]:\\[^""]+\\)unins\w*\.exe(?=[""\s]|$)", RegexOptions.IgnoreCase);
            if (match.Success) files.Add(Path.Combine(match.Groups[1].Value, expected));
        }
        if (expected == "speedfan.exe" && files.Count == 0)
            files.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "SpeedFan", expected));
        foreach (var file in files)
        {
            try
            {
                if (!Regex.IsMatch(file, @"^[a-zA-Z]:\\") || file.IndexOf(':', 2) >= 0 ||
                    new DriveInfo(file[..3]).DriveType != DriveType.Fixed) continue;
                using var stream = File.OpenRead(file);
                using var pe = new PEReader(stream);
                string? arch = (int)pe.PEHeaders.CoffHeader.Machine switch
                {
                    0x014c => "x86", 0x8664 => "x64", 0xaa64 or 0xa641 or 0xa64e => "arm64", _ => null
                };
                if (expected != "speedfan.exe") return (arch, null);
                var info = FileVersionInfo.GetVersionInfo(file);
                foreach (var raw in new[] { info.ProductVersion, info.FileVersion })
                {
                    var v = Regex.Replace(raw?.Trim() ?? "", @",\s*", ".");
                    if (Regex.IsMatch(v, @"^4\.\d{2}(?:\.\d+){0,2}$")) return (arch, v);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException or NotSupportedException or InvalidOperationException) { }
        }
        return default;
    }
}
