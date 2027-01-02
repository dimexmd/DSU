using System.Diagnostics;

namespace DSU;

static class Program
{
    const string MutexName = "DIMEX.SoftwareUpdater.Single";
    public const string ShowEventName = "DIMEX.SoftwareUpdater.Show";
    public const string ExitEventName = "DIMEX.SoftwareUpdater.Exit";

    [STAThread]
    static int Main(string[] args)
    {
        // Elevated helper: installs a queue of updates and exits. No UI, no tray.
        if (args.Length >= 2 && args[0] == "--worker")
            return Worker.Run(args[1]);

        if (args.Contains("--smoke-ui"))
        {
            try
            {
                ApplicationConfiguration.Initialize();
                MainForm.SmokeTest();
                return 0;
            }
            catch (Exception ex) { File.WriteAllText("ui-error.txt", ex.ToString()); return 1; }
        }
        bool afterUpdate = args.Contains("--after-update");
        bool restart = args.Contains("--restart");   // theme change: wait for the old copy to exit
        using var mutex = new Mutex(false, MutexName);
        bool owned;
        try { owned = mutex.WaitOne(afterUpdate || restart ? 15000 : 0); }
        catch (AbandonedMutexException) { owned = true; }

        if (!owned && OlderCopiesRunning() is { Count: > 0 } older)
        {
            // A newer DSU was started: the old one steps aside.
            try { using var ev = EventWaitHandle.OpenExisting(ExitEventName); ev.Set(); } catch { }
            try { owned = mutex.WaitOne(6000); } catch (AbandonedMutexException) { owned = true; }
            if (!owned)
            {
                // Versions before 0.4 don't listen for the exit signal.
                foreach (var p in older) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
                try { owned = mutex.WaitOne(5000); } catch (AbandonedMutexException) { owned = true; }
            }
            foreach (var p in older) p.Dispose();
        }

        if (!owned)
        {
            // Already running: ask the running copy to show its window.
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch { }
            return 0;
        }

        SelfUpdate.CleanupOld();   // only now: before this the old copy is still running

        try
        {
            ApplicationConfiguration.Initialize();
            Theme.Init(Settings.Load().Theme);
#pragma warning disable WFO5001, WFO5000
            if (Theme.IsDark) Application.SetColorMode(SystemColorMode.Dark);
#pragma warning restore WFO5001, WFO5000
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => ReportError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) LogError(ex); };
            Application.Run(new TrayContext(startHidden: args.Contains("--minimized"), afterUpdate: afterUpdate));
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
        }
        return 0;
    }

    static bool _errorShown;

    static void LogError(Exception ex)
    {
        try
        {
            File.AppendAllText(Path.Combine(Settings.DataDir, "errors.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] DSU {SelfUpdate.DisplayVersion}\n{ex}\n\n");
        }
        catch { }
    }

    /// <summary>Unexpected error: write it to DSU-data\errors.log and say so once, instead of the .NET crash window.</summary>
    static void ReportError(Exception ex)
    {
        LogError(ex);
        if (_errorShown) return;
        _errorShown = true;
        MessageBox.Show(Loc.F("err_unexpected", ex.Message, Path.Combine(Settings.DataDir, "errors.log")),
            Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Other running copies of this app (also under its name before 2.0.8) with a lower version than this one.</summary>
    static List<Process> OlderCopiesRunning()
    {
        var res = new List<Process>();
        var mine = SelfUpdate.Current;
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            bool keep = false;
            try
            {
                if (p.Id != self && p.ProcessName.StartsWith("DSU", StringComparison.OrdinalIgnoreCase) &&
                    p.MainModule?.FileName is { } file)
                {
                    var fvi = FileVersionInfo.GetVersionInfo(file);
                    if (fvi.ProductName is "DC Software Updater" or "DIMEX Software Updater" &&
                        new Version(fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart) < new Version(mine.Major, mine.Minor, Math.Max(0, mine.Build)))
                        keep = true;
                }
            }
            catch { }
            if (keep) res.Add(p); else p.Dispose();
        }
        return res;
    }
}
