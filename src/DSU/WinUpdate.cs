namespace DSU;

/// <summary>
/// Driver updates offered by Windows Update (Realtek, Intel, chipset…), through Windows' own
/// Update Agent. Searching needs no admin rights; installing runs in the elevated worker.
/// </summary>
public static class WinUpdate
{
    public const string Src = "Windows Update";

    public sealed record Driver(string Id, string Title, string Version, string Maker);

    static dynamic NewSession()
    {
        var t = Type.GetTypeFromProgID("Microsoft.Update.Session") ?? throw new InvalidOperationException("Windows Update Agent");
        dynamic s = Activator.CreateInstance(t)!;
        try { s.ClientApplicationID = "DIMEX Software Updater"; } catch { }
        return s;
    }

    /// <summary>Drivers Windows Update has for this PC that aren't installed. Slow (seconds to minutes): call off the UI thread.</summary>
    public static List<Driver> SearchDrivers()
    {
        var list = new List<Driver>();
        dynamic session = NewSession();
        dynamic searcher = session.CreateUpdateSearcher();
        searcher.Online = true;
        dynamic result = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
        // Never cache an incomplete or failed search as a day without driver updates.
        if ((int)result.ResultCode != 2) throw new InvalidOperationException("Windows Update search incomplete");
        int n = result.Updates.Count;
        for (int i = 0; i < n; i++)
        {
            dynamic u = result.Updates.Item(i);
            string id = u.Identity.UpdateID;
            string title = u.Title;
            string ver = "";
            try { DateTime d = u.DriverVerDate; ver = d.ToString("yyyy-MM-dd"); } catch { }
            string maker = "";
            try { maker = u.DriverManufacturer ?? ""; } catch { }
            list.Add(new Driver(id, title, ver, maker));
        }
        return list;
    }

    /// <summary>Downloads and installs one driver by its update id (admin rights needed).</summary>
    public static (bool ok, bool reboot, string what) Install(string updateId)
    {
        dynamic session = NewSession();
        dynamic searcher = session.CreateUpdateSearcher();
        dynamic res = searcher.Search($"UpdateID='{updateId}'");
        if (res.Updates.Count == 0) return (false, false, "x_wu_gone");
        dynamic u = res.Updates.Item(0);
        try { if (!u.EulaAccepted) u.AcceptEula(); } catch { }
        dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
        coll.Add(u);
        dynamic dl = session.CreateUpdateDownloader();
        dl.Updates = coll;
        dl.Download();
        dynamic inst = session.CreateUpdateInstaller();
        inst.Updates = coll;
        dynamic r = inst.Install();
        int code = r.ResultCode;          // 2 = succeeded, 3 = succeeded with errors
        bool reboot = r.RebootRequired;
        bool ok = code is 2 or 3;
        return (ok, reboot, ok ? (reboot ? "x_reboot" : "x_wu_ok") : "x_wu_fail");
    }
}
