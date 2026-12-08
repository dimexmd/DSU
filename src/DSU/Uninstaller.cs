using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DSU;

/// <summary>Starts a program's own uninstaller (the UninstallString from the registry).</summary>
public static class Uninstaller
{
    static readonly Regex Msi = new(@"msiexec(?:\.exe)?\s+/[IX]\s*(\{[0-9A-Fa-f\-]+\})", RegexOptions.IgnoreCase);

    public static bool CanUninstall(InstalledApp a) => !string.IsNullOrWhiteSpace(a.UninstallString);

    /// <summary>Returns the started process, or null if there is nothing to run.</summary>
    public static Process? Start(InstalledApp a)
    {
        var cmd = Environment.ExpandEnvironmentVariables(a.UninstallString ?? "").Trim();
        if (cmd.Length == 0) return null;

        string file, args;
        var m = Msi.Match(cmd);
        if (m.Success)
        {
            // MSI: always "remove" (some entries say /I, which would open the repair screen)
            file = "msiexec.exe";
            args = "/x " + m.Groups[1].Value;
        }
        else if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            file = end > 0 ? cmd[1..end] : cmd.Trim('"');
            args = end > 0 ? cmd[(end + 1)..].Trim() : "";
        }
        else
        {
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            file = i > 0 ? cmd[..(i + 4)] : cmd;
            args = i > 0 ? cmd[(i + 4)..].Trim() : "";
        }
        // ShellExecute: the uninstaller asks for admin rights itself when it needs them
        return Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
    }
}
