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

    public static async Task RunAsync(IReadOnlyList<JobItem> items, Action<JobEvent> report, bool deleteShortcuts = false, CancellationToken ct = default, Func<bool>? stopBeforeNext = null, bool elevatedUi = false)
    {
        var shortcutsBefore = deleteShortcuts ? DesktopShortcuts() : null;
        // --ignore-security-hash only works after this admin-only winget setting is on
        bool restoreHash = false;
        if (items.Any(i => i.Options.SkipHash && i.Source != Choco.Src))
        {
            var (_, export) = await Winget.RunAsync("settings export", TimeSpan.FromMinutes(1), ct);
            var (enabled, _) = await Winget.RunAsync("settings --enable InstallerHashOverride", TimeSpan.FromMinutes(1), ct);
            restoreHash = enabled == 0 && Winget.HashOverrideOff(export);
        }
        try
        {
            await RunItemsAsync(items, e =>
            {
                // The same program is retried without admin rights after this queue: it still needs the setting.
                if (e.State == UpdState.Failed && e.Arg == Winget.UserContextError &&
                    items.Any(i => i.Id == e.Id && i.Options.SkipHash)) restoreHash = false;
                report(e);
            }, ct, stopBeforeNext, elevatedUi);
        }
        finally
        {
            // The check was allowed to be skipped for this queue only.
            if (restoreHash)
                try { await Winget.RunAsync("settings --disable InstallerHashOverride", TimeSpan.FromMinutes(1)); } catch { }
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

    static async Task RunItemsAsync(IReadOnlyList<JobItem> items, Action<JobEvent> report, CancellationToken ct,
        Func<bool>? stopBeforeNext, bool elevatedUi)
    {
        foreach (var it in items)
        {
            if (stopBeforeNext?.Invoke() == true) break;
            ct.ThrowIfCancellationRequested();
            report(new JobEvent { Id = it.Id, State = UpdState.Running });

            if (it.Source == WinUpdate.Src)
            {
                // Windows Update driver: its own download + install, no winget involved
                report(new JobEvent { Id = it.Id, State = UpdState.Running, Phase = "install", Percent = -1 });
                (bool ok, bool reboot, string wwhat) r;
                var error = "";
                try { r = await Task.Run(() => WinUpdate.Install(it.Id), ct); }
                catch (Exception ex) { r = (false, false, "x_wu_fail"); error = ex.Message; }
                report(new JobEvent { Id = it.Id, State = r.ok ? UpdState.Done : UpdState.Failed, What = r.wwhat, Detail = error });
                continue;
            }

            bool waitedForBusy = false;
            var opts = it.Options;
            bool install = it.Install;
            bool limited = elevatedUi && it.IsUserPackage;
            // Install types already tried ("" = as winget decides).
            var tried = new HashSet<string> { opts.Scope };
            (string what, string arg, string detail)? firstFail = null;
            for (int busyRetries = 0; ;)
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
                bool choco = it.Source == Choco.Src;
                var tracker = new ProgressTracker(it.Id, report, choco);
                string args;
                int code;
                string output;
                Winget.Outcome outcome;
                string what, arg;
                if (choco)
                {
                    // Chocolatey: one command, no install types to try (its packages decide that themselves).
                    args = install ? Choco.InstallArgs(it.Id) : Choco.UpgradeArgs(it.Id);
                    (code, output) = Choco.FindExe() == null ? (-2, "choco.exe not found") : await Choco.RunAsync(args, InstallTimeout, ct, tracker.OnSegment);
                    (outcome, what, arg) = code == -2 ? (Winget.Outcome.Failed, "x_choco_missing", "") : Choco.Explain(code, output);
                }
                else
                {
                    args = install ? Winget.InstallArgs(it.Id, opts, it.Source) : Winget.UpgradeArgs(it.Id, it.Source, opts);
                    if (!limited)
                    {
                        (code, output) = await Winget.RunAsync(args, InstallTimeout, ct, tracker.OnSegment);
                        if (elevatedUi && Winget.Explain(code, output).arg == Winget.UserContextError &&
                            stopBeforeNext?.Invoke() != true)
                        {
                            limited = true;
                            continue;
                        }
                    }
                    else
                    {
                        try { (code, output) = await LimitedWinget.RunAsync(args, InstallTimeout, ct); }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            report(new JobEvent { Id = it.Id, State = UpdState.Failed,
                                What = "x_user_context", Detail = ex.Message });
                            break;
                        }
                    }
                    (outcome, what, arg) = Winget.Explain(code, output);
                    // For "install" this code means the id is not in the catalog at all.
                    if (install && what == "x_notinstalled") what = "x_nopackage";
                }

                if (outcome == Winget.Outcome.Ok)
                {
                    var done = it.Source == Winget.Store ? "x_store_ok" : choco ? (waitedForBusy && what == "x_choco_ok" ? "x_busy_ok" : what)
                        : what != "x_ok" ? what
                        : waitedForBusy ? "x_busy_ok"
                        : install && !it.Install ? "x_ok_install"
                        : opts.Scope == it.Options.Scope ? what
                        : opts.Scope == "" ? "x_ok_auto" : "x_ok_scope";
                    report(new JobEvent { Id = it.Id, State = UpdState.Done, What = done, Arg = done == "x_ok_scope" ? ScopeName(opts.Scope) : "" });
                    break;
                }
                if (outcome == Winget.Outcome.Busy && busyRetries < MaxBusyRetries)
                {
                    // 3) Code 1618: another installation grabbed the installer. Wait and retry.
                    busyRetries++;
                    waitedForBusy = true;
                    report(new JobEvent { Id = it.Id, State = UpdState.Waiting, What = "x_busy_retry", Arg = (busyRetries + 1).ToString() });
                    await Task.Delay(BusyRetryDelay, ct);
                    continue;
                }
                var detail = choco ? Choco.Detail(args, output) : Winget.Detail(args, output);
                firstFail ??= (what, arg, detail);

                // 4) Wrong install type. "No applicable update": winget wants an installer of the other type.
                // "No installed package found" (0x8A150014): the program isn't installed in the type that was asked
                // for (e.g. "only for me" for a program installed for all users). A type the user chose by hand is
                // kept for the first case (as before), but not for the second, where it is plainly wrong.
                if (!choco && it.Source != Winget.Store && !install && (what is "x_noapplicable" or "x_notinstalled") &&
                    (it.Options.Scope == "" || what == "x_notinstalled"))
                {
                    var next = ScopeOrder(it.InstalledScope).FirstOrDefault(sc => !tried.Contains(sc));
                    if (next != null)
                    {
                        tried.Add(next);
                        opts = new PackageOptions { Scope = next, Interactive = it.Options.Interactive, SkipHash = it.Options.SkipHash };
                        report(new JobEvent { Id = it.Id, State = UpdState.Running, What = "x_try_scope", Arg = ScopeName(next) });
                        continue;
                    }
                }
                // 5) winget never linked the installed program to this package, in any install type. The program is
                // installed for all users, so "winget install" runs the new installer over it, the same way mapped
                // programs are updated. Not for per-user programs: the admin helper may see another user's profile,
                // and the copy could end up installed twice.
                if (!choco && it.Source != Winget.Store && !install && what == "x_notinstalled" && it.InstalledScope == "machine")
                {
                    install = true;
                    opts = new PackageOptions { Interactive = it.Options.Interactive, SkipHash = it.Options.SkipHash };
                    report(new JobEvent { Id = it.Id, State = UpdState.Running, What = "x_try_install" });
                    continue;
                }

                // Report the first real error, not one that came from a retry with another install type.
                var (fWhat, fArg, fDetail) = (what is "x_noapplicable" or "x_notinstalled") && firstFail is { } f0
                    ? f0 : (what, arg, detail);
                report(new JobEvent
                {
                    Id = it.Id,
                    State = UpdState.Failed,
                    What = outcome == Winget.Outcome.Busy ? "x_busy_fail" : fWhat,
                    Arg = fArg,
                    Detail = fDetail,
                });
                break;
            }
        }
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

    static string ScopeName(string scope) => Loc.T(scope switch
    {
        "user" => "opt_scope_user",
        "machine" => "opt_scope_machine",
        _ => "opt_scope_auto",
    });

    /// <summary>Install types to retry with. First "as winget decides" (if the user had chosen one by hand),
    /// then where the registry says the program is; both types only when that is unknown.</summary>
    static string[] ScopeOrder(string installed) => installed is "machine" or "user"
        ? new[] { "", installed }
        : new[] { "", "user", "machine" };

    /// <summary>Turns winget's redrawn progress bar into "download N%" / "install" events.</summary>
    /// <param name="choco">choco prints its sources' web addresses too: there only "Progress:" lines count.</param>
    sealed class ProgressTracker(string id, Action<JobEvent> report, bool choco = false)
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
            // winget draws a bar of blocks; choco prints "Progress: Downloading name 1.2... 45%"
            else if (Pct.Match(s) is { Success: true } pm &&
                     (s.Any(c => c is '█' or '▒' or '#') || s.StartsWith("Progress:", StringComparison.OrdinalIgnoreCase)))
                pct = Math.Clamp(int.Parse(pm.Groups[1].Value), 0, 100);

            if (pct >= 0) Send("download", pct);
            else if (!choco && s.Contains("://")) Send("download", 0);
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
