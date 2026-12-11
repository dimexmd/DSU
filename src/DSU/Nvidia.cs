using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace DSU;

/// <summary>The NVIDIA video card found on this PC and its installed driver.</summary>
public sealed class NvGpu
{
    /// <summary>As Windows names it: "NVIDIA GeForce RTX 4060".</summary>
    public string Name { get; init; } = "";
    /// <summary>NVIDIA's own driver number: "621.47".</summary>
    public string Driver { get; init; } = "";
}

/// <summary>What NVIDIA's site says about the newest driver for this card (kept in the cache).</summary>
public sealed class NvidiaInfo
{
    public string Gpu { get; set; } = "";
    public bool Studio { get; set; }
    /// <summary>Product series / product ids on NVIDIA's site (looked up once per card).</summary>
    public int Psid { get; set; }
    public int Pfid { get; set; }
    public string Latest { get; set; } = "";
    public string Released { get; set; } = "";
    /// <summary>Official page of the driver (release notes, download button).</summary>
    public string DetailsUrl { get; set; } = "";
    /// <summary>Official installer on download.nvidia.com.</summary>
    public string DownloadUrl { get; set; } = "";
    public DateTime Checked { get; set; }
}

/// <summary>
/// NVIDIA driver check without the NVIDIA App: the card and driver come from the registry
/// (no WMI, no extra process), the newest driver from NVIDIA's own driver-search service.
/// DSU never installs the driver itself: it opens the official page or installer.
/// </summary>
public static class Nvidia
{
    const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    const string LookupUrl = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=";
    const string DriverUrl = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup";

    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DSU", SelfUpdate.Current.ToString()));
        return c;
    }

    /// <summary>
    /// The NVIDIA card with the newest driver (a removed old card can leave a stale registry entry
    /// with an older driver). Null when there is no NVIDIA card.
    /// </summary>
    public static NvGpu? Detect()
    {
#if DEBUG
        // Preview builds only: pretend a card is present ("name|32.0.15.9147"), for screenshots on a PC without NVIDIA.
        if (Environment.GetEnvironmentVariable("DSU_TEST_NVIDIA") is { Length: > 0 } fake && fake.Split('|') is { Length: 2 } f)
            return new NvGpu { Name = f[0], Driver = FromWindowsVersion(f[1]) ?? "" };
#endif
        NvGpu? best = null;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(DisplayClass);
            if (cls == null) return null;
            foreach (var sub in cls.GetSubKeyNames())
            {
                if (sub.Length != 4 || !sub.All(char.IsDigit)) continue; // 0000, 0001… ("Properties" is locked)
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k == null) continue;
                    var provider = k.GetValue("ProviderName") as string ?? "";
                    var device = k.GetValue("MatchingDeviceId") as string ?? "";
                    if (!provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
                        !device.Contains("ven_10de", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = (k.GetValue("DriverDesc") as string)?.Trim() ?? "";
                    var ver = FromWindowsVersion(k.GetValue("DriverVersion") as string);
                    if (name.Length == 0 || ver == null) continue;
                    if (best == null || Classifier.CompareVersions(ver, best.Driver) > 0)
                        best = new NvGpu { Name = name, Driver = ver };
                }
                catch { }
            }
        }
        catch { }
        return best;
    }

    /// <summary>Windows driver version → NVIDIA's number: "32.0.15.9147" → "591.47" (last 5 digits).</summary>
    public static string? FromWindowsVersion(string? v)
    {
        var parts = v?.Split('.');
        if (parts == null || parts.Length < 4) return null;
        var digits = parts[2] + parts[3];
        if (digits.Length < 5 || !digits.All(char.IsDigit)) return null;
        digits = digits[^5..];
        return $"{int.Parse(digits[..3])}.{digits[3..]}";
    }

    /// <summary>The installed-programs entry of the driver ("NVIDIA Graphics Driver 621.47", any language).</summary>
    public static bool IsDriverApp(InstalledApp a) =>
        a.Publisher.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
        DriverNumber.IsMatch(a.Version) && a.Name.Contains(a.Version);

    static readonly Regex DriverNumber = new(@"^\d{3,4}\.\d{2}$");

    /// <summary>Asks NVIDIA for the newest Game Ready (or Studio) driver for this card.</summary>
    public static async Task<NvidiaInfo?> CheckAsync(NvGpu gpu, bool studio, NvidiaInfo? prev, CancellationToken ct = default)
    {
        int psid, pfid;
        if (prev != null && prev.Gpu == gpu.Name && prev.Pfid > 0)
            (psid, pfid) = (prev.Psid, prev.Pfid);
        else
        {
            var ids = await FindProductAsync(gpu.Name, ct);
            if (ids == null) return null;
            (psid, pfid) = ids.Value;
        }

        // 57 = Windows 10 64-bit, 135 = Windows 11 (the same package serves both)
        int os = Environment.OSVersion.Version.Build >= 22000 ? 135 : 57;
        var url = $"{DriverUrl}&psid={psid}&pfid={pfid}&osID={os}&languageCode=1033&dch=1&numberOfResults=5" +
                  (studio ? "&upCRD=1" : "&isWHQL=1&sort1=0");
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
        var info = new NvidiaInfo { Gpu = gpu.Name, Studio = studio, Psid = psid, Pfid = pfid, Checked = DateTime.Now };
        if (!doc.RootElement.TryGetProperty("IDS", out var list) || list.ValueKind != JsonValueKind.Array) return info;
        foreach (var e in list.EnumerateArray())
        {
            if (!e.TryGetProperty("downloadInfo", out var d)) continue;
            string S(string key) => d.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
            if (S("Success") != "1" || S("IsBeta") == "1" || S("IsFeaturePreview") == "1") continue;
            if ((S("IsCRD") == "1") != studio) continue;
            var ver = S("Version");
            if (!DriverNumber.IsMatch(ver)) continue;
            info.Latest = ver;
            var rel = S("ReleaseDateTime"); // "Tue Dec 01, 2026"
            info.Released = DateTime.TryParseExact(rel, "ddd MMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var day) ? day.ToString("dd.MM.yyyy") : rel;
            info.DetailsUrl = OfficialUrl(S("DetailsURL")) ?? "https://www.nvidia.com/drivers/";
            info.DownloadUrl = OfficialUrl(S("DownloadURL")) ?? info.DetailsUrl;
            break;
        }
        return info;
    }

    /// <summary>Only https links on nvidia.com are opened.</summary>
    static string? OfficialUrl(string u) =>
        Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host.Equals("nvidia.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".nvidia.com", StringComparison.OrdinalIgnoreCase))
            ? uri.ToString() : null;

    /// <summary>
    /// Card name → (series id, product id) from NVIDIA's product list. Desktop and laptop cards
    /// can share a name ("GeForce GTX 1080"): then the "(Notebooks)" series is taken only on a PC with a battery.
    /// </summary>
    static async Task<(int psid, int pfid)?> FindProductAsync(string gpuName, CancellationToken ct)
    {
        var want = Key(gpuName);
        var products = XDocument.Parse(await Http.GetStringAsync(LookupUrl + "3", ct))
            .Descendants("LookupValue")
            .Select(x => (name: (string?)x.Element("Name") ?? "", pfid: (int?)x.Element("Value") ?? 0, psid: (int?)x.Attribute("ParentID") ?? 0))
            .Where(x => x.pfid > 0 && Key(x.name) == want)
            .ToList();
        if (products.Count == 0) return null;
        if (products.Count == 1) return (products[0].psid, products[0].pfid);

        var notebookSeries = XDocument.Parse(await Http.GetStringAsync(LookupUrl + "2", ct))
            .Descendants("LookupValue")
            .Where(x => ((string?)x.Element("Name") ?? "").Contains("Notebook", StringComparison.OrdinalIgnoreCase))
            .Select(x => (int?)x.Element("Value") ?? 0)
            .ToHashSet();
        bool laptop = SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery &&
                      SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.Unknown;
        var pick = products.FirstOrDefault(p => notebookSeries.Contains(p.psid) == laptop);
        if (pick.pfid == 0) pick = products[0];
        return (pick.psid, pick.pfid);
    }

    /// <summary>"NVIDIA GeForce RTX 4060" and "GeForce RTX 4060" → "geforcertx4060".</summary>
    static string Key(string name) =>
        Regex.Replace(name.Replace("NVIDIA", "", StringComparison.OrdinalIgnoreCase).ToLowerInvariant(), @"[^a-z0-9]", "");
}
