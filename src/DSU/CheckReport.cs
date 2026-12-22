using System.Diagnostics;

namespace DSU;

internal enum ScanStatus { Pending, Running, Finished, Cached, Skipped, Error, Stopped }

internal sealed class CheckReport
{
    public Dictionary<string, ScanStatus> Sources { get; } = new();
    public Stopwatch Clock { get; } = Stopwatch.StartNew();
    public bool Cancelled { get; set; }
    public bool Failed { get; set; }
    public int Candidates { get; set; }
    public int Completed => Sources.Values.Count(v => v is not (ScanStatus.Pending or ScanStatus.Running or ScanStatus.Stopped));
    public bool HasErrors => Failed || Sources.ContainsValue(ScanStatus.Error);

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

    public void Set(string key, ScanStatus status)
    {
        if (Sources.TryGetValue(key, out var old) && old != ScanStatus.Error)
            Sources[key] = status;
    }

    public void Finish()
    {
        Clock.Stop();
        foreach (var (key,status) in Sources.ToArray())
            if (status is ScanStatus.Pending or ScanStatus.Running)
                Set(key, Cancelled ? ScanStatus.Stopped :
                    status==ScanStatus.Running && Failed ? ScanStatus.Error : ScanStatus.Skipped);
    }
}
