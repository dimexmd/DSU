using System.Globalization;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace DSU;

/// <summary>Installs updates strictly one at a time, waiting while another installation runs.</summary>
public static class Updater
{
    const int MaxBusyRetries = 3;
    static readonly TimeSpan BusyRetryDelay = TimeSpan.FromMinutes(1);
    static readonly TimeSpan MsiWaitStep = TimeSpan.FromSeconds(10);
    static readonly TimeSpan MsiWaitMax = TimeSpan.FromMinutes(10);
    static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(30);

    public static bool IsAdmin()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    /// <summary>Windows Installer holds this mutex while any MSI installation runs.</summary>
    public static bool MsiBusy()
    {
        try
        {
            if (Mutex.TryOpenExisting(@"Global\_MSIExecute", out var m)) { m.Dispose(); return true; }
            return false;
        }
        catch (UnauthorizedAccessException) { return true; } // exists, but we can't open it
        catch { return false; }
    }

    public static async Task RunAsync(IReadOnlyList<JobItem> items, Action<JobEvent> report, bool deleteShortcuts = false, CancellationToken ct = default)
    {
        var shortcutsBefore = deleteShortcuts ? DesktopShortcuts() : null;
        // --ignore-security-hash only works after this admin-only winget setting is on
        if (items.Any(i => i.Options.SkipHash))
            await Winget.RunAsync("settings --enable InstallerHashOverride", TimeSpan.FromMinutes(1), ct);

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            report(new JobEvent { Id = it.Id, State = UpdState.Running });

            bool waitedForBusy = false;
            var opts = it.Options;
            var scopesToTry = new Queue<string>(new[] { "user", "machine" });
            for (int attempt = 0; ; attempt++)
            {
                // 1) Don't even start while another installer is running.
                var waited = TimeSpan.Zero;
                while (MsiBusy() && waited < MsiWaitMax)
                {
                    if (waited == TimeSpan.Zero)
                        report(new JobEvent { Id = it.Id, State = UpdState.Waiting, What = "x_busy_wait" });
                    waitedForBusy = true;
                    await Task.Delay(MsiWaitStep, ct);
                    waited += MsiWaitStep;
                }
                if (waited > TimeSpan.Zero)
                    report(new JobEvent { Id = it.Id, State = UpdState.Running });

                // 2) Install.
                var tracker = new ProgressTracker(it.Id, report);
                var (code, output) = await Winget.RunAsync(it.Install ? Winget.InstallArgs(it.Id, opts, it.Source) : Winget.UpgradeArgs(it.Id, it.Source, opts), InstallTimeout, ct, tracker.OnSegment);
                var (outcome, what, arg) = Winget.Explain(code, output);

                if (outcome == Winget.Outcome.Ok)
                {
                    var done = waitedForBusy && what == "x_ok" ? "x_busy_ok"
                        : opts.Scope != it.Options.Scope && what == "x_ok" ? "x_ok_scope" : what;
                    report(new JobEvent { Id = it.Id, State = UpdState.Done, What = done, Arg = done == "x_ok_scope" ? ScopeName(opts.Scope) : "" });
                    break;
                }
                // "no applicable update": often the program was installed for the user and winget looks
                // for a machine-wide installer (or the other way round). Try the other install type once each.
                if (what == "x_noapplicable" && it.Options.Scope == "" && scopesToTry.Count > 0)
                {
                    var scope = scopesToTry.Dequeue();
                    opts = new PackageOptions { Scope = scope, Interactive = it.Options.Interactive, SkipHash = it.Options.SkipHash };
                    report(new JobEvent { Id = it.Id, State = UpdState.Running, What = "x_try_scope", Arg = ScopeName(scope) });
                    continue;
                }
                if (outcome == Winget.Outcome.Busy && attempt < MaxBusyRetries)
                {
                    // 3) Code 1618: another installation grabbed the installer. Wait and retry.
                    waitedForBusy = true;
                    report(new JobEvent { Id = it.Id, State = UpdState.Waiting, What = "x_busy_retry", Arg = (attempt + 2).ToString() });
                    await Task.Delay(BusyRetryDelay, ct);
                    continue;
                }
                report(new JobEvent
                {
                    Id = it.Id,
                    State = UpdState.Failed,
                    What = outcome == Winget.Outcome.Busy ? "x_busy_fail" : what,
                    Arg = arg,
                });
                break;
            }
        }
        // Shortcuts the installers put on the desktop during these updates
        var removed = new List<string>();
        if (shortcutsBefore != null)
            foreach (var f in DesktopShortcuts().Except(shortcutsBefore, StringComparer.OrdinalIgnoreCase))
            {
                try { File.Delete(f); removed.Add(Path.GetFileNameWithoutExtension(f)); } catch { }
            }
        report(new JobEvent { JobDone = true, What = removed.Count > 0 ? "x_shortcuts" : "", Arg = string.Join(", ", removed) });
    }

    static HashSet<string> DesktopShortcuts()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                 })
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*.lnk")) set.Add(f);
                foreach (var f in Directory.EnumerateFiles(dir, "*.url")) set.Add(f);
            }
            catch { }
        }
        return set;
    }

    static string ScopeName(string scope) => Loc.T(scope == "user" ? "opt_scope_user" : "opt_scope_machine");

    /// <summary>Turns winget's redrawn progress bar into "download N%" / "install" events.</summary>
    sealed class ProgressTracker(string id, Action<JobEvent> report)
    {
        static readonly Regex Bytes = new(
            @"([\d.,]+)\s*(B|KB|MB|GB|Б|КБ|МБ|ГБ)\s*/\s*([\d.,]+)\s*(B|KB|MB|GB|Б|КБ|МБ|ГБ)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Pct = new(@"(\d{1,3})\s*%");

        string _phase = "";
        int _pct = -2;
        DateTime _last = DateTime.MinValue;

        public void OnSegment(string s)
        {
            s = s.Trim();
            if (s.Length == 0) return;
            int pct = -1;
            var m = Bytes.Match(s);
            if (m.Success)
            {
                double a = Num(m.Groups[1].Value) * Unit(m.Groups[2].Value);
                double b = Num(m.Groups[3].Value) * Unit(m.Groups[4].Value);
                if (b > 0) pct = (int)Math.Clamp(a * 100 / b, 0, 100);
            }
            else if (Pct.Match(s) is { Success: true } pm && s.Any(c => c is '█' or '▒' or '#'))
                pct = Math.Clamp(int.Parse(pm.Groups[1].Value), 0, 100);

            if (pct >= 0) Send("download", pct);
            else if (s.Contains("://")) Send("download", 0);
            else if (_phase == "download" && !s.All(c => c is '-' or '\\' or '|' or '/' or ' '))
                Send("install", -1);   // first ordinary line after the download: installer started
        }

        void Send(string phase, int pct)
        {
            // at most ~3 events a second, and only when something changed
            if (phase == _phase && pct == _pct) return;
            if (phase == _phase && (DateTime.Now - _last).TotalMilliseconds < 300 && pct < 100) return;
            _phase = phase; _pct = pct; _last = DateTime.Now;
            report(new JobEvent { Id = id, State = UpdState.Running, Phase = phase, Percent = pct });
        }

        static double Num(string v) =>
            double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

        static double Unit(string u) => u.ToUpperInvariant() switch
        {
            "KB" or "КБ" => 1024d,
            "MB" or "МБ" => 1024d * 1024,
            "GB" or "ГБ" => 1024d * 1024 * 1024,
            _ => 1d,
        };
    }
}
