namespace DSU;

static class Program
{
    const string MutexName = "DIMEX.SoftwareUpdater.Single";
    public const string ShowEventName = "DIMEX.SoftwareUpdater.Show";

    [STAThread]
    static int Main(string[] args)
    {
        // Elevated helper: installs a queue of updates and exits. No UI, no tray.
        if (args.Length >= 2 && args[0] == "--worker")
            return Worker.Run(args[1]);

        SelfUpdate.CleanupOld();

        bool afterUpdate = args.Contains("--after-update");
        using var mutex = new Mutex(false, MutexName);
        bool owned;
        try { owned = mutex.WaitOne(afterUpdate ? 15000 : 0); }
        catch (AbandonedMutexException) { owned = true; }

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

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new TrayContext(startHidden: args.Contains("--minimized")));
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
        }
        return 0;
    }
}
