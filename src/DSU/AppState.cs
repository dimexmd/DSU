using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DSU;

/// <summary>All app data and the two long operations: checking and installing.</summary>
public sealed class AppState
{
    static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    /// <summary>Programs that update themselves: winget is not used for them.</summary>
    static readonly string[] BuiltInSelfUpdating =
    {
        "Anthropic.Claude", "Google.Chrome", "Microsoft.Edge", "Microsoft.EdgeWebView2Runtime",
        "Mozilla.Firefox", "Discord.Discord", "Spotify.Spotify", "Microsoft.Teams", "Opera.Opera",
        "Brave.Brave", "Telegram.TelegramDesktop", "Valve.Steam", "Microsoft.OneDrive", "Rakuten.Viber",
    };

    public Settings Settings { get; } = Settings.Load();
    public List<InstalledApp> Apps { get; private set; } = new();
    public List<UpdateItem> Items { get; private set; } = new();
    public bool Checking { get; private set; }
    public string? LastError { get; private set; }
    public SelfUpdate.Release? NewDsu { get; private set; }
    /// <summary>Result of the last DSU self-check, readable (shown in settings).</summary>
    public string SelfStatus { get; private set; } = "";
    public DateTime? NextCheck { get; set; }
    /// <summary>winget's catalog could not be read: the list shows the updates of the last good check.</summary>
    public bool Offline { get; private set; }
    int _offlineChecks;
    /// <summary>Sooner than the usual schedule while offline: 15 minutes, 30 minutes, then hourly.</summary>
    internal TimeSpan? RetryDelay => !Offline ? null
        : TimeSpan.FromMinutes(_offlineChecks <= 1 ? 15 : _offlineChecks == 2 ? 30 : 60);
    /// <summary>How long the last check took (this session only).</summary>
    public TimeSpan? LastCheckDuration { get; private set; }
    DateTime _checkStarted;

    /// <summary>NVIDIA card on this PC (read from the registry; null = none).</summary>
    public NvGpu? Gpu { get; private set; }
    /// <summary>Newest NVIDIA driver for that card, from NVIDIA's site (kept in the cache).</summary>
    public NvidiaInfo? NvidiaLatest { get; private set; }

    /// <summary>Program icons by InstalledApp.Key; loaded once and reused between checks.</summary>
    public Dictionary<string, Bitmap> IconsByKey { get; private set; } = new();
    public int IconsVersion { get; private set; }

    public bool JobRunning => _jobItems != null;
    public int JobDone => _jobDone;
    public int JobTotal => _jobItems?.Count ?? 0;

    public event Action? Changed;
    /// <summary>What the running check is doing now (Loc key), for the overlay.</summary>
    public string CheckStage { get; private set; } = "";
    public event Action? StageChanged;
    List<WinUpdate.Driver>? _wuDrivers;
    DateTime _wuCheckedUtc;
    Task<List<WinUpdate.Driver>>? _driverSearch;
    bool DriverCacheValid => _wuDrivers != null && _wuCheckedUtc <= DateTime.UtcNow &&
        DateTime.UtcNow - _wuCheckedUtc < TimeSpan.FromHours(24);
    CancellationTokenSource? _scan;
    internal CheckReport? Report { get; private set; }
    internal bool Stopping => _scan?.IsCancellationRequested == true;
    internal bool CanStop => _scan is { IsCancellationRequested: false };
    internal void StopCheck() => _scan?.Cancel();

    void Stage(string key)
    {
        _scan?.Token.ThrowIfCancellationRequested();
        CheckStage = key;
        StageChanged?.Invoke();
        _scan?.Token.ThrowIfCancellationRequested();
    }
    /// <summary>Download/install progress of the current item (doesn't rebuild the lists).</summary>
    public event Action? ProgressChanged;

    public UpdateItem? Current { get; private set; }
    public string CurrentPhase { get; private set; } = "";
    public int CurrentPercent { get; private set; } = -1;
    public event Action<List<UpdateItem>>? NewUpdatesFound;
    /// <summary>An update batch ended: what was updated and what failed.</summary>
    public event Action<List<UpdateItem>, List<UpdateItem>>? JobFinished;

    readonly HashSet<string> _notified = new(Cmp);

    void Raise() => Changed?.Invoke();

    public bool IsActionable(UpdateItem i) =>
        !i.Ignored && !i.Skipped && i.State is UpdState.Available or UpdState.Failed && !IsSelfUpdating(i.Id, i.Name);

    public IEnumerable<UpdateItem> Actionable => Items.Where(IsActionable);

    // ---- self-updating / ignore ---------------------------------------------------------

    /// <summary>By winget id, and also by program name (Viber, Chrome… whatever id winget gives them).</summary>
    public bool IsSelfUpdating(string id, string name = "") =>
        Settings.SelfUpdatingExtra.Contains(id, Cmp) ||
        ((BuiltInSelfUpdating.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ||
          (name.Length > 0 && Classifier.IsSelfUpdatingName(name))) &&
         !Settings.SelfUpdatingRemoved.Contains(id, Cmp));

    public void SetSelfUpdating(UpdateItem it, bool on)
    {
        Settings.SelfUpdatingExtra.RemoveAll(x => Cmp.Equals(x, it.Id));
        Settings.SelfUpdatingRemoved.RemoveAll(x => Cmp.Equals(x, it.Id));
        bool builtIn = BuiltInSelfUpdating.Any(p => it.Id.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || Classifier.IsSelfUpdatingName(it.Name);
        if (on && !builtIn) Settings.SelfUpdatingExtra.Add(it.Id);
        if (!on && builtIn) Settings.SelfUpdatingRemoved.Add(it.Id);
        Settings.Save();
        if (it.State is UpdState.Available or UpdState.SelfUpdating or UpdState.Failed)
            it.State = on ? UpdState.SelfUpdating : UpdState.Available;
        Raise();
    }

    public bool IsAppIgnored(InstalledApp a) => Settings.IgnoredApps.Contains(a.Name, Cmp);

    /// <summary>Unrecognized programs that are not hidden.</summary>
    public IEnumerable<InstalledApp> Unknown => Apps.Where(a => !a.Recognized && !IsAppIgnored(a));

    public void SetAppIgnored(IEnumerable<InstalledApp> apps, bool on)
    {
        foreach (var a in apps)
        {
            Settings.IgnoredApps.RemoveAll(x => Cmp.Equals(x, a.Name));
            if (on) Settings.IgnoredApps.Add(a.Name);
        }
        Settings.Save();
        Raise();
    }

    /// <summary>"Пропустить эту версию": hide this one version; the next one shows again.</summary>
    public void SetSkipped(IEnumerable<ProgramRow> rows, bool on)
    {
        foreach (var row in rows)
        {
            if (row.SkipKey is not { } key || row.Available.Length == 0) continue;
            if (on && row.Status is (RowStatus.Update or RowStatus.WebUpdate or RowStatus.SelfUpdate))
                Settings.SkippedVersions[key] = row.Available;
            else if (!on && row.VersionSkipped)
                Settings.SkippedVersions.Remove(key);
            else continue;
            if (row.Item != null) row.Item.Skipped = on;
        }
        Settings.Save();
        Raise();
    }

    public void SetIgnored(UpdateItem it, bool on)
    {
        Settings.Ignored.RemoveAll(x => Cmp.Equals(x, it.Id));
        if (on) Settings.Ignored.Add(it.Id);
        Settings.Save();
        it.Ignored = on;
        Raise();
    }

    /// <summary>Asks the program's own source for the newest version (stored like Chocolatey answers).
    /// Returns the error text when the source didn't answer; the last known version stays then.</summary>
    async Task<string?> RefreshCustom(InstalledApp a, CancellationToken ct = default)
    {
        if (!Settings.CustomSources.TryGetValue(a.Name, out var src)) return null;
        try
        {
            var (ver, url, _) = await CustomSources.CheckAsync(src, a.Version, ct, a.Name);
            ct.ThrowIfCancellationRequested();
            Web[a.Name] = new WebInfo { Version = ver ?? "", Url = url, Title = src.Kind, Checked = DateTime.Now };
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (ct.CanBeCanceled) Report?.Set("scan_custom",ScanStatus.Error);
            return ex.Message;
        }
    }

    public async Task SetCustomSource(InstalledApp a, CustomSource? src)
    {
        Settings.CustomSources.Remove(a.Name);
        Web.Remove(a.Name);
        if (src != null) Settings.CustomSources[a.Name] = src;
        Settings.Save();
        if (src != null) await RefreshCustom(a);
        SaveCache();
        Raise();
    }

    /// <summary>Installs packages from a bundle, through the same queue as updates.</summary>
    public Task InstallFromBundleAsync(List<(string id, string source)> packages, Func<List<string>, bool?> askClose) =>
        StartUpdatesAsync(packages.Select(p => new UpdateItem
        {
            Name = p.id, Id = p.id, Source = p.source, Mapped = true, State = UpdState.Available,
        }).ToList(), askClose);

    /// <summary>Ids of installed packages winget knows (to skip what's already here when importing).</summary>
    public Task<List<string>> InstalledIdsAsync() => Winget.GetExportIdsAsync(CancellationToken.None);

    // ---- check one program (context menu) -----------------------------------------------------

    /// <summary>Checks a single program and returns a readable result; ok = false means "update found / problem".</summary>
    public async Task<(string text, bool updateFound)> CheckOneAsync(ProgramRow r, Action<string>? onError = null)
    {
        var name = r.Name;
        if (Checking || JobRunning) return ("", false);
        if (r.Item == null && r.App?.SupportEnded == true) return (Loc.T("store_retired"), false);
        if (r.App?.IsWingetSource == true) return (Loc.T("winget_component"), false);
        string? siteError = null;   // the publisher's site didn't answer
        bool answered = true;       // another source knows this program
        try
        {
            if (Settings.SourceVendors && r.App is { } target && !IsAppIgnored(target) &&
                !Settings.CustomSources.ContainsKey(target.Name) &&
                (target.Scope != InstallScope.Store || Settings.SourceMsStore))
            {
                var sites = new CheckReport(Settings);
                if (await VendorVersions.CheckAsync(new[] { target }, CancellationToken.None, Apps, sites, force: true) == ScanStatus.Error)
                    siteError = sites.VendorDetails is { } d && d.StartsWith(target.Name + " — ") ? d[(target.Name.Length + 3)..] : Loc.T("sb_failed");
                if (siteError == null && r.Item == null && !Settings.CustomSources.ContainsKey(target.Name) &&
                    !Settings.Mappings.ContainsKey(target.Name) && VendorVersions.Offer(target) is { } offer &&
                    (target.CatalogVersion == null || Classifier.CompareVersions(offer.Available, target.CatalogVersion) > 0))
                {
                    SaveCache();
                    Raise();
                    return (Loc.F("one_update", name, offer.Available), offer.Status == RowStatus.WebUpdate);
                }
            }
            if (r.SourceText == NvidiaSource)
            {
                await RefreshNvidiaAsync(force: true);
            }
            else if (r.Item?.Source == Choco.Src ||
                     (r.Item == null && r.App?.ChocoId != null && Settings.SourceChoco && Choco.FindExe() != null))
            {
                var cid = r.Item?.Id ?? r.App!.ChocoId!;
                var o = await Choco.CheckOneAsync(cid);
                Items.RemoveAll(i => i.Source == Choco.Src && Cmp.Equals(i.Id, cid));
                if (o != null && !(r.App != null && Classifier.CompareVersions(r.App.Version, o.Available) >= 0))
                    Items.Add(new UpdateItem
                    {
                        Name = r.App?.Name ?? r.Name, Id = cid, Current = o.Current, Available = o.Available, Source = Choco.Src,
                        IconKey = r.App?.Key ?? r.Item?.IconKey,
                        State = IsSelfUpdating(cid, r.Name) ? UpdState.SelfUpdating : UpdState.Available,
                        Ignored = Settings.Ignored.Contains(cid, Cmp),
                        Skipped = Settings.SkippedVersions.TryGetValue(cid, out var csv) && csv == o.Available,
                    });
            }
            else if (r.App != null && Settings.CustomSources.ContainsKey(r.App.Name))
            {
                if (await RefreshCustom(r.App) is { } failed) throw new InvalidOperationException(failed);
            }
            else if (r.App != null && Settings.Mappings.TryGetValue(r.App.Name, out var mid))
            {
                var latest = await Winget.LatestVersionAsync(mid);
                Items.RemoveAll(i => Cmp.Equals(i.Id, mid));
                if (latest != null && Classifier.CompareVersions(latest, r.App.Version) > 0)
                    Items.Add(new UpdateItem
                    {
                        Name = r.App.Name, Id = mid, Current = r.App.Version, Available = latest, Source = "winget",
                        Mapped = true, IconKey = r.App.Key,
                        State = IsSelfUpdating(mid) ? UpdState.SelfUpdating : UpdState.Available,
                        Ignored = Settings.Ignored.Contains(mid, Cmp),
                        Skipped = Settings.SkippedVersions.TryGetValue(mid, out var mappedSkip) && mappedSkip == latest,
                    });
            }
            else if (r.SourceText == Chocolatey.WebSource || (r.App != null && (IsPlainUnknown(r.App) || IsUncheckedSelf(r.App))))
            {
                Web[name] = await Chocolatey.LookupAsync(name);
                answered = Web[name].Version.Length > 0;
                if (r.App != null && Settings.SourceWinget && NewerOnWeb(r.App) &&
                    await WingetByNameAsync(r.App, null, CancellationToken.None) is { } bi)
                {
                    Items.RemoveAll(i => Cmp.Equals(i.Id, bi.Id));
                    Items.Add(bi);
                }
            }
            else
            {
                bool store = r.Item?.Source == Winget.Store || r.App?.Scope == InstallScope.Store;
                if (store && !Settings.SourceMsStore) return (Loc.T("store_disabled"), false);
                if (r.Item == null && r.App is { Scope: InstallScope.Store } package)
                {
                    var found = await StoreCatalog.CheckAsync(package);
                    if (found != null || !StoreCatalog.NoAnswer(package.CatalogDiagnostic)) package.CatalogVersion = found;
                    if (found is { } version)
                    {
                        SaveCache();
                        Raise();
                        var comparison = Classifier.CompareVersions(version, package.BundleVersion ?? package.Version);
                        if (comparison < 0) return (Loc.T("store_older"), false);
                        if (comparison == 0) return (Loc.T("store_none"), false);
                        if (StoreCatalog.IsRealtek(package.PackageFamilyName))
                            return (Loc.F("store_driver_note", version), false);
                        return (Loc.F("one_update", name, version), true);
                    }
                }
                List<WingetEntry> list;
                if (store)
                {
                    var result = await Winget.StoreUpgradesAsync(CancellationToken.None);
                    if (!result.Success)
                    {
                        if (r.App != null) r.App.StoreResult = StoreCheck.Failed;
                        Raise();
                        onError?.Invoke(Loc.T("sb_failed"));
                        return (Loc.T("sb_failed"), false);
                    }
                    list = result.Rows;
                }
                else list = await Winget.ListOneAsync(r.Item?.Id, Classifier.SearchName(name));
                var e = r.Item != null
                    ? list.FirstOrDefault(x => Cmp.Equals(x.Id, r.Item.Id))
                    : list.FirstOrDefault(x => Scanner.SameApp(x.Name, name));
                if (store && e == null)
                {
                    var matches = (await Winget.ListOneAsync(r.Item?.Id, name))
                        .Where(x => Cmp.Equals(x.Source, Winget.Store) && Cmp.Equals(x.Name, name) &&
                            (r.Item == null || Cmp.Equals(r.Item.Id, x.Id))).ToList();
                    if (matches.Count == 1 && r.App is { Version.Length: > 0 } app &&
                        matches[0].Version == app.Version && matches[0].Available.Length == 0)
                    {
                        app.StoreResult = StoreCheck.NoUpdate;
                        Items.RemoveAll(i => i.Source == Winget.Store && Cmp.Equals(i.Id, matches[0].Id));
                        SaveCache();
                        Raise();
                        return (Loc.T("store_none"), false);
                    }
                    if (r.App != null) r.App.StoreResult = StoreCheck.Manual;
                    Raise();
                    return (Loc.T("store_manual"), false);
                }
                answered = e != null;
                if (e != null && (e.Source != Winget.Store || Settings.SourceMsStore))
                {
                    Items.RemoveAll(i => Cmp.Equals(i.Id, e.Id));
                    if (e.Available.Length > 0)
                        Items.Add(new UpdateItem
                        {
                            Name = e.Name.TrimEnd('…'), Id = e.Id, Current = e.Version, Available = e.Available,
                            Source = e.Source.Length > 0 ? e.Source : "winget",
                            IconKey = r.App?.Key ?? r.Item?.IconKey,
                            State = e.Source != Winget.Store && IsSelfUpdating(e.Id, e.Name) ? UpdState.SelfUpdating : UpdState.Available,
                            Ignored = Settings.Ignored.Contains(e.Id, Cmp),
                            Skipped = Settings.SkippedVersions.TryGetValue(e.Id, out var sv) && sv == e.Available,
                        });
                    if (r.App != null && e.Source.Length > 0) r.App.Recognized = true;
                }
            }
            SaveCache();
            Raise();
            // Nobody else knows the program: "latest version" would be a guess.
            if (siteError != null && r.Item == null && !answered) throw new InvalidOperationException(siteError);
            var now = BuildRows().FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return now?.Status switch
            {
                RowStatus.SelfUpdate => ($"{name} — {Loc.T("rs_self_new")} ({now.Available})", false),
                RowStatus.Update or RowStatus.WebUpdate => (Loc.F("one_update", name, now.Available), true),
                RowStatus.Latest => (Loc.F("one_latest", name), false),
                RowStatus.Unknown => (Loc.F("one_unknown", name), false),
                _ => (Loc.F("one_other", name), false),
            };
        }
        catch (Exception ex)
        {
            var error = Loc.F("one_fail", name, ex.Message);
            onError?.Invoke(error);
            return (error, false);
        }
    }

    // ---- the "Программы" list -------------------------------------------------------------

    /// <summary>Every installed program with its status; updates are joined to their program.</summary>
    public List<ProgramRow> BuildRows()
    {
        var rows = new List<ProgramRow>();
        var used = new HashSet<string>();
        var byKey = Apps.GroupBy(a => a.Key).ToDictionary(g => g.Key, g => g.First());
        bool nvShown = false;
        foreach (var it in Items)
        {
            InstalledApp? app = it.IconKey != null && byKey.TryGetValue(it.IconKey, out var a0) ? a0 : null;
            if (app != null) used.Add(app.Key);
            var st = it.Ignored || it.Skipped ? RowStatus.Ignored
                : it.State == UpdState.SelfUpdating ? RowStatus.SelfUpdate
                : RowStatus.Update;
            rows.Add(new ProgramRow { Name = app?.Name ?? it.Name, App = app, Item = it, Status = st });
        }
        foreach (var a in Apps)
        {
            if (!used.Add(a.Key)) continue;
            // A stale catalog entry is not an offer. Direct package updates were handled above.
            if (a.SupportEnded)
            {
                rows.Add(new ProgramRow
                {
                    Name = a.Name, App = a, SourceText = a.RetiredStoreApp ? "Microsoft Store" : null,
                    Status = IsAppIgnored(a) ? RowStatus.Ignored : RowStatus.Retired,
                    Note = Loc.T("store_retired_note")
                });
                continue;
            }
            if (a.IsWingetSource)
            {
                rows.Add(new ProgramRow
                {
                    Name = a.Name, App = a, SourceText = "winget",
                    Status = IsAppIgnored(a) ? RowStatus.Ignored : RowStatus.Component,
                    Note = Loc.T("winget_component")
                });
                continue;
            }
            if (!nvShown && Nvidia.IsDriverApp(a) && NvidiaRow(a) is { } nr)
            {
                rows.Add(nr);
                nvShown = true;
                continue;
            }
            if (!IsAppIgnored(a) && Settings.CustomSources.TryGetValue(a.Name, out var cs))
            {
                var csName = cs.Kind == "github" ? "GitHub" : Loc.T("src_site");
                if (Web.TryGetValue(a.Name, out var cw) && cw.Version.Length > 0)
                {
                    bool newer = Classifier.CompareVersions(cw.Version, a.Version) > 0;
                    rows.Add(new ProgramRow
                    {
                        Name = a.Name, App = a,
                        Status = newer ? RowStatus.WebUpdate : RowStatus.Latest,
                        WebVersion = newer ? cw.Version : null, WebUrl = cw.Url, SourceText = csName,
                    });
                }
                else
                    rows.Add(new ProgramRow { Name = a.Name, App = a, Status = RowStatus.Unknown, WebUrl = cs.Url, SourceText = csName });
                continue;
            }
            if (Settings.SourceVendors && !IsAppIgnored(a) &&
                (a.Scope != InstallScope.Store || Settings.SourceMsStore) &&
                VendorVersions.Offer(a) is { } offer &&
                (a.CatalogVersion == null || Classifier.CompareVersions(offer.Available, a.CatalogVersion) > 0))
            {
                rows.Add(offer);
                continue;
            }
            if (Settings.SourceVendors && !IsAppIgnored(a) && a.VendorVersion != null &&
                a.VendorKey is { } repo && SourceCatalog.Match(a) == repo)
            {
                rows.Add(new ProgramRow { App = a, Name = a.Name, Status = RowStatus.Latest,
                    SourceText = SourceCatalog.Label(repo), WebUrl = SourceCatalog.ReleasePage(repo) });
                continue;
            }
            if (!IsAppIgnored(a) && IsPlainUnknown(a) && Settings.SourceWeb &&
                Web.TryGetValue(a.Name, out var w) && w.Version.Length > 0)
            {
                bool newer = Classifier.CompareVersions(w.Version, a.Version) > 0;
                rows.Add(new ProgramRow
                {
                    Name = a.Name, App = a,
                    Status = newer ? RowStatus.WebUpdate : RowStatus.Latest,
                    WebVersion = newer ? w.Version : null,
                    WebUrl = w.Url,
                    SourceText = Chocolatey.WebSource,
                });
                continue;
            }
            if (IsUncheckedSelf(a) && Settings.SourceWeb && Web.TryGetValue(a.Name, out var sw) && sw.Version.Length > 0)
            {
                bool newer = Classifier.CompareVersions(sw.Version, a.Version) > 0;
                rows.Add(new ProgramRow
                {
                    Name = a.Name, App = a,
                    Status = newer ? RowStatus.SelfUpdate : RowStatus.Latest,
                    WebVersion = newer ? sw.Version : null,
                    WebUrl = sw.Url,
                    SourceText = Chocolatey.WebSource,
                });
                continue;
            }
            if (a.Scope == InstallScope.Store && !IsAppIgnored(a))
            {
                var available = Settings.SourceMsStore ? a.CatalogVersion : null;
                var comparison = available == null ? 0 : Classifier.CompareVersions(available, a.BundleVersion ?? a.Version);
                // Realtek publishes parallel hardware-specific releases. Only a direct offer can confirm eligibility.
                bool manual = comparison > 0 && StoreCatalog.IsRealtek(a.PackageFamilyName);
                var status = manual ? RowStatus.Component : available == null ? RowStatus.Store :
                    comparison <= 0 ? RowStatus.Latest : RowStatus.WebUpdate;
                var note = manual ? Loc.F("store_driver_note", available!) :
                    comparison < 0 ? Loc.F("store_older_note", available!) : null;
                if (available != null && a.BundleVersion != null)
                    note = (note == null ? "" : note + " ") + Loc.F("store_bundle", a.Version);
                rows.Add(new ProgramRow
                {
                    Name = a.Name, App = a, Status = status, SourceText = "Microsoft Store",
                    WebVersion = manual ? null : comparison < 0 ? (a.BundleVersion ?? a.Version) : available,
                    Note = note
                });
                continue;
            }
            RowStatus st =
                IsAppIgnored(a) ? RowStatus.Ignored
                : Classifier.IsAbandoned(a) ? RowStatus.Abandoned
                : a.Recognized || Settings.Mappings.ContainsKey(a.Name) ? RowStatus.Latest
                : Classifier.IsSelfUpdatingName(a.Name) || Classifier.IsWebApp(a) ? RowStatus.SelfUpdating
                : Classifier.IsComponent(a) ? RowStatus.Component
                : Classifier.IsGame(a) ? RowStatus.Game
                : RowStatus.Unknown;
            rows.Add(new ProgramRow
            {
                Name = a.Name, App = a, Status = st,
                SourceText = st == RowStatus.Latest && a.ChocoId != null ? Choco.Display : null,
            });
        }
        // Driver installed through Windows Update or by the PC maker has no "NVIDIA Graphics Driver" entry.
        if (!nvShown && Gpu != null && Settings.SourceNvidia && NvidiaRow(new InstalledApp
            {
                Name = "NVIDIA Graphics Driver (" + Gpu.Name.Replace("NVIDIA ", "", StringComparison.OrdinalIgnoreCase) + ")",
                Version = Gpu.Driver, Publisher = "NVIDIA Corporation", Scope = InstallScope.Machine, Recognized = true,
            }) is { } synthetic)
            rows.Add(synthetic);
        foreach (var row in rows) row.ApplyCatalogSkip(Settings.SkippedVersions);
        return rows;
    }

    /// <summary>
    /// Versions found on publisher sites and in the Store by the last check: shown until the new answers come
    /// and kept when a site doesn't answer.
    /// </summary>
    internal static void CarrySites(List<InstalledApp> oldApps, List<InstalledApp> apps)
    {
        foreach (var a in apps)
        {
            var o = oldApps.FirstOrDefault(x => x.Scope == a.Scope && Cmp.Equals(x.Name, a.Name) &&
                Cmp.Equals(x.Publisher, a.Publisher) && x.PackageFamilyName == a.PackageFamilyName &&
                x.PackageArchitecture == a.PackageArchitecture);
            if (o == null) continue;
            a.VendorVersion = o.VendorVersion;
            a.VendorKey = o.VendorKey;
            a.VendorCheckedUtc = o.VendorCheckedUtc;
            // Only a known update: "latest version" needs a fresh answer.
            if (o.CatalogVersion is { } store && (o.BundleVersion == null) == (a.BundleVersion == null) &&
                Classifier.CompareVersions(store, a.BundleVersion ?? a.Version) > 0) a.CatalogVersion = store;
        }
    }

    /// <summary>
    /// Updates of the last good check for a source that didn't answer now. Programs removed or updated
    /// in the meantime are left out.
    /// </summary>
    internal static List<UpdateItem> CarryOver(IEnumerable<UpdateItem> old, List<InstalledApp> oldApps, List<InstalledApp> apps)
    {
        var res = new List<UpdateItem>();
        foreach (var i in old)
        {
            if (i.State is not (UpdState.Available or UpdState.Failed or UpdState.SelfUpdating)) continue;
            var key = i.IconKey;
            var current = i.Current;
            if (key != null && !apps.Any(a => a.Key == key))
            {
                var name = oldApps.FirstOrDefault(a => a.Key == key)?.Name;
                var app = apps.FirstOrDefault(a => Cmp.Equals(a.Name, name));
                if (app == null || Classifier.CompareVersions(app.Version, i.Available) >= 0) continue;
                key = app.Key;
                current = app.Version;
            }
            res.Add(new UpdateItem
            {
                Name = i.Name, Id = i.Id, Current = current, Available = i.Available, Source = i.Source,
                State = i.State, Note = i.Note, Ignored = i.Ignored, Skipped = i.Skipped, IconKey = key, Mapped = i.Mapped,
                AltSource = i.AltSource, AltId = i.AltId, AltName = i.AltName,
                AltAvailable = i.AltAvailable, AltCurrent = i.AltCurrent,
            });
        }
        return res;
    }

    // ---- Chocolatey ------------------------------------------------------------------------------

    /// <summary>
    /// Links installed programs to the Chocolatey packages they came from and turns "choco outdated" into
    /// update lines. A package whose program is already newer (updated another way) is left out.
    /// </summary>
    async Task<List<UpdateItem>> ChocoItemsAsync(List<InstalledApp> apps, Dictionary<string, UpdateItem> prev, CancellationToken ct)
    {
        var res = new List<UpdateItem>();
        foreach (var a in apps) a.ChocoId = null;
        Report?.Set("s_choco",ScanStatus.Running);
        Stage("chk_choco");
        var pkgs = (await Task.Run(() => Choco.Installed(), ct)).Where(p => !Choco.IsHelper(p.Id)).ToList();
        var ids = pkgs.Select(p => p.Id).ToHashSet(Cmp);
        // "7zip" + "7zip.install": the program belongs to "7zip", which is the one to update
        foreach (var pk in pkgs.OrderBy(p => Choco.BaseId(p.Id) == p.Id ? 0 : 1))
        {
            var id = ids.Contains(Choco.BaseId(pk.Id)) ? Choco.BaseId(pk.Id) : pk.Id;
            foreach (var a in apps.Where(a => a.ChocoId == null && a.Scope is InstallScope.Machine or InstallScope.User &&
                                              (Like(a.Name, pk.Title) || Like(a.Name, Choco.BaseId(pk.Id)))))
            {
                a.ChocoId = id;
                a.Recognized = true;
            }
        }

        List<ChocoOutdated> outdated;
        try { outdated = await Choco.GetOutdatedAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            Report?.Set("s_choco",ScanStatus.Error);
            return CarryOver(Items.Where(i => i.Source == Choco.Src && pkgs.Any(p => Cmp.Equals(p.Id, i.Id) &&
                Classifier.CompareVersions(p.Version, i.Available) < 0)), Apps, apps);
        }
        ct.ThrowIfCancellationRequested();
        Report?.Set("s_choco",ScanStatus.Finished);
        var titles = pkgs.GroupBy(p => p.Id, Cmp).ToDictionary(g => g.Key, g => g.First().Title, Cmp);
        foreach (var o in outdated)
        {
            var app = apps.FirstOrDefault(a => Cmp.Equals(a.ChocoId, o.Id));
            if (app != null && Classifier.CompareVersions(app.Version, o.Available) >= 0) continue;
            var title = titles.TryGetValue(o.Id, out var t) ? t : o.Id;
            var it = new UpdateItem
            {
                Name = app?.Name ?? title, Id = o.Id, Current = o.Current, Available = o.Available, Source = Choco.Src,
                IconKey = app?.Key,
                State = IsSelfUpdating(o.Id, title) ? UpdState.SelfUpdating : UpdState.Available,
                Ignored = Settings.Ignored.Contains(o.Id, Cmp),
                Skipped = Settings.SkippedVersions.TryGetValue(o.Id, out var sv) && sv == o.Available,
            };
            if (it.State == UpdState.Available && prev.TryGetValue(Choco.Src + "|" + o.Id, out var p) &&
                p.State == UpdState.Failed && p.Available == o.Available)
            { it.State = UpdState.Failed; it.Note = p.Note; }
            res.Add(it);
        }
        return res;
    }

    /// <summary>
    /// One line per program: when winget and Chocolatey both offer an update for it, Chocolatey's is kept
    /// (the program was installed through it, so choco's records stay right) unless the user chose winget;
    /// the other one is remembered so the menu can switch.
    /// </summary>
    void MergeChoco(List<UpdateItem> items, List<UpdateItem> choco, List<InstalledApp> apps)
    {
        foreach (var c in choco)
        {
            var w = items.FirstOrDefault(i => i.Source != Choco.Src && i.Source != Winget.Store &&
                ((c.IconKey != null && i.IconKey == c.IconKey) || Like(i.Name, c.Name)));
            if (w == null) { items.Add(c); continue; }
            bool useWinget = Settings.SourceChoice.TryGetValue(ChoiceKey(c, apps), out var ch) && ch == "winget";
            var (keep, other) = useWinget ? (w, c) : (c, w);
            keep.AltSource = other.Source; keep.AltId = other.Id; keep.AltName = other.Name;
            keep.AltAvailable = other.Available; keep.AltCurrent = other.Current;
            keep.IconKey ??= other.IconKey;
            if (!useWinget) { items.Remove(w); items.Add(c); }
        }
    }

    /// <summary>Same program, also when one name carries a version: "sbt 1.12.12" = "sbt".</summary>
    static bool Like(string a, string b) =>
        Scanner.SameApp(a, b) || Scanner.SameApp(Classifier.SearchName(a), Classifier.SearchName(b));

    static string ChoiceKey(UpdateItem it, List<InstalledApp> apps) =>
        apps.FirstOrDefault(a => a.Key == it.IconKey)?.Name ?? it.Name;

    /// <summary>"Обновлять через winget / Chocolatey" for a program both sources know.</summary>
    public void SwitchSource(UpdateItem it)
    {
        if (it.AltSource == null || it.AltId == null || JobRunning) return;
        var other = new UpdateItem
        {
            Name = it.AltName ?? it.Name, Id = it.AltId, Current = it.AltCurrent ?? it.Current,
            Available = it.AltAvailable ?? it.Available, Source = it.AltSource, IconKey = it.IconKey,
            AltSource = it.Source, AltId = it.Id, AltName = it.Name, AltAvailable = it.Available, AltCurrent = it.Current,
            State = IsSelfUpdating(it.AltId, it.Name) ? UpdState.SelfUpdating : UpdState.Available,
            Ignored = Settings.Ignored.Contains(it.AltId, Cmp),
            Skipped = Settings.SkippedVersions.TryGetValue(it.AltId, out var sv) && sv == it.AltAvailable,
        };
        Settings.SourceChoice[ChoiceKey(it, Apps)] = other.Source == Choco.Src ? Choco.Src : "winget";
        Settings.Save();
        var i = Items.IndexOf(it);
        if (i >= 0) Items[i] = other; else Items.Add(other);
        SaveCache();
        Raise();
    }

    /// <summary>Chocolatey package that can replace a program found only in the web catalog (null = none / not here).</summary>
    public string? ChocoInstallId(ProgramRow r)
    {
        if (r.Status != RowStatus.WebUpdate || r.SourceText != Chocolatey.WebSource || r.App?.Scope is not (InstallScope.User or InstallScope.Machine)) return null;
        if (!Settings.SourceChoco || Choco.FindExe() == null) return null;
        if (!Web.TryGetValue(r.App.Name, out var w) || w.Id.Length == 0) return null;
        // a portable / command-line package would only unpack a second copy, not update this program
        return w.Id.EndsWith(".portable", StringComparison.OrdinalIgnoreCase) ||
               w.Id.EndsWith(".commandline", StringComparison.OrdinalIgnoreCase) ? null : w.Id;
    }

    /// <summary>"choco install" over the program installed by hand; from then on Chocolatey updates it.</summary>
    public Task InstallViaChocoAsync(ProgramRow r, string id, Func<List<string>, bool?> askClose) =>
        !Cmp.Equals(id, ChocoInstallId(r)) ? Task.CompletedTask : StartUpdatesAsync(new List<UpdateItem>
        {
            new()
            {
                Name = r.App!.Name, Id = id, Current = r.App.Version, Available = r.Available, Source = Choco.Src,
                Mapped = true, IconKey = r.App.Key, State = UpdState.Available,
            },
        }, askClose);

    /// <summary>
    /// A program winget's full list doesn't tie to a package (WinSCP installed for all users, 32-bit: "ARP\Machine\X86\…"),
    /// though "winget list --name" does. Asked only when the catalog already shows a newer version, so it costs one
    /// winget call per such program. Returns the update, or null (then the catalog row stays as it was).
    /// </summary>
    async Task<UpdateItem?> WingetByNameAsync(InstalledApp a, Dictionary<string, UpdateItem>? prev, CancellationToken ct)
    {
        List<WingetEntry> list;
        try { list = await Winget.ListOneAsync(null, Classifier.SearchName(a.Name), ct); }
        catch { return null; }
        var e = list.FirstOrDefault(x => x.Source.Length > 0 && x.Id.Contains('.') && !x.Id.Contains('\\') && !x.Id.EndsWith('…') &&
                                         Scanner.SameApp(x.Name, a.Name) &&
                                         Classifier.CompareVersions(x.Version, a.Version) == 0);
        if (e == null || e.Available.Length == 0 || Classifier.CompareVersions(e.Available, a.Version) <= 0) return null;
        a.Recognized = true;
        var it = new UpdateItem
        {
            Name = a.Name, Id = e.Id, Current = a.Version, Available = e.Available, Source = e.Source, IconKey = a.Key,
            State = IsSelfUpdating(e.Id, a.Name) ? UpdState.SelfUpdating : UpdState.Available,
            Ignored = Settings.Ignored.Contains(e.Id, Cmp),
            Skipped = Settings.SkippedVersions.TryGetValue(e.Id, out var sv) && sv == e.Available,
        };
        if (prev != null && prev.TryGetValue(it.Source + "|" + it.Id, out var p) && p.State == UpdState.Failed && p.Available == it.Available)
        { it.State = UpdState.Failed; it.Note = p.Note; }
        return it;
    }

    /// <summary>Catalog says "newer version" for a program winget didn't recognize: does winget know it by name?</summary>
    bool NewerOnWeb(InstalledApp a) =>
        a.Scope != InstallScope.Portable && (IsPlainUnknown(a) || IsUncheckedSelf(a)) && Web.TryGetValue(a.Name, out var w) && w.Version.Length > 0 &&
        Classifier.CompareVersions(w.Version, a.Version) > 0;

    // ---- NVIDIA driver --------------------------------------------------------------------------

    public const string NvidiaSource = "NVIDIA";

    /// <summary>Row of the NVIDIA driver; null when there is no card or the check is off (shown as a component then).</summary>
    ProgramRow? NvidiaRow(InstalledApp a)
    {
        if (Gpu == null || !Settings.SourceNvidia) return null;
        if (IsAppIgnored(a)) return new ProgramRow { Name = a.Name, App = a, Status = RowStatus.Ignored, SourceText = NvidiaSource };
        var nv = NvidiaLatest;
        if (nv == null || nv.Gpu != Gpu.Name || nv.Latest.Length == 0)
            return new ProgramRow { Name = a.Name, App = a, Status = RowStatus.Component, SourceText = NvidiaSource };
        bool newer = Classifier.CompareVersions(nv.Latest, a.Version) > 0;
        return new ProgramRow
        {
            Name = a.Name, App = a,
            Status = newer ? RowStatus.WebUpdate : RowStatus.Latest,
            WebVersion = newer ? nv.Latest : null,
            WebUrl = nv.DetailsUrl.Length > 0 ? nv.DetailsUrl : null,
            DownloadUrl = newer && nv.DownloadUrl.Length > 0 ? nv.DownloadUrl : null,
            SourceText = NvidiaSource,
            Note = Loc.F(nv.Studio ? "nv_note_studio" : "nv_note_gr", Gpu.Name, nv.Released),
        };
    }

    /// <summary>Reads the card from the registry and, at most every 12 hours (or when forced), asks NVIDIA for the newest driver.</summary>
    async Task RefreshNvidiaAsync(bool force, CancellationToken ct = default)
    {
        if (!Settings.SourceNvidia) { Gpu = null; return; }
        Gpu = await Task.Run(() => Nvidia.Detect(), ct);
        if (Gpu == null) return;
        var prev = NvidiaLatest;
        bool recent = prev != null && prev.Gpu == Gpu.Name && prev.Studio == Settings.NvidiaStudio &&
                      DateTime.Now - prev.Checked < TimeSpan.FromHours(12);
        if (recent && !force) return;
        try
        {
            NvidiaLatest = await Nvidia.CheckAsync(Gpu, Settings.NvidiaStudio, prev, ct)
                           ?? new NvidiaInfo { Gpu = Gpu.Name, Studio = Settings.NvidiaStudio, Checked = DateTime.Now }; // card not in NVIDIA's list
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { if (ct.CanBeCanceled) Report?.Set("s_nv",ScanStatus.Error); } // keep last answer
    }

    /// <summary>A newer NVIDIA driver not announced yet, as a notification line.</summary>
    UpdateItem? NewNvidiaDriver()
    {
        var nv = NvidiaLatest;
        if (Gpu == null || nv == null || nv.Gpu != Gpu.Name || nv.Latest.Length == 0) return null;
        if (Classifier.CompareVersions(nv.Latest, Gpu.Driver) <= 0) return null;
        var row = BuildRows().FirstOrDefault(r => r.SourceText == NvidiaSource);
        if (row == null || row.Status != RowStatus.WebUpdate) return null; // hidden by the user
        if (!_notified.Add("nvidia|" + nv.Latest)) return null;
        return new UpdateItem { Name = Loc.F("nv_notify", nv.Latest), Id = "nvidia", Available = nv.Latest, Source = NvidiaSource };
    }

    public void SetMapping(InstalledApp a, string? id)
    {
        Settings.Mappings.Remove(a.Name);
        if (id != null) Settings.Mappings[a.Name] = id;
        Settings.Save();
        Raise();
    }

    // ---- cache ----------------------------------------------------------------------------

    sealed class Cache
    {
        public List<InstalledApp> Apps { get; set; } = new();
        public List<UpdateItem> Items { get; set; } = new();
        public Dictionary<string, WebInfo> Web { get; set; } = new();
        public NvidiaInfo? Nvidia { get; set; }
        public List<WinUpdate.Driver>? Drivers { get; set; }
        public DateTime DriversUtc { get; set; }
        public string? DriverMachine { get; set; }
    }

    /// <summary>Chocolatey answers by program name (kept for a day between checks).</summary>
    public Dictionary<string, WebInfo> Web { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Would the program be shown as "Не опознана" (before the catalog lookup)?</summary>
    bool IsPlainUnknown(InstalledApp a) =>
        !a.Recognized && a.ChocoId == null && a.Scope != InstallScope.Store && !a.SupportEnded && a.Version.Length > 0 &&
        !IsAppIgnored(a) && !Settings.Mappings.ContainsKey(a.Name) && !Settings.CustomSources.ContainsKey(a.Name) &&
        !Classifier.IsAbandoned(a) && !Classifier.IsComponent(a) && !Classifier.IsGame(a) &&
        !Classifier.IsSelfUpdatingName(a.Name) && !Classifier.IsWebApp(a) && !Nvidia.IsDriverApp(a);

    /// <summary>A program that updates itself and that winget didn't recognize: its version is looked up in the catalog too.</summary>
    bool IsUncheckedSelf(InstalledApp a) =>
        !a.Recognized && a.ChocoId == null && a.Scope != InstallScope.Store && !a.SupportEnded && a.Version.Length > 0 &&
        !IsAppIgnored(a) && !Settings.Mappings.ContainsKey(a.Name) && !Settings.CustomSources.ContainsKey(a.Name) &&
        Classifier.IsSelfUpdatingName(a.Name) && !Classifier.IsWebApp(a) && !Nvidia.IsDriverApp(a);

    static string CachePath => Path.Combine(Settings.DataDir, "cache.json");

    /// <summary>Results of the last check, so the list is there immediately after start.</summary>
    public void LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return;
            var c = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CachePath));
            if (c == null) return;
            Apps = c.Apps;
            foreach (var app in Apps) app.RestoreCatalogVersion();
            foreach (var i in c.Items)
            {
                if (i.State is not (UpdState.SelfUpdating or UpdState.Failed)) i.State = UpdState.Available;
                if (IsSelfUpdating(i.Id, i.Name)) i.State = UpdState.SelfUpdating;
                else if (i.State == UpdState.SelfUpdating) i.State = UpdState.Available;
                i.Ignored = Settings.Ignored.Contains(i.Id, Cmp);
                i.Skipped = Settings.SkippedVersions.TryGetValue(i.Id, out var sv) && sv == i.Available;
            }
            Items = c.Items;
            if (c.DriverMachine == Environment.MachineName)
            {
                _wuDrivers = c.Drivers;
                _wuCheckedUtc = c.DriversUtc;
            }
            if (!Settings.SourceWinUpdate || !DriverCacheValid)
                Items.RemoveAll(i => i.Source == WinUpdate.Src);
            Web = new Dictionary<string, WebInfo>(c.Web ?? new(), StringComparer.OrdinalIgnoreCase);
            NvidiaLatest = c.Nvidia;
            if (Settings.SourceNvidia) Gpu = Nvidia.Detect(); // a few registry reads
            if (NvidiaLatest is { Latest.Length: > 0 } nv) _notified.Add("nvidia|" + nv.Latest);
            foreach (var i in Items.Where(i => i.State == UpdState.Available && !i.Ignored))
                _notified.Add(i.Id + "|" + i.Available); // already announced before
            Raise();

            // icons in the background
            var apps = Apps;
            _ = Task.Run(() => apps.Select(a => (a.Key, bmp: Icons.Load(a))).Where(x => x.bmp != null)
                    .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First().bmp!))
                .ContinueWith(t =>
                {
                    if (t.Status != TaskStatus.RanToCompletion || !ReferenceEquals(apps, Apps)) return;
                    IconsByKey = t.Result;
                    IconsVersion++;
                    Raise();
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        catch { }
    }

    void SaveCache()
    {
        try { File.WriteAllText(CachePath, JsonSerializer.Serialize(new Cache { Apps = Apps, Items = Items, Web = Web, Nvidia = NvidiaLatest,
            Drivers = _wuDrivers, DriversUtc = _wuCheckedUtc, DriverMachine = Environment.MachineName })); }
        catch { }
    }

    // ---- quick rescan when the window opens -------------------------------------------------

    int _folderRevision;
    bool _portablePending;

    public async Task RefreshPortableAsync()
    {
        int revision = ++_folderRevision;
        _portablePending = Checking || JobRunning;
        if (_portablePending) return;
        var folders = Settings.PortableFolders.ToArray();
        var portable = await Task.Run(() => Scanner.ScanPortable(folders));
        if (revision != _folderRevision) return;
        if (Checking || JobRunning) { _portablePending = true; return; }

        var keys = portable.Select(a => a.Key).ToHashSet();
        var removed = Apps.Where(a => a.Scope == InstallScope.Portable && !keys.Contains(a.Key))
            .Select(a => a.Key).ToHashSet();
        var icons = new Dictionary<string, Bitmap>(IconsByKey);
        foreach (var key in removed) icons.Remove(key);
        await Task.Run(() =>
        {
            foreach (var app in portable)
                if (!icons.ContainsKey(app.Key) && Icons.Load(app) is { } icon) icons[app.Key] = icon;
        });
        if (revision != _folderRevision) return;
        if (Checking || JobRunning) { _portablePending = true; return; }
        Items.RemoveAll(i => i.Mapped && i.IconKey != null && removed.Contains(i.IconKey));
        Apps = Apps.Where(a => a.Scope != InstallScope.Portable).Concat(portable)
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        IconsByKey = icons;
        IconsVersion++;
        SaveCache();
        Raise();
    }

    DateTime _lastQuick = DateTime.MinValue;

    /// <summary>
    /// Re-reads the installed programs only (registry, Store, portable folders — no winget).
    /// Returns true when new programs appeared, so a full check is worth running.
    /// </summary>
    public async Task<bool> QuickRescanAsync(bool force = false)
    {
        if (Checking || JobRunning || (!force && DateTime.Now - _lastQuick < TimeSpan.FromMinutes(1))) return false;
        var revision = _folderRevision;
        _lastQuick = DateTime.Now;
        var folders = Settings.PortableFolders.ToList();
        var fresh = await Task.Run(() => Scanner.Scan(folders));
        if (revision != _folderRevision || Checking || JobRunning) return false;
        if (Settings.SourceNvidia) Gpu = Nvidia.Detect();

        var oldByKey = Apps.GroupBy(a => a.Key).ToDictionary(g => g.Key, g => g.First());
        var added = fresh.Where(a => !oldByKey.ContainsKey(a.Key)).ToList();
        bool removed = fresh.Count - added.Count != oldByKey.Count;
        if (added.Count == 0 && !removed) return false;

        foreach (var a in fresh)
        {
            a.Recognized = oldByKey.TryGetValue(a.Key, out var o) ? o.Recognized : a.Scope == InstallScope.Store;
            a.ChocoId = o?.ChocoId;
            a.VendorVersion = o?.VendorVersion;
            a.WingetId = o?.WingetId;
            a.VendorKey = o?.VendorKey;
            a.VendorCheckedUtc = o?.VendorCheckedUtc ?? default;
            if (a.PackageFamilyName == o?.PackageFamilyName && a.BundleVersion == o?.BundleVersion)
            {
                a.CatalogVersion = o?.CatalogVersion;
                a.CatalogDiagnostic = o?.CatalogDiagnostic;
            }
            a.StoreResult = o?.StoreResult ?? StoreCheck.Pending;
        }

        var icons = new Dictionary<string, Bitmap>(IconsByKey);
        await Task.Run(() =>
        {
            foreach (var a in added)
                if (!icons.ContainsKey(a.Key) && Icons.Load(a) is { } b) icons[a.Key] = b;
        });
        if (revision != _folderRevision || Checking || JobRunning) return false;
        IconsByKey = icons;
        IconsVersion++;
        // an uninstalled program takes its update with it
        Items.RemoveAll(i => i.IconKey != null && oldByKey.TryGetValue(i.IconKey, out var gone) &&
            !fresh.Any(a => Cmp.Equals(a.Name, gone.Name)));
        Apps = fresh;
        SaveCache();
        Raise();
        return added.Count > 0;
    }

    // ---- check ----------------------------------------------------------------------------

    async Task<List<WinUpdate.Driver>?> DriverResultsAsync(CheckReport report, CancellationToken ct)
    {
        if (DriverCacheValid)
        {
            report.Set("s_wu", ScanStatus.Cached);
            return _wuDrivers;
        }
        report.Set("s_wu", ScanStatus.Running);
        try
        {
            // The COM search itself cannot be cancelled. Share it across overlapping waits.
            if (_driverSearch == null || _driverSearch.IsCompleted)
                _driverSearch = Task.Run(WinUpdate.SearchDrivers);
            var drivers = await _driverSearch.WaitAsync(TimeSpan.FromMinutes(3), ct);
            report.Set("s_wu", ScanStatus.Finished);
            return drivers;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            report.Set("s_wu", ScanStatus.Stopped);
        }
        catch { report.Set("s_wu", ScanStatus.Error); }
        return null;
    }

    async Task PublishDriversAsync(CheckReport report, Task<List<WinUpdate.Driver>?> search,
        List<UpdateItem> previous, bool notify)
    {
        var drivers = await search;
        // Only the latest committed scan can append results. Leave current app rows untouched.
        if (Report != report || report.Cancelled || !Settings.SourceWinUpdate) return;
        if (drivers != null)
        {
            if (report.Sources["s_wu"] == ScanStatus.Finished)
            {
                _wuDrivers = drivers;
                _wuCheckedUtc = DateTime.UtcNow;
            }
            var fresh = new List<UpdateItem>();
            foreach (var d in drivers)
            {
                if (Items.Any(i => Cmp.Equals(i.Id, d.Id))) continue;
                var old = previous.FirstOrDefault(i => i.Source == WinUpdate.Src && Cmp.Equals(i.Id, d.Id));
                var item = new UpdateItem
                {
                    Name = d.Title, Id = d.Id, Available = d.Version, Source = WinUpdate.Src,
                    State = old?.State == UpdState.Failed ? UpdState.Failed : UpdState.Available,
                    Note = old?.State == UpdState.Failed ? old.Note : "",
                    Ignored = Settings.Ignored.Contains(d.Id, Cmp),
                    Skipped = Settings.SkippedVersions.TryGetValue(d.Id, out var v) && v == d.Version,
                };
                Items.Add(item);
                if (item.State == UpdState.Available && !item.Ignored && !item.Skipped &&
                    _notified.Add(item.Id + "|" + item.Available)) fresh.Add(item);
            }
            SaveCache();
            if (notify && fresh.Count > 0) NewUpdatesFound?.Invoke(fresh);
        }
        else
        {
            // Windows Update didn't answer: keep what it offered last time.
            Items.AddRange(previous.Where(d => d.State is UpdState.Available or UpdState.Failed &&
                !Items.Any(i => Cmp.Equals(i.Id, d.Id))).ToList());
            SaveCache();
        }
        Raise();
    }

    public async Task CheckAsync(bool notify)
    {
        if (Checking || JobRunning || Preparing) return;
        using var cancellation = new CancellationTokenSource();
        var ct = cancellation.Token;
        _scan = cancellation;
        var report = Report = new CheckReport(Settings);
        Task<List<WinUpdate.Driver>?>? driverResults = null;
        Task vendors = Task.CompletedTask;
        var previousDrivers = Items.Where(i => i.Source == WinUpdate.Src).ToList();
        bool committed = false;
        var oldGpu = Gpu;
        var oldNvidia = NvidiaLatest;
        var oldWeb = new Dictionary<string,WebInfo>(Web, Cmp);
        var oldError = LastError;
        CheckStage = "chk_scan";
        Checking = true;
        _checkStarted = DateTime.Now;
        LastError = null;
        Raise();
        try
        {
            Stage("chk_scan");
            if (Settings.SourceWinUpdate) driverResults = DriverResultsAsync(report, ct);
            var folders = Settings.PortableFolders.ToList();
            var apps = await Task.Run(() => Scanner.Scan(folders)).WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            CarrySites(Apps, apps.Where(a => !Settings.Mappings.ContainsKey(a.Name)).ToList());
            // Count the union of the Store catalog and Store-specific winget intervals.
            bool storeCommandRunning = false;
            async Task ScanCatalogAsync()
            {
                report.Set("s_store", ScanStatus.Running);
                try { await StoreCatalog.ScanAsync(apps.Where(a => !IsAppIgnored(a)).ToArray(), ct); }
                finally { if (!storeCommandRunning) report.Pause("s_store"); }
            }
            var catalogTask = Settings.SourceMsStore ? ScanCatalogAsync() : Task.CompletedTask;

            async Task CheckCustomAsync()
            {
                var custom = apps.Where(a => !IsAppIgnored(a) && Settings.CustomSources.ContainsKey(a.Name))
                    .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
                if (custom.Count > 0)
                {
                    report.Set("scan_custom",ScanStatus.Running);
                    Stage("chk_custom");
                    foreach (var a in custom)
                    {
                        ct.ThrowIfCancellationRequested();
                        await RefreshCustom(a,ct);
                    }
                    report.Set("scan_custom",ScanStatus.Finished);
                }
                else report.Set("scan_custom",ScanStatus.Skipped);
            }

            async Task CheckVendorsAsync()
            {
                report.Set("s_vendors", ScanStatus.Running);
                try
                {
                    var started = DateTime.UtcNow;
                    var targets = apps.Where(a => !IsAppIgnored(a) &&
                        !Settings.CustomSources.ContainsKey(a.Name) && !Settings.Mappings.ContainsKey(a.Name) &&
                        (a.Scope != InstallScope.Store || Settings.SourceMsStore)).ToArray();
                    // Isolate responses from a cancelled scan and from newer single-app checks.
                    var snapshots = targets.Select(a => new InstalledApp
                    {
                        Name = a.Name, Publisher = a.Publisher, Scope = a.Scope, Version = a.Version,
                        PackageArchitecture = a.PackageArchitecture, PackageFamilyName = a.PackageFamilyName, WingetId = a.WingetId
                    }).ToArray();
                    var status = await VendorVersions.CheckAsync(snapshots, ct, Apps, report);
                    ct.ThrowIfCancellationRequested();
                    report.Set("s_vendors", status);
                    if (Report != report || !Settings.SourceVendors) return;
                    for (int i = 0; i < targets.Length; i++)
                    {
                        var app = targets[i];
                        var result = snapshots[i];
                        if (app.Key != result.Key || app.VendorCheckedUtc > started) continue;
                        app.VendorVersion = result.VendorVersion;
                        app.VendorKey = result.VendorKey;
                        app.VendorCheckedUtc = result.VendorCheckedUtc;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { report.Set("s_vendors", ScanStatus.Stopped); }
                catch { report.Set("s_vendors", ScanStatus.Error); }
                finally
                {
                    if (committed && !Checking && Report == report && Apps == apps)
                    {
                        SaveCache();
                        Raise();
                    }
                }
            }

            // NVIDIA driver: its own source, works even without winget.
            if (Settings.SourceNvidia)
            {
                report.Set("s_nv",ScanStatus.Running);
                Stage("chk_nvidia");
                await RefreshNvidiaAsync(false,ct);
                report.Set("s_nv", Gpu==null ? ScanStatus.Skipped :
                    ReferenceEquals(oldNvidia,NvidiaLatest) ? ScanStatus.Cached : ScanStatus.Finished);
            }
            else Gpu = null;

            ct.ThrowIfCancellationRequested();
            var prev = Items.GroupBy(i => i.Source + "|" + i.Id, Cmp).ToDictionary(g => g.Key, g => g.First(), Cmp);
            if (Winget.FindExe() == null)
            {
                if (Settings.SourceVendors) vendors = CheckVendorsAsync();
                await CheckCustomAsync();
                foreach (var app in apps.Where(a => a.Scope == InstallScope.Store))
                    app.StoreResult = StoreCheck.Failed;
                report.Set("s_winget",ScanStatus.Error);
                report.Set("s_store",ScanStatus.Error);
                await catalogTask;
                ct.ThrowIfCancellationRequested();
                // Without winget, Chocolatey (if it is here) still works.
                if (Settings.SourceChoco && Choco.FindExe() != null)
                {
                    var only = await ChocoItemsAsync(apps, prev, ct);
                    ct.ThrowIfCancellationRequested();
                    _scan = null;
                    Items = only;
                    var freshC = only.Where(i => i.State == UpdState.Available && !i.Ignored && !i.Skipped && _notified.Add(i.Id + "|" + i.Available)).ToList();
                    if (notify && freshC.Count > 0) NewUpdatesFound?.Invoke(freshC);
                }
                _scan = null;
                Stage("chk_icons");
                Apps = apps;
                Offline = false;
                Items.RemoveAll(i => i.Source == WinUpdate.Src);
                committed = true;
                SaveCache();
                if (notify && NewNvidiaDriver() is { } nvOnly) NewUpdatesFound?.Invoke(new List<UpdateItem> { nvOnly });
                IconsByKey = await Task.Run(() => apps.Select(a => (a.Key, bmp: Icons.Load(a))).Where(x => x.bmp != null)
                    .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First().bmp!));
                IconsVersion++;
                report.Failed=true;
                LastError = Loc.T("err_no_winget");
                return;
            }

            // winget calls one after another: it does not like parallel runs.
            report.Set("s_winget",ScanStatus.Running);
            Stage("chk_winget");
            var ids = await Winget.GetExportIdsAsync(ct);
            ct.ThrowIfCancellationRequested();
            bool wingetFailed = false, listFailed = false;
            var ups = (await Winget.GetUpgradesAsync(ct,()=>{ wingetFailed = true; report.Set("s_winget",ScanStatus.Error); }))
                .Where(u => u.Source.Equals("msstore", StringComparison.OrdinalIgnoreCase) ? Settings.SourceMsStore : Settings.SourceWinget)
                .ToList();
            ct.ThrowIfCancellationRequested();
            wingetFailed &= Settings.SourceWinget && ups.Count == 0;

            bool storeOk = false;
            if (Settings.SourceMsStore)
            {
                report.Pause("s_winget");
                storeCommandRunning = true;
                report.Set("s_store", ScanStatus.Running);
                Stage("chk_store");
                var store = await Winget.StoreUpgradesAsync(ct);
                storeCommandRunning = false;
                if (catalogTask.IsCompleted) report.Pause("s_store");
                report.Set("s_winget", ScanStatus.Running);
                var seen = ups.Select(u => u.Id).ToHashSet(Cmp);
                storeOk = store.Success;
                ups.AddRange(store.Rows.Where(u => seen.Add(u.Id)));
            }
            Stage("chk_compare");
            var list = await Winget.GetListAsync(ct,()=>{ listFailed = true; report.Set("s_winget",ScanStatus.Error); });
            ct.ThrowIfCancellationRequested();
            report.Set("s_winget",ScanStatus.Finished);

            await catalogTask;
            ct.ThrowIfCancellationRequested();
            report.Set("s_store",storeOk && !apps.Any(a=>a.CatalogDiagnostic=="scan:timeout") ? ScanStatus.Finished : ScanStatus.Error);
            // Some winget versions report additional Store upgrades only in the installed list.
            if (Settings.SourceMsStore)
            {
                // Missing from the upgrade list alone does not establish that a package was checked.
                var catalog = list.Where(e => Cmp.Equals(e.Source, Winget.Store)).ToLookup(e => e.Name, Cmp);
                foreach (var app in apps.Where(a => a.Scope == InstallScope.Store))
                {
                    var matches = catalog[app.Name].ToList();
                    app.StoreResult = !storeOk ? StoreCheck.Failed
                        : matches.Count == 1 && matches[0].Version == app.Version &&
                          app.Version.Length > 0 && matches[0].Available.Length == 0 &&
                          !ups.Any(u => Cmp.Equals(u.Id, matches[0].Id))
                        ? StoreCheck.NoUpdate : StoreCheck.Manual;
                }
                var existing = ups.Select(u => u.Id).ToHashSet(Cmp);
                ups.AddRange(list.Where(e => Cmp.Equals(e.Source, Winget.Store) &&
                    e.Available.Length > 0 && !e.Id.EndsWith('…') && existing.Add(e.Id)));
            }

            // Long ids are cut with "…" in the table: restore them from the export.
            foreach (var u in ups.Where(u => u.Id.EndsWith('…')))
            {
                var pre = u.Id.TrimEnd('…');
                var match = ids.Where(i => i.StartsWith(pre, StringComparison.OrdinalIgnoreCase)).ToList();
                if (match.Count == 1) u.Id = match[0];
            }

            // Which installed programs winget knows (has a source for).
            var known = list.Where(e => e.Source.Length > 0).Select(e => e.Name).ToList();
            await Task.Run(() =>
            {
                foreach (var a in apps)
                    a.Recognized = a.Scope == InstallScope.Store ||
                                   (a.Scope != InstallScope.Portable && known.Any(k => Scanner.SameApp(k, a.Name)));
            });

            if (listFailed && list.Count == 0)
            {
                // Without winget's list every program would turn into "not recognized".
                var before = Apps.GroupBy(a => a.Name, Cmp).ToDictionary(g => g.Key, g => g.First(), Cmp);
                foreach (var a in apps)
                {
                    if (a.Scope == InstallScope.Portable || !before.TryGetValue(a.Name, out var o)) continue;
                    a.Recognized |= o.Recognized;
                    a.WingetId = o.WingetId;
                }
            }

            if (Settings.SourceVendors || Settings.SourceWinget)
            {
                var byTitle = list.Where(e => Cmp.Equals(e.Source, "winget") && !e.Id.EndsWith('…'))
                    .ToLookup(e => e.Name, Cmp);
                foreach (var app in apps)
                {
                    var matches = byTitle[app.Name].Where(e => Cmp.Equals(e.Version, app.Version) ||
                        (Cmp.Equals(e.Id, "Almico.SpeedFan") && InstalledBinary.Unknown(e.Version)))
                        .Select(e => e.Id).Distinct(Cmp).Take(2).ToList();
                    if (matches.Count == 1) app.WingetId = matches[0];
                }
                if (Settings.SourceVendors) vendors = CheckVendorsAsync();
            }

            var items = new List<UpdateItem>();
            foreach (var u in ups)
            {
                var currentVersion = u.Version;
                if (Cmp.Equals(u.Id, "Almico.SpeedFan") && InstalledBinary.Unknown(u.Version))
                {
                    var local = apps.Where(a => Cmp.Equals(a.Name, "SpeedFan (remove only)") ||
                        Cmp.Equals(a.Name, "SpeedFan")).ToArray();
                    if (local.Length == 1 && Version.TryParse(local[0].Version, out var actual) &&
                        Version.TryParse(u.Available, out _))
                    {
                        currentVersion = actual.ToString();
                        if (Classifier.CompareVersions(currentVersion, u.Available) >= 0) continue;
                    }
                }
                var it = new UpdateItem
                {
                    Name = u.Name.TrimEnd('…'),
                    Id = u.Id,
                    Current = currentVersion,
                    Available = u.Available,
                    Source = u.Source.Length > 0 ? u.Source : "winget",
                    State = !Cmp.Equals(u.Source, Winget.Store) && IsSelfUpdating(u.Id, u.Name) ? UpdState.SelfUpdating : UpdState.Available,
                    Ignored = Settings.Ignored.Contains(u.Id, Cmp),
                    Skipped = Settings.SkippedVersions.TryGetValue(u.Id, out var sv) && sv == u.Available,
                };
                // keep the last error visible until the next successful update
                if (it.State == UpdState.Available && prev.TryGetValue(it.Source + "|" + u.Id, out var p) &&
                    p.State == UpdState.Failed && p.Available == u.Available)
                {
                    it.State = UpdState.Failed;
                    it.Note = p.Note;
                }
                items.Add(it);
            }

            void Keep(IEnumerable<UpdateItem> old) =>
                items.AddRange(CarryOver(old, Apps, apps).Where(o => !items.Any(i => Cmp.Equals(i.Id, o.Id))));
            if (wingetFailed)
                Keep(Items.Where(i => i.Source != Choco.Src && i.Source != WinUpdate.Src && i.Source != Winget.Store &&
                    (!i.Mapped || Settings.Mappings.Values.Contains(i.Id, Cmp))));
            if (Settings.SourceMsStore && !storeOk) Keep(Items.Where(i => i.Source == Winget.Store));

            if (Settings.Mappings.Count > 0) { report.Set("s_winget",ScanStatus.Running); Stage("chk_mapped"); }
            // Programs the user mapped to a winget id by hand: compare with the newest version there.
            foreach (var (name, id) in Settings.Mappings.ToList())
            {
                var app = apps.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (app == null || app.Recognized || items.Any(i => Cmp.Equals(i.Id, id))) continue;
                ct.ThrowIfCancellationRequested();
                var latest = await Winget.LatestVersionAsync(id, ct);
                if (latest == null || Classifier.CompareVersions(latest, app.Version) <= 0) continue;
                var it = new UpdateItem
                {
                    Name = app.Name, Id = id, Current = app.Version, Available = latest, Source = "winget",
                    Mapped = true, IconKey = app.Key,
                    State = IsSelfUpdating(id) ? UpdState.SelfUpdating : UpdState.Available,
                    Ignored = Settings.Ignored.Contains(id, Cmp),
                    Skipped = Settings.SkippedVersions.TryGetValue(id, out var sv2) && sv2 == latest,
                };
                if (prev.TryGetValue("winget|" + id, out var p) && p.State == UpdState.Failed && p.Available == latest)
                { it.State = UpdState.Failed; it.Note = p.Note; }
                items.Add(it);
            }

            // Chocolatey on this PC: its programs and their updates, joined with winget's list without doubles.
            report.Set("s_winget",ScanStatus.Finished);
            void CountCandidates() => report.Candidates = items.Count(i=> !i.Ignored && !i.Skipped && i.State is UpdState.Available or UpdState.Failed);
            CountCandidates();
            bool chocoHere = Settings.SourceChoco && Choco.FindExe() != null;
            if (chocoHere)
            {
                foreach (var it in items)
                    if (it.Source != WinUpdate.Src)
                        it.IconKey ??= apps.FirstOrDefault(a => a.Scope != InstallScope.Portable && (it.Source != Winget.Store || a.Scope == InstallScope.Store) && Scanner.SameApp(a.Name, it.Name))?.Key;
                MergeChoco(items, await ChocoItemsAsync(apps, prev, ct), apps);
            }
            else
            {
                report.Set("s_choco",ScanStatus.Skipped);
                foreach (var a in apps) a.ChocoId = null;
            }
            CountCandidates();

            // Programs winget doesn't know: ask the Chocolatey catalog (once a day per program).
            if (Settings.SourceWeb)
            {
                var ask = apps.Where(a => IsPlainUnknown(a) || IsUncheckedSelf(a))
                    .Where(a => !Web.TryGetValue(a.Name, out var w) || DateTime.Now - w.Checked > TimeSpan.FromHours(20) ||
                                (chocoHere && w.Version.Length > 0 && w.Id.Length == 0)) // older answer without the package id
                    .Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(60).ToList();
                if (ask.Count > 0)
                {
                    report.Set("s_web",ScanStatus.Running);
                    Stage("chk_web");
                    var found = new System.Collections.Concurrent.ConcurrentDictionary<string, WebInfo>(StringComparer.OrdinalIgnoreCase);
                    await Parallel.ForEachAsync(ask, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken=ct }, async (name, token) =>
                    {
                        try { found[name] = await Chocolatey.LookupAsync(name, token); } catch { }
                    });
                    foreach (var (k, v) in found) Web[k] = v;
                    report.Set("s_web",found.Count==ask.Count?ScanStatus.Finished:ScanStatus.Error);
                }
                else report.Set("s_web",ScanStatus.Skipped);
            }

            // Programs the catalog shows as outdated: winget may know them by name though its full list didn't.
            if (Settings.SourceWinget)
            {
                var byName = apps.Where(NewerOnWeb).GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First()).Take(10).ToList();
                if (byName.Count > 0) { report.Set("s_winget",ScanStatus.Running); Stage("chk_byname"); }
                foreach (var a in byName)
                {
                    ct.ThrowIfCancellationRequested();
                    if (await WingetByNameAsync(a, prev, ct) is { } bi && !items.Any(i => Cmp.Equals(i.Id, bi.Id)))
                        items.Add(bi);
                }
                report.Set("s_winget",ScanStatus.Finished);
                CountCandidates();
            }

            await CheckCustomAsync();

            Stage("chk_icons");
            // Icons: only new programs are read, the rest come from memory.
            CountCandidates();
            var oldIcons = IconsByKey;
            var icons = await Task.Run(() =>
            {
                var d = new Dictionary<string, Bitmap>();
                foreach (var a in apps)
                {
                    ct.ThrowIfCancellationRequested();
                    if (d.ContainsKey(a.Key)) continue;
                    if (oldIcons.TryGetValue(a.Key, out var b) || (b = Icons.Load(a)!) != null) d[a.Key] = b;
                }
                return d;
            });
            foreach (var it in items)
                it.IconKey ??= apps.FirstOrDefault(a => a.Scope != InstallScope.Portable && (it.Source != Winget.Store || a.Scope == InstallScope.Store) && Scanner.SameApp(a.Name, it.Name))?.Key;
            // Old bitmaps are not disposed here: the window may still be showing one (progress panel).
            ct.ThrowIfCancellationRequested();
            _scan = null; // Commit the complete scan before sending notifications.
            IconsByKey = icons;
            IconsVersion++;

            Apps = apps;
            Items = items
                .OrderBy(i => i.State == UpdState.SelfUpdating)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            committed = true;
            Offline = wingetFailed;
            _offlineChecks = wingetFailed ? _offlineChecks + 1 : 0;
            if (!wingetFailed) Settings.LastCheck = DateTime.Now;

            var fresh = Items.Where(i => i.State == UpdState.Available && !i.Ignored && !i.Skipped && _notified.Add(i.Id + "|" + i.Available)).ToList();
            if (NewNvidiaDriver() is { } nvNew) fresh.Add(nvNew);
            if (notify && fresh.Count > 0) NewUpdatesFound?.Invoke(fresh);

            if (Settings.CheckSelfUpdate && (Settings.LastSelfCheck == null || DateTime.Now - Settings.LastSelfCheck > TimeSpan.FromHours(20)))
            {
                Stage("self_checking");
                await CheckSelfAsync();
            }

            Settings.Save();
            SaveCache();
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            report.Cancelled = true;
            Gpu = oldGpu;
            NvidiaLatest = oldNvidia;
            Web = oldWeb;
            LastError = oldError;
        }
        catch (Exception ex)
        {
            report.Failed = true;
            LastError = Loc.F("err_check", ex.Message);
        }
        finally
        {
            _scan=null;
            report.Finish(keepDrivers: committed && driverResults != null, keepVendors: committed && !vendors.IsCompleted);
            Checking = false;
            LastCheckDuration = DateTime.Now - _checkStarted;
            if (committed && driverResults != null)
                _ = PublishDriversAsync(report, driverResults, previousDrivers, notify);
            if (_portablePending) await RefreshPortableAsync();
            Raise();
        }
    }

    public void ResetSelfCheck()
    {
        NewDsu = null;
        SelfStatus = "";
        Settings.LastSelfCheck = default;
    }

    public async Task<bool> CheckSelfAsync()
    {
        try
        {
            var (res, rel) = await SelfUpdate.CheckAsync(Settings.TestBuilds);
            NewDsu = rel;
            SelfStatus = res switch
            {
                SelfUpdate.CheckResult.NewVersion => Loc.F("self_new", rel!.Tag),
                SelfUpdate.CheckResult.NoReleases => Loc.T("self_none"),
                _ => Loc.T("self_latest"),
            };
            Settings.LastSelfCheck = DateTime.Now;
            Settings.Save();
        }
        catch (Exception ex)
        {
            SelfStatus = Loc.F("self_err", ex.Message);
        }
        Raise();
        return NewDsu != null;
    }

    // ---- install --------------------------------------------------------------------------

    List<UpdateItem>? _jobItems;
    readonly List<JobItem> _userJobs = new();
    readonly Dictionary<string, JobItem> _elevatedJobs = new(Cmp);

    void RunUserJobs(List<JobItem> jobs)
    {
        var sc = SynchronizationContext.Current;
        bool delete = Settings.DeleteNewShortcuts;
        void Report(JobEvent e)
        {
            if (sc != null) sc.Post(_ => OnEvent(e), null);
            else OnEvent(e);
        }
        _ = Task.Run(async () =>
        {
            try { await Updater.RunAsync(jobs, Report, delete, stopBeforeNext: () => _queueStopping, elevatedUi: Updater.IsAdmin()); }
            catch
            {
                foreach (var job in jobs)
                    Report(new JobEvent { Id = job.Id, State = UpdState.Failed, What = "x_worker" });
                Report(new JobEvent { JobDone = true });
            }
        });
    }
    internal IReadOnlyList<UpdateItem> QueueItems => _jobItems ?? new List<UpdateItem>();
    volatile bool _queueStopping;
    internal bool QueueStopping => _queueStopping;
    internal void StopQueue()
    {
        if (!JobRunning || _queueStopping) return;
        if (_progressFile != null) File.WriteAllText(_progressFile + ".stop", "");
        _queueStopping = true;
        Raise();
    }
    int _jobDone;
    Process? _worker;
    string? _jobFile, _progressFile;
    long _progressPos;
    readonly StringBuilder _partial = new();
    System.Windows.Forms.Timer? _poll;

    /// <summary>The "close running programs?" question is open: a scheduled check or a second batch must not start.</summary>
    internal bool Preparing { get; private set; }

    /// <param name="askClose">Shows running programs; returns true = close them, false = keep, null = cancel.</param>
    public async Task StartUpdatesAsync(List<UpdateItem> requested, Func<List<string>, bool?> askClose)
    {
        if (JobRunning || Checking || Preparing) return;
        var items = requested
            .Where(i => i.State is UpdState.Available or UpdState.Failed or UpdState.SelfUpdating && !i.Id.EndsWith('…'))
            .ToList();
        if (items.Count == 0) return;

        Preparing = true;
        try
        {
            var running = await Task.Run(() => FindRunning(items));
            if (running.Count > 0)
            {
                var answer = askClose(running.Select(r => r.app).Distinct().ToList());
                if (answer == null) return;
                if (answer == true) await Task.Run(() => CloseAll(running.Select(r => r.proc)));
            }
        }
        finally { Preparing = false; }

        foreach (var i in items) { i.State = UpdState.Queued; i.Note = ""; }
        _queueStopping = false;
        _jobItems = items;
        _jobDone = 0;
        Current = null;
        CurrentPhase = "";
        CurrentPercent = -1;
        Raise();

        var job = new Job { Items = items.Select(i => new JobItem
        {
            Id = i.Id, Name = i.Name, Source = i.Source, Install = i.Mapped,
            Options = i.Source != Winget.Store && Settings.PackageOptions.TryGetValue(i.Id, out var o) ? o : new PackageOptions(),
            InstalledScope = Apps.FirstOrDefault(a => a.Key == i.IconKey)?.Scope switch
            {
                InstallScope.Machine => "machine",
                InstallScope.User or InstallScope.Store => "user",
                _ => "",
            },
        }).ToList() };

        // Keep the original user's context even when UAC uses another account.
        if (Updater.IsAdmin() || job.Items.All(i => i.IsUserPackage))
        {
            RunUserJobs(job.Items);
            return;
        }
        _userJobs.AddRange(job.Items.Where(i => i.IsUserPackage));
        job.Items.RemoveAll(i => i.IsUserPackage);
        foreach (var i in job.Items) _elevatedJobs[i.Id] = i;

        try
        {
            var dir = Path.Combine(Settings.DataDir, "jobs");
            Directory.CreateDirectory(dir);
            var stamp = Guid.NewGuid().ToString("N");
            _jobFile = Path.Combine(dir, $"job-{stamp}.json");
            _progressFile = Path.Combine(dir, $"progress-{stamp}.jsonl");
            File.WriteAllText(_progressFile, "");
            _progressPos = 0;
            _partial.Clear();
            job.ProgressFile = _progressFile;
            job.DeleteShortcuts = Settings.DeleteNewShortcuts;

            _worker = Worker.StartElevated(job, _jobFile);
        }
        catch (Exception ex)
        {
            // Blocked by an antivirus, disk full…: without this the queue would stay "running" until restart.
            foreach (var i in items.Where(i => _elevatedJobs.ContainsKey(i.Id)))
                Finish(i, UpdState.Failed, "x_worker", "", ex.Message);
            EndJob();
            return;
        }
        if (_worker == null)
        {
            _queueStopping = true;
            foreach (var i in items.Where(i => _elevatedJobs.ContainsKey(i.Id)))
                Finish(i, UpdState.Failed, "x_uac", "");
            EndJob();
            return;
        }

        // Read progress once a second, only while an update batch is running.
        _poll = new System.Windows.Forms.Timer { Interval = 1000 };
        _poll.Tick += (_, _) => PollProgress();
        _poll.Start();
    }

    void PollProgress()
    {
        if (_progressFile == null) return;
        // Asked before reading: lines written just before the exit are then always seen.
        bool exited = _worker?.HasExited == true;
        try
        {
            using var fs = new FileStream(_progressFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > _progressPos)
            {
                fs.Seek(_progressPos, SeekOrigin.Begin);
                var buf = new byte[fs.Length - _progressPos];
                int n = fs.Read(buf, 0, buf.Length);
                _progressPos += n;
                _partial.Append(Encoding.UTF8.GetString(buf, 0, n));
                var text = _partial.ToString();
                int last = text.LastIndexOf('\n');
                if (last >= 0)
                {
                    _partial.Clear().Append(text[(last + 1)..]);
                    foreach (var line in text[..last].Split('\n'))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        try { if (JsonSerializer.Deserialize<JobEvent>(line) is { } e) OnEvent(e); } catch { }
                        if (!JobRunning) return;
                    }
                }
            }
        }
        catch { }

        if (JobRunning && exited)
        {
            // Worker died without saying "done".
            foreach (var i in _jobItems!.Where(i => _elevatedJobs.ContainsKey(i.Id) &&
                i.State is UpdState.Queued or UpdState.Running or UpdState.Waiting).ToList())
                Finish(i, UpdState.Failed, "x_worker", "");
            EndJob();
        }
    }

    void OnEvent(JobEvent e)
    {
        if (_jobItems == null) return;
        if (e.JobDone)
        {
            if (e.What == "x_shortcuts")
                Journal.Add(new JournalEntry { Time = DateTime.Now, Name = Loc.T("j_desktop"), Method = "DC Software Updater", What = e.What, Arg = e.Arg, Ok = true });
            EndJob();
            return;
        }
        var it = _jobItems.FirstOrDefault(i => Cmp.Equals(i.Id, e.Id));
        if (it == null || it.State is UpdState.Done or UpdState.Failed) return;
        // Retry only the original request, once, after the elevated worker finishes.
        if (!_queueStopping && e.State == UpdState.Failed && e.Arg == Winget.UserContextError &&
            _elevatedJobs.TryGetValue(it.Id, out var retry) && retry.IsWinget)
        {
            _elevatedJobs.Remove(it.Id);
            _userJobs.Add(retry);
            it.State = UpdState.Queued;
            Raise();
            return;
        }
        if (e.Phase.Length > 0)
        {
            Current = it; CurrentPhase = e.Phase; CurrentPercent = e.Percent;
            ProgressChanged?.Invoke();
            return;
        }
        Current = it;
        CurrentPhase = e.State == UpdState.Waiting ? "wait" : "";
        CurrentPercent = -1;
        ProgressChanged?.Invoke();
        if (e.State is UpdState.Done or UpdState.Failed)
            Finish(it, e.State, e.What, e.Arg, e.Detail);
        else
        {
            it.State = e.State;
            it.Note = e.What.Length > 0 ? Loc.F(e.What, e.Arg) : "";
            Raise();
        }
    }

    void Finish(UpdateItem it, UpdState state, string what, string arg, string detail = "")
    {
        if (state == UpdState.Done && it.Source == Choco.Src && what != "x_reboot" &&
            !Choco.Confirmed(it, Apps.FirstOrDefault(a => a.Key == it.IconKey)))
        {
            state = UpdState.Failed;
            what = "x_choco_unverified";
        }
        it.State = state;
        it.Note = what.Length > 0 ? Loc.F(what, arg) : "";
        _jobDone++;
        Journal.Add(new JournalEntry
        {
            Time = DateTime.Now,
            Name = it.Name, PackageId = it.Id, Source = it.Source,
            Method = it.Source == Winget.Store ? "Microsoft Store" : it.Source == Choco.Src ? Choco.Display : it.Source == WinUpdate.Src ? WinUpdate.Src : "winget",
            From = it.Current,
            To = it.Available,
            What = what,
            Arg = arg,
            Ok = state == UpdState.Done,
            Detail = detail,
        });
        Raise();
    }

    void EndJob()
    {
        _poll?.Stop();
        _poll?.Dispose();
        _poll = null;
        _worker?.Dispose();
        _worker = null;
        try { if (_jobFile != null) File.Delete(_jobFile); } catch { }
        try { if (_progressFile != null) { File.Delete(_progressFile); File.Delete(_progressFile + ".stop"); } } catch { }
        _jobFile = _progressFile = null;
        _elevatedJobs.Clear();
        if (!_queueStopping && _userJobs.Count > 0)
        {
            var next = _userJobs.ToList();
            _userJobs.Clear();
            RunUserJobs(next);
            return;
        }
        _userJobs.Clear();
        var finished = _jobItems ?? new List<UpdateItem>();
        if (finished.Any(i => i.Source == WinUpdate.Src && i.State == UpdState.Done)) _wuDrivers = null;
        foreach (var pending in finished.Where(i => i.State == UpdState.Queued))
            pending.State = UpdState.Available;
        _queueStopping = false;
        _jobItems = null;
        JobFinished?.Invoke(
            finished.Where(i => i.State == UpdState.Done).ToList(),
            finished.Where(i => i.State == UpdState.Failed).ToList());
        Current = null;
        CurrentPhase = "";
        ProgressChanged?.Invoke();
        var done = finished.Where(i => i.State == UpdState.Done).ToList();
        Items.RemoveAll(i => done.Contains(i));
        SaveCache();
        Raise();
        if (done.Count == 0) return;
        _ = RefreshInstalledAsync(done);
    }

    async Task RefreshInstalledAsync(List<UpdateItem> done)
    {
        // A local inventory refresh covers non-winget installers without polling every catalog.
        if (done.Any(i => i.Source == Choco.Src || i.Source == WinUpdate.Src))
        {
            try { await QuickRescanAsync(force: true); } catch { }
            return;
        }
        var snapshot = Apps;
        foreach (var item in done)
        {
            if (Checking || JobRunning || Apps != snapshot) return;
            var app = snapshot.FirstOrDefault(a => a.Key == item.IconKey);
            try
            {
                var entries = await Winget.ListOneAsync(item.Id, item.Name);
                if (Checking || JobRunning || Apps != snapshot) return;
                var entry = entries.FirstOrDefault(e => Cmp.Equals(e.Id, item.Id) &&
                    (e.Source.Length == 0 || Cmp.Equals(e.Source, item.Source)));
                if (entry == null) continue;
                if (entry.Available.Length > 0 && entry.Available != item.Available &&
                    Classifier.CompareVersions(entry.Available, entry.Version) > 0 &&
                    !Items.Any(i => Cmp.Equals(i.Id, item.Id)))
                {
                    Items.Add(new UpdateItem
                    {
                        Id = item.Id, Name = item.Name, Source = item.Source, IconKey = item.IconKey,
                        Current = entry.Version, Available = entry.Available, Mapped = item.Mapped,
                        State = IsSelfUpdating(item.Id, item.Name) ? UpdState.SelfUpdating : UpdState.Available,
                        Ignored = Settings.Ignored.Contains(item.Id, Cmp),
                        Skipped = Settings.SkippedVersions.TryGetValue(item.Id, out var skipped) && skipped == entry.Available
                    });
                    SaveCache();
                    Raise();
                }
                if (app == null || Classifier.CompareVersions(entry.Version, app.Version) <= 0) continue;
                var oldKey = app.Key;
                app.Version = entry.Version;
                if (app.Scope == InstallScope.Store)
                {
                    app.BundleVersion = null;
                    app.CatalogVersion = null;
                    app.CatalogDiagnostic = null;
                    app.StoreResult = StoreCheck.NoUpdate;
                }
                if (IconsByKey.Remove(oldKey, out var icon)) IconsByKey[app.Key] = icon;
                foreach (var other in Items.Where(i => i.IconKey == oldKey)) other.IconKey = app.Key;
                SaveCache();
                Raise();
            }
            catch { /* The next scheduled scan reconciles unavailable packages. */ }
        }
    }

    // ---- running programs -----------------------------------------------------------------

    List<(string app, Process proc)> FindRunning(List<UpdateItem> items)
    {
        var res = new List<(string, Process)>();
        var self = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
        var dirs = new List<(string app, string dir)>();
        foreach (var it in items)
        {
            // The linked program first: a loose name match could name (and close) a different one.
            var a = Apps.FirstOrDefault(x => x.Key == it.IconKey)
                ?? Apps.FirstOrDefault(x => !string.IsNullOrEmpty(x.InstallLocation) && Scanner.SameApp(x.Name, it.Name));
            var d = a?.InstallLocation?.Replace('/', '\\').TrimEnd('\\');
            if (string.IsNullOrEmpty(d) || d.Length < 4 || !Directory.Exists(d) || IsSharedFolder(d)) continue;
            if (self.StartsWith(d, StringComparison.OrdinalIgnoreCase)) continue;
            dirs.Add((it.Name, d + "\\"));
        }
        if (dirs.Count == 0) return res;

        foreach (var p in Process.GetProcesses())
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            if (path == null) { p.Dispose(); continue; }
            var hit = dirs.FirstOrDefault(d => path.StartsWith(d.dir, StringComparison.OrdinalIgnoreCase));
            if (hit.app != null) res.Add((hit.app, p)); else p.Dispose();
        }
        return res;
    }

    /// <summary>Some installers register "C:\Program Files" or the Windows folder itself: everything running would match.</summary>
    static bool IsSharedFolder(string dir) => new[]
    {
        Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
        Environment.SpecialFolder.Windows, Environment.SpecialFolder.CommonApplicationData,
        Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.DesktopDirectory,
    }.Select(f => Environment.GetFolderPath(f)).Any(shared => shared.Length > 0 &&
        (shared + "\\").StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) ||
        dir.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            StringComparison.OrdinalIgnoreCase) ||
        dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase);

    static void CloseAll(IEnumerable<Process> procs)
    {
        var list = procs.ToList();
        foreach (var p in list) { try { p.CloseMainWindow(); } catch { } }
        var until = DateTime.Now.AddSeconds(8);
        foreach (var p in list)
        {
            try
            {
                var left = until - DateTime.Now;
                if (!p.WaitForExit(left > TimeSpan.Zero ? (int)left.TotalMilliseconds : 0))
                    p.Kill();
            }
            catch { }
            finally { p.Dispose(); }
        }
    }
}
