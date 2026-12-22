namespace DSU;

public enum InstallScope { Machine, User, Store, Portable }

public enum StoreCheck { Pending, NoUpdate, Manual, Failed }

public sealed class InstalledApp
{
    public string Name { get; init; } = "";
    internal string? SuggestionProvider { get; set; }
    public string? SuggestedUrl { get; init; }
    public string? WingetId { get; set; }
    public string? VendorKey { get; set; }
    public DateTime VendorCheckedUtc { get; set; }
    public string? VendorVersion { get; set; }
    public string Version { get; set; } = "";
    public string Publisher { get; init; } = "";
    public StoreCheck StoreResult { get; set; }
    public string? PackageArchitecture { get; init; }
    public string? BundleVersion { get; set; }
    public string? CatalogDiagnostic { get; set; }
    public string? CatalogVersion { get; set; }

    // Builds through test-42 kept older catalog versions only in the diagnostic.
    internal void RestoreCatalogVersion()
    {
        const string prefix = "older:";
        if (Scope == InstallScope.Store && CatalogVersion == null &&
            CatalogDiagnostic?.StartsWith(prefix, StringComparison.Ordinal) == true &&
            System.Version.TryParse(CatalogDiagnostic[prefix.Length..], out var catalog) &&
            System.Version.TryParse(BundleVersion ?? Version, out var installed) &&
            catalog.Revision >= 0 && catalog < installed)
            CatalogVersion = catalog.ToString();
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsWingetSource => Scope == InstallScope.Store &&
        (string.Equals(PackageFamilyName, "Microsoft.Winget.Source_8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(PackageFamilyName, "Microsoft.Winget.Fonts.Source_8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase));
    // https://learn.microsoft.com/windows/whats-new/deprecated-features
    // Microsoft.MSPaint is Paint 3D. Current Paint uses Microsoft.Paint.
    static readonly HashSet<string> RetiredFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Microsoft3DViewer_8wekyb3d8bbwe",
        "Microsoft.MSPaint_8wekyb3d8bbwe",
        "Microsoft.WindowsMaps_8wekyb3d8bbwe",
        "Microsoft.3DBuilder_8wekyb3d8bbwe",
        "Microsoft.549981C3F5F10_8wekyb3d8bbwe", // Cortana
        "Microsoft.Windows.DevHome_8wekyb3d8bbwe",
        "Microsoft.Office.OneNote_8wekyb3d8bbwe", // Windows 10 UWP app only
        "microsoft.windowscommunicationsapps_8wekyb3d8bbwe",
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool RetiredStoreApp => Scope == InstallScope.Store &&
        PackageFamilyName != null && RetiredFamilies.Contains(PackageFamilyName);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool SupportEnded => RetiredStoreApp ||
        (Scope is InstallScope.Machine or InstallScope.User &&
         Version.StartsWith("14.", StringComparison.Ordinal) &&
         System.Text.RegularExpressions.Regex.IsMatch(Name, @"^Microsoft Office\b.*\b2010\b",
             System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));

    public string? PackageFamilyName { get; init; }
    public InstallScope Scope { get; init; }
    public string? InstallLocation { get; init; }
    /// <summary>DisplayIcon from the registry, main exe for portable, logo file for Store apps.</summary>
    public string? IconPath { get; init; }
    /// <summary>Uninstall command from the registry (empty for Store / portable).</summary>
    public string? UninstallString { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => Scope == InstallScope.Portable
        ? $"portable|{IconPath}|{Version}" : Name + "|" + Version;
    /// <summary>True when winget knows this program (has a winget/msstore source).</summary>
    public bool Recognized { get; set; }
    /// <summary>Id of the Chocolatey package this program was installed with (null = not through Chocolatey).</summary>
    public string? ChocoId { get; set; }
}

public sealed class WingetEntry
{
    public string Name { get; init; } = "";
    public string Id { get; set; } = "";
    public string Version { get; init; } = "";
    public string Available { get; init; } = "";
    public string Source { get; init; } = "";
}

public enum UpdState { Available, Queued, Waiting, Running, Done, Failed, SelfUpdating }

public sealed class UpdateItem
{
    public string Name { get; init; } = "";
    public string Id { get; init; } = "";
    public string Current { get; init; } = "";
    public string Available { get; init; } = "";
    public string Source { get; init; } = "winget";
    public UpdState State { get; set; }
    public string Note { get; set; } = "";
    public bool Ignored { get; set; }
    /// <summary>Key of the matching installed program (its icon and its row in the list).</summary>
    public string? IconKey { get; set; }
    /// <summary>Found by the user's mapping (winget didn't link it itself): installed with "winget install".</summary>
    public bool Mapped { get; set; }
    /// <summary>The user chose to skip exactly this available version.</summary>
    public bool Skipped { get; set; }
    /// <summary>The same program can also be updated through the other source (winget ⇄ Chocolatey).</summary>
    public string? AltSource { get; set; }
    public string? AltId { get; set; }
    public string? AltAvailable { get; set; }
    public string? AltCurrent { get; set; }
    public string? AltName { get; set; }
}

/// <summary>One progress line written by the update worker.</summary>
public sealed class JobEvent
{
    public string Id { get; set; } = "";
    public UpdState State { get; set; }
    /// <summary>Loc key of the explanation, e.g. "x_busy_ok".</summary>
    public string What { get; set; } = "";
    public string Arg { get; set; } = "";
    public bool JobDone { get; set; }
    /// <summary>Progress-only event: "download" or "install". Empty for state changes.</summary>
    public string Phase { get; set; } = "";
    /// <summary>Download percent, -1 when unknown.</summary>
    public int Percent { get; set; } = -1;
    /// <summary>On failure: the winget command and the last lines it printed (shown in the journal).</summary>
    public string Detail { get; set; } = "";
}

public sealed class Job
{
    public List<JobItem> Items { get; set; } = new();
    public string ProgressFile { get; set; } = "";
    /// <summary>Delete desktop shortcuts that appear during the updates.</summary>
    public bool DeleteShortcuts { get; set; }
}

public sealed class JobItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Source { get; set; } = "winget";
    /// <summary>true = "winget install --id" (mapped program), false = "winget upgrade".</summary>
    public bool Install { get; set; }
    public PackageOptions Options { get; set; } = new();
    /// <summary>Where the program is installed by the registry: "machine", "user" or "" (unknown).</summary>
    public string InstalledScope { get; set; } = "";
    internal bool IsWinget => Source != Choco.Src && Source != WinUpdate.Src;
    internal bool IsUserPackage => IsWinget && (Source == Winget.Store ||
        Options.Scope == "user" || (Options.Scope == "" && InstalledScope == "user"));
}

/// <summary>Per-program install settings ("Параметры обновления").</summary>
public sealed class PackageOptions
{
    /// <summary>"" = as winget decides, "machine" = for all users, "user" = for this user.</summary>
    public string Scope { get; set; } = "";
    /// <summary>Show the installer's own window instead of a silent install.</summary>
    public bool Interactive { get; set; }
    /// <summary>Install even if the file's hash differs from winget's record (less safe).</summary>
    public bool SkipHash { get; set; }

    public bool IsDefault => Scope == "" && !Interactive && !SkipHash;
}
