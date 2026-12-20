using System.Text.RegularExpressions;

namespace DSU;

public enum RowStatus
{
    Update,        // an update is available (or being installed / failed)
    WebUpdate,     // not in winget, but the Chocolatey catalog knows a newer version (download from the site)
    Latest,        // winget knows it and there is nothing newer
    Unknown,       // no source knows it
    SelfUpdating,  // updates itself (browser, Office, antivirus…)
    SelfUpdate,    // updates itself, but a newer version than the installed one is out (shown with both versions)
    Game,          // updated by Steam / a game launcher
    Store,         // Microsoft Store app — the Store updates it
    Component,     // driver, runtime part, Windows update…
    Abandoned,     // no longer supported — better removed
    Ignored,       // hidden by the user
    Retired,       // confirmed end of support
}

/// <summary>One line of the "Программы" list: an installed program and/or its update.</summary>
public sealed class ProgramRow
{
    readonly string _name = "";
    public string Name
    {
        get => App?.Scope == InstallScope.Store &&
            string.Equals(App.PackageFamilyName, "microsoft.windowscommunicationsapps_8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase)
            ? Loc.T("mail_calendar") : _name;
        init => _name = value;
    }
    public bool Unsupported => Status is RowStatus.Retired or RowStatus.Abandoned;
    public InstalledApp? App { get; init; }
    public UpdateItem? Item { get; init; }
    public RowStatus Status { get; internal set; }
    public bool VersionSkipped => Item is { Skipped: true, Ignored: false } || CatalogSkipped;
    bool CatalogSkipped { get; set; }

    // Keep the identity independent of the installed version and translated source label.
    internal string? SkipKey => Item?.Id ?? (App == null ? null : App.Scope switch
    {
        InstallScope.Portable => "portable|" + (App.IconPath ?? App.Name),
        InstallScope.Store => "store|" + (App.PackageFamilyName ?? App.Name),
        _ => "web|" + App.Name
    });

    internal void ApplyCatalogSkip(Dictionary<string, string> versions)
    {
        if (Item == null && Status is (RowStatus.WebUpdate or RowStatus.SelfUpdate) &&
            Available.Length > 0 && SkipKey is { } key && versions.TryGetValue(key, out var v) && v == Available)
        {
            CatalogSkipped = true;
            Status = RowStatus.Ignored;
        }
    }
    public bool StorePage => Item == null && App is { Scope: InstallScope.Store, IsWingetSource: false, RetiredStoreApp: false } && Status != RowStatus.Ignored;
    public bool ShowStoreButton => StorePage && Status != RowStatus.Latest;
    public string Installed => StorePage && WebVersion != null && App?.BundleVersion is { } bundle ? bundle :
        Item?.Current is { Length: > 0 } c ? c : App?.Version ?? "";
    public string Available => Item?.Available ?? WebVersion ?? "";
    /// <summary>From the Chocolatey catalog, for programs winget doesn't know.</summary>
    public string? WebVersion { get; init; }
    public string StoreUrl => App?.PackageFamilyName is { Length: > 0 } family
        ? "ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(family)
        : Item?.Source == Winget.Store ? "ms-windows-store://pdp/?ProductId=" + Uri.EscapeDataString(Item.Id)
        : "ms-windows-store://downloadsandupdates";
    public bool HasStoreLink => StorePage || Item?.Source == Winget.Store ||
        (App is { Scope: InstallScope.Store, IsWingetSource: false, RetiredStoreApp: false } &&
         !string.IsNullOrWhiteSpace(App.PackageFamilyName));
    public string? Website => !HasStoreLink &&
        (string.Equals(Item?.Id, "Anthropic.Claude", StringComparison.OrdinalIgnoreCase) ||
         (Item == null && Name.Equals("Claude", StringComparison.OrdinalIgnoreCase) &&
          App?.Publisher?.StartsWith("Anthropic", StringComparison.OrdinalIgnoreCase) == true))
        ? "https://claude.ai/download" : WebUrl;
    public string? WebUrl { get; init; }
    /// <summary>Direct link to the official installer (NVIDIA driver).</summary>
    public string? DownloadUrl { get; init; }
    public string? SourceText { get; init; }
    /// <summary>Extra line for the program card (e.g. which NVIDIA card and driver type).</summary>
    public string? Note { get; init; }
    /// <summary>The first number of the version changes (or the second one for 0.x): 30 → 31.</summary>
    public bool Major => Available.Length > 0 && Classifier.IsMajor(Installed, Available);
    public string? IconKey => Item?.IconKey ?? App?.Key;

    /// <summary>Order in the list: updates first, then the rest by importance.</summary>
    public int SortGroup => Status switch
    {
        RowStatus.Update or RowStatus.WebUpdate => 0,
        RowStatus.Latest => 1,
        RowStatus.Unknown or RowStatus.Abandoned => 2,
        RowStatus.SelfUpdate or RowStatus.SelfUpdating or RowStatus.Game or RowStatus.Store or RowStatus.Retired => 3,
        RowStatus.Component => 4,
        _ => 5,
    };
}

/// <summary>Sorts programs that winget doesn't know into components, games and self-updating apps.</summary>
public static class Classifier
{
    static readonly Regex ComponentName = new(
        @"driver|драйвер|redistributable|\bruntime\b|\bSDK\b|^update for|\(KB\d+\)|maintenance service|health tools|" +
        @"health check|проверка работоспособности|management engine|localdb|management objects|clr types|" +
        @"\bopenssl\b|winpcap|npcap|plugin service|download assistant|silverlight|usb adapter|" +
        @"visual c\+\+|\bvcredist\b|language pack|языковой пакет|\bhelper\b|\bservice pack\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static readonly string[] SelfUpdatingNames =
    {
        "Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Firefox", "Microsoft Office", "Microsoft 365",
        "Microsoft Word", "Microsoft Excel", "Microsoft PowerPoint", "Microsoft Outlook", "Microsoft Teams",
        "Microsoft OneDrive", "Bitdefender", "Kaspersky", "ESET", "Avast", "AVG", "Malwarebytes",
        "Steam", "Epic Games Launcher", "Discord", "Spotify", "Telegram", "Viber", "Zoom", "Opera", "Brave",
        "Claude", "Yandex", "Яндекс",
        "Rockstar Games", // SDK and Social Club: Rockstar Games Launcher updates them itself
    };

    static readonly string[] GameFolders =
    {
        @"\steamapps\", @"\Epic Games\", @"\Ubisoft Game Launcher\", @"\EA Games\", @"\Origin Games\",
        @"\GOG Galaxy\Games\", @"\Rockstar Games\", @"\Battle.net\",
    };

    public static bool IsComponent(InstalledApp a) => ComponentName.IsMatch(a.Name);

    /// <summary>Programs whose makers stopped supporting them; old ones can be unsafe.</summary>
    static readonly Regex AbandonedName = new(
        @"silverlight|winpcap|adobe flash|flash player|shockwave|quicktime|registry mechanic|your uninstaller|" +
        @"^unlocker\b|java\(tm\) [67]\b|java [67] update|internet explorer|windows live|picasa|winrar 3\.|" +
        @"skype 7|ccleaner 5\.|cleanmy\W*pc",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsAbandoned(InstalledApp a) => AbandonedName.IsMatch(a.Name);

    public static bool IsSelfUpdatingName(string name) =>
        SelfUpdatingNames.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase));

    static readonly Regex GameName = new(
        @"counter-strike|need for speed|grand theft auto|\bgta\b|euro truck|american truck|efootball|pro evolution|\bpes 20|\bfifa\b|" +
        @"call of duty|battlefield|assassin|far cry|the sims|minecraft|world of tanks|half-life|witcher|cyberpunk",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Web apps installed from a browser (Edge/Chrome "install this site as an app"): the browser updates them.</summary>
    public static bool IsWebApp(InstalledApp a) =>
        a.UninstallString is { } u &&
        (u.Contains("--uninstall-app-id", StringComparison.OrdinalIgnoreCase) || u.Contains("_proxy.exe", StringComparison.OrdinalIgnoreCase));

    public static bool IsGame(InstalledApp a) =>
        GameName.IsMatch(a.Name) ||
        a.Publisher.Contains("repack", StringComparison.OrdinalIgnoreCase) ||
        (a.InstallLocation is { } loc && GameFolders.Any(g => loc.Contains(g, StringComparison.OrdinalIgnoreCase))) ||
        a.Publisher.Equals("Valve", StringComparison.OrdinalIgnoreCase) ||
        a.Publisher.Contains("Konami", StringComparison.OrdinalIgnoreCase) ||
        a.Publisher.Equals("SCS Software", StringComparison.OrdinalIgnoreCase);

    /// <summary>Name without a trailing version, for searching winget: "WinSCP 6.7.1" → "WinSCP".</summary>
    public static string SearchName(string name)
    {
        var s = Regex.Replace(name, @"\s*[\(\[].*?[\)\]]", "");
        s = Regex.Replace(s, @"[,\s]+(версия|version|v)?\s*\d+(\.\d+)+.*$", "", RegexOptions.IgnoreCase);
        s = s.Replace("®", "").Replace("™", "").Trim(' ', '-', ',', '_');
        return s.Length >= 2 ? s : name;
    }

    public static bool IsMajor(string current, string available)
    {
        static List<long> P(string v) => Regex.Matches(v, @"\d+").Select(m => long.TryParse(m.Value, out var n) ? n : 0).ToList();
        var a = P(current); var b = P(available);
        if (a.Count == 0 || b.Count == 0) return false;
        if (a[0] != b[0]) return b[0] > a[0];
        return a[0] == 0 && a.Count > 1 && b.Count > 1 && b[1] > a[1];
    }

    /// <summary>Compares dotted versions number by number ("1.10" > "1.9"). Returns &gt;0 when a is newer.</summary>
    public static int CompareVersions(string a, string b)
    {
        static List<long> Parts(string v) =>
            Regex.Matches(v, @"\d+").Select(m => long.TryParse(m.Value, out var n) ? n : 0).ToList();
        var x = Parts(a); var y = Parts(b);
        for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
        {
            long p = i < x.Count ? x[i] : 0, q = i < y.Count ? y[i] : 0;
            if (p != q) return p.CompareTo(q);
        }
        return 0;
    }
}
