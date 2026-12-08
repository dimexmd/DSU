using System.Security.Principal;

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

    public static async Task RunAsync(IReadOnlyList<JobItem> items, Action<JobEvent> report, CancellationToken ct = default)
    {
        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            report(new JobEvent { Id = it.Id, State = UpdState.Running });

            bool waitedForBusy = false;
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
                var (code, output) = await Winget.RunAsync(Winget.UpgradeArgs(it.Id, it.Source), InstallTimeout, ct);
                var (outcome, what, arg) = Winget.Explain(code, output);

                if (outcome == Winget.Outcome.Ok)
                {
                    report(new JobEvent { Id = it.Id, State = UpdState.Done, What = waitedForBusy && what == "x_ok" ? "x_busy_ok" : what });
                    break;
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
        report(new JobEvent { JobDone = true });
    }
}
