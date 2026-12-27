using System.Text.Json;
using Microsoft.Win32;

namespace DSU;

public sealed class Settings
{
    public bool ClassicView { get; set; }
    public string Language { get; set; } = "ru";
    /// <summary>"system" (as in Windows), "light" or "dark".</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Left menu color: "navy", "blue", "sky" or "light".</summary>
    public string NavColor { get; set; } = "blue";
    public int CheckIntervalHours { get; set; } = 6;
    /// <summary>Check when the app starts, independently of the periodic schedule.</summary>
    public bool CheckAtStartup { get; set; } = true;
    public bool AutoCheck { get; set; } = true;
    public bool AutoStart { get; set; }
    public bool NotifyOnUpdates { get; set; } = true;
    /// <summary>The window's ✕ exits DSU: "ask" first or "exit" right away.</summary>
    public string CloseAction { get; set; } = "ask";
    /// <summary>Window position/size (x, y, width, height) and whether it was maximized.</summary>
    public int[]? WindowBounds { get; set; }
    public bool WindowMaximized { get; set; }
    /// <summary>Width of the left menu (logical px), set by dragging its border.</summary>
    public int NavWidth { get; set; } = 230;
    /// <summary>Statuses unticked in the "Статус" column filter.</summary>
    public List<string> HiddenStatuses { get; set; } = new();
    public List<string> ProgramGroupOrder { get; set; } = new();
    /// <summary>Column widths per list view, in logical (96 dpi) pixels.</summary>
    public Dictionary<string, int[]> ColumnWidths { get; set; } = new();
    public bool CheckSelfUpdate { get; set; } = true;
    /// <summary>Also take test builds (GitHub pre-releases) when DSU updates itself.</summary>
    public bool TestBuilds { get; set; } = false;
    /// <summary>winget's main catalog.</summary>
    public bool SourceWinget { get; set; } = true;
    /// <summary>Microsoft Store apps (also through winget).</summary>
    public bool SourceMsStore { get; set; } = true;
    /// <summary>Ask the Chocolatey catalog about programs winget doesn't know (version only).</summary>
    public bool SourceVendors { get; set; } = true;
    public bool SourceWeb { get; set; } = true;
    /// <summary>Chocolatey installed on this PC: check and update the programs installed through it.</summary>
    public bool SourceChoco { get; set; } = true;
    /// <summary>Program name → "winget" / "choco": which source updates a program that both know.</summary>
    public Dictionary<string, string> SourceChoice { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Check the NVIDIA video driver on NVIDIA's site (only when an NVIDIA card is present).</summary>
    public bool SourceNvidia { get; set; } = true;
    /// <summary>Driver updates offered by Windows Update.</summary>
    public bool SourceWinUpdate { get; set; } = true;
    /// <summary>Studio driver instead of Game Ready.</summary>
    public bool NvidiaStudio { get; set; }
    public List<string> PortableFolders { get; set; } = new();
    /// <summary>winget ids (or names for apps without id) the user chose to ignore.</summary>
    public List<string> Ignored { get; set; } = new();
    /// <summary>Names of unrecognized programs hidden from "Не опознаны".</summary>
    public List<string> IgnoredApps { get; set; } = new();
    /// <summary>User's mapping: installed program name → winget id (for programs winget didn't link itself).</summary>
    public Dictionary<string, string> Mappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>winget id → version the user chose to skip (the next version is shown again).</summary>
    public bool DeleteNewShortcuts { get; set; } = true;
    /// <summary>Program name → user's own source (GitHub / web page).</summary>
    public Dictionary<string, CustomSource> CustomSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PackageOptions> PackageOptions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SkippedVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Extra ids the user marked as "updates itself".</summary>
    public List<string> SelfUpdatingExtra { get; set; } = new();
    /// <summary>Built-in "updates itself" ids the user un-marked.</summary>
    public List<string> SelfUpdatingRemoved { get; set; } = new();
    public DateTime? LastCheck { get; set; }
    public DateTime? LastSelfCheck { get; set; }

    // Portable first: settings live next to DSU.exe in "DSU-data".
    // If that folder is not writable (e.g. Program Files), fall back to %LOCALAPPDATA%\DSU.
    public static string DataDir { get; } = ResolveDataDir();

    static string ResolveDataDir()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "DSU-data");
        try
        {
            Directory.CreateDirectory(local);
            var probe = Path.Combine(local, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return local;
        }
        catch
        {
            var app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DSU");
            Directory.CreateDirectory(app);
            return app;
        }
    }

    static string FilePath => Path.Combine(DataDir, "settings.json");
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                // The serializer creates its own dictionaries, without the case-insensitive comparer.
                s.SourceChoice = IgnoreCase(s.SourceChoice);
                s.Mappings = IgnoreCase(s.Mappings);
                s.CustomSources = IgnoreCase(s.CustomSources);
                s.PackageOptions = IgnoreCase(s.PackageOptions);
                s.SkippedVersions = IgnoreCase(s.SkippedVersions);
                return s;
            }
        }
        catch (JsonException)
        {
            // Keep the damaged file: the next Save would overwrite the user's lists for good.
            try { File.Copy(FilePath, FilePath + ".bad", overwrite: true); } catch { }
        }
        catch { }
        return new Settings();
    }

    static Dictionary<string, T> IgnoreCase<T>(Dictionary<string, T>? source)
    {
        var res = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (source != null) foreach (var (k, v) in source) res[k] = v;
        return res;
    }

    public void Save()
    {
        // Through a temporary file: a power cut while writing must not leave half of the settings.
        var temp = FilePath + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Opt));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch { }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // The name before 2.0.8, kept on purpose: a new one would leave the old entry and start the app twice.
    const string RunName = "DIMEX Software Updater";

    public static void ApplyAutoStart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k == null) return;
            if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --minimized");
            else k.DeleteValue(RunName, throwOnMissingValue: false);
        }
        catch { }
    }
}
