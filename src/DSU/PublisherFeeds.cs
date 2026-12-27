using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSU;

// Only built-in, read-only endpoints. A catalog entry cannot supply an arbitrary URL or pattern.
internal static class PublisherFeeds
{
    internal sealed record Feed(string Url, string Label, string? Pattern = null, string? Page = null);
    const string Crystal = "https://crystalmark.info/en/download/";
    const string DotNet = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";
    const string DotNetPage = "https://dotnet.microsoft.com/download/dotnet/10.0";
    internal static readonly Dictionary<string, Feed> All = new()
    {
        ["iptv"] = new("https://borpas.info/iptvplayer", "BorPas-Soft", @">версия (\d+\.\d+)</div>"),
        ["speedfan"] = new("https://www.almico.com/sfdownload.php", "Almico", @"<b>SpeedFan (\d+\.\d+)</b>"),
        ["veeam"] = new("https://www.veeam.com/kb2683", "Veeam", @">(\d+\.\d+\.\d+\.\d+)</td>"),
        ["chrome"] = new("https://versionhistory.googleapis.com/v1/chrome/platforms/win64/channels/stable/versions?pageSize=1",
            "Google", Page: "https://www.google.com/chrome/"),
        ["edge"] = new("https://edgeupdates.microsoft.com/api/products?view=enterprise",
            "Microsoft", Page: "https://www.microsoft.com/edge/download"),
        ["desktop10"] = new(DotNet, "Microsoft", Page: DotNetPage),
        ["asp10"] = new(DotNet, "Microsoft", Page: DotNetPage),
        ["virtual"] = new("https://download.virtualbox.org/virtualbox/LATEST-STABLE.TXT", "Oracle",
            @"^([0-9.]+)\s*$", "https://www.virtualbox.org/wiki/Downloads"),
        ["vlc"] = new("https://update.videolan.org/vlc/status-win-x64", "VideoLAN",
            @"^([0-9.]+)\r?\n", "https://www.videolan.org/vlc/"),
        ["info"] = new(Crystal, "Crystal Dew World", @"CrystalDiskInfo (\d+\.\d+\.\d+) (?:&#8211;|\|)",
            Crystal + "#CrystalDiskInfo"),
        ["mark"] = new(Crystal, "Crystal Dew World", @"CrystalDiskMark (\d+\.\d+\.\d+) (?:&#8211;|\|)",
            Crystal + "#CrystalDiskMark"),
        ["mirc"] = new("https://www.mirc.com/get.html", "mIRC", @"<strong>mIRC v([0-9.]+)</strong>"),
        ["winscp"] = new("https://winscp.net/eng/download.php", "WinSCP", @"href=""/download/WinSCP-([0-9.]+)-Setup\.exe/download"""),
        ["rar"] = new("https://www.rarlab.com/download.htm", "RARLAB", @"<b>WinRAR 64-bit ([0-9.]+)</b>"),
        ["aida"] = new("https://www.aida64.com/downloads", "FinalWire",
            @"Stable Downloads[\s\S]{0,1500}?>AIDA64 Extreme\s*</a>[^\n]{0,300}\s*<td class=""version"">([0-9.]+)</td>"),
        ["klite"] = new("https://codecguide.com/download_k-lite_codec_pack_full.htm", "Codec Guide",
            @"<h4>Version ([0-9.]+) Full ~"),
        ["antigravity"] = new("https://antigravity.google/docs/changelog/", "Google",
            @"id=""rel-hub-([0-9.]+)"""),
        ["iobit"] = new("https://www.iobit.com/en/iobit-software-updater.php", "IObit",
            @"class=""offer_support"">V ([0-9.]+) \|"),
        ["ucheck"] = new("https://adlice.com/docs/ucheck/release-notes/changelog/", "Adlice Software",
            @"(?:^|\n)V([0-9.]+) \d{2}/\d{2}/\d{4}\s*===")
    };

    static PublisherFeeds()
    {
        foreach (var arch in new[] { "x86", "arm64" })
        {
            var platform = arch == "x86" ? "win" : "win_arm64";
            All["chrome-" + arch] = All["chrome"] with { Url = All["chrome"].Url.Replace("/win64/", "/" + platform + "/") };
            All["edge-" + arch] = All["edge"];
            All["vlc-" + arch] = All["vlc"] with { Url = All["vlc"].Url.Replace("-x64", "-" + arch) };
        }
    }

    internal static string? Read(string key, string body)
    {
        string? value;
        if (All[key].Pattern is { } pattern)
            value = Regex.Match(body, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500)).Groups[1].Value;
        else
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var parts = key.Split('-');
            var arch = parts.Length == 2 ? parts[1] : "x64";
            key = parts[0];
            if (key == "chrome") value = root.GetProperty("versions")[0].GetProperty("version").GetString();
            else if (key == "edge")
                value = root.EnumerateArray().Single(p => p.GetProperty("Product").GetString() == "Stable")
                    .GetProperty("Releases").EnumerateArray()
                    .Where(r => r.GetProperty("Platform").GetString() == "Windows" && r.GetProperty("Architecture").GetString() == arch)
                    .Select(r => r.GetProperty("ProductVersion").GetString()).Where(v => Version.TryParse(v, out _))
                    .OrderByDescending(v => Version.Parse(v!)).FirstOrDefault();
            else
            {
                if (root.GetProperty("support-phase").GetString() == "eol") return null;
                var latest = root.GetProperty("latest-release").GetString();
                if (latest == null || !latest.StartsWith("10.0.")) return null;
                value = root.GetProperty("releases").EnumerateArray().First(r => r.GetProperty("release-version").GetString() == latest)
                    .GetProperty(key == "desktop10" ? "windowsdesktop" : "aspnetcore-runtime").GetProperty("version").GetString();
            }
        }
        return value != null && Regex.IsMatch(value, @"\A\d+(?:\.\d+){1,3}\z") ? value : null;
    }
}
