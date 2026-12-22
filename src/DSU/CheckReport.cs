using System.Diagnostics;

namespace DSU;

internal enum ScanStatus { Pending, Running, Finished, Partial, Cached, Skipped, Error, Stopped }

internal sealed class CheckReport
{
    public Dictionary<string, ScanStatus> Sources { get; } = new();
    public Stopwatch Clock { get; } = Stopwatch.StartNew();
    public bool Cancelled { get; set; }
    public bool Failed { get; set; }
    public int Candidates { get; set; }
    public int Completed => Sources.Values.Count(v => v is not (ScanStatus.Pending or ScanStatus.Running or ScanStatus.Stopped));
    public bool HasErrors => Failed || Sources.ContainsValue(ScanStatus.Error);

    public bool HasWarnings => Sources.ContainsValue(ScanStatus.Partial);
    public string? VendorDetails { get; private set; }
    public string VendorCount { get; private set; } = "";

    public void SetVendorDetails(int total, string[] issues)
    {
        VendorCount = $"{total - issues.Length}/{total}";
        VendorDetails = issues.Length == 0 ? null : string.Join(Environment.NewLine, issues);
    }

    public CheckReport(Settings s)
    {
        if (s.SourceWinget) Sources.Add("s_winget", ScanStatus.Pending);
        if (s.SourceMsStore) Sources.Add("s_store", ScanStatus.Pending);
        if (s.SourceNvidia) Sources.Add("s_nv", ScanStatus.Pending);
        if (s.SourceChoco) Sources.Add("s_choco", ScanStatus.Pending);
        if (s.SourceVendors) Sources.Add("s_vendors", ScanStatus.Pending);
        if (s.SourceWeb) Sources.Add("s_web", ScanStatus.Pending);
        if (s.CustomSources.Count>0) Sources.Add("scan_custom", ScanStatus.Pending);
        if (s.SourceWinUpdate) Sources.Add("s_wu", ScanStatus.Pending);
    }

    readonly Dictionary<string, Stopwatch> timers = new();
    public bool VendorsPending => Sources.GetValueOrDefault("s_vendors") == ScanStatus.Running;
    public bool DriversPending => Sources.GetValueOrDefault("s_wu") == ScanStatus.Running;

    public string Duration(string key)
    {
        if (!timers.TryGetValue(key, out var timer)) return "—";
        var elapsed = timer.Elapsed;
        return elapsed.TotalSeconds < 1 ? "< 00:01" : elapsed.ToString(@"mm\:ss");
    }

    public string Timings() => string.Join(Environment.NewLine, Sources.Select(pair =>
        Loc.T(pair.Key) + "   " + (pair.Value switch
        {
            ScanStatus.Cached => Loc.T("scan_cached"),
            ScanStatus.Skipped => Loc.T("scan_skip"),
            ScanStatus.Partial => Loc.T("vendor_partial") + " " + VendorCount + "  " + Duration(pair.Key),
            ScanStatus.Error => Loc.T("res_fail") + "  " + Duration(pair.Key),
            ScanStatus.Stopped => Loc.T("scan_cancelled") + "  " + Duration(pair.Key),
            ScanStatus.Running => Loc.T("sub_checking") + "  " + Duration(pair.Key),
            _ => Duration(pair.Key)
        }))) + (VendorDetails == null ? "" : Environment.NewLine + VendorDetails);

    public void Pause(string key)
    {
        if (timers.TryGetValue(key, out var timer)) timer.Stop();
    }

    public void Set(string key, ScanStatus status)
    {
        if (!Sources.TryGetValue(key, out var old) || old is ScanStatus.Error or ScanStatus.Stopped) return;
        if (status == ScanStatus.Running)
        {
            // Resume instead of restarting when winget checks mappings and name matches.
            if (!timers.TryGetValue(key, out var timer)) timers[key] = timer = new Stopwatch();
            timer.Start();
        }
        else Pause(key);
        Sources[key] = status;
    }

    public void Finish(bool keepDrivers = false, bool keepVendors = false)
    {
        Clock.Stop();
        foreach (var (key,status) in Sources.ToArray())
        {
            if ((keepDrivers && key == "s_wu") || (keepVendors && key == "s_vendors")) continue;
            if (status is ScanStatus.Pending or ScanStatus.Running)
                Set(key, Cancelled ? ScanStatus.Stopped :
                    status==ScanStatus.Running && Failed ? ScanStatus.Error : ScanStatus.Skipped);
        }
    }
}
