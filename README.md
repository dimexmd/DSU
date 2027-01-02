# DC Software Updater (DSU)

## 2.0.9

Known updates stay in the list when a publisher site, the Store or your own source does not answer, and a single check reports the error instead of "latest version". An uninstalled program leaves Available updates right away, and skipped versions no longer trigger notifications. An overdue automatic check runs 10 minutes after the start even when the check at startup is off. Skipping the installer hash check is allowed only while the update runs.

## 2.0.8

The app is now called DC Software Updater. Settings, file names and updates from earlier versions are unaffected. CrystalDiskInfo and CrystalDiskMark links open the right section of the download page.

## 2.0.7

In All programs, a group that was empty when you arranged the groups now appears in its usual place instead of at the bottom, so available updates stay on top. DSU offers its own new version only after the release files are uploaded.

## 2.0.6

When the winget catalog is unavailable, DSU keeps the updates found by the last successful check, shows their date and retries sooner. Restart and "another installation is running" results from winget are now recognized. Programs from shared folders such as Program Files are no longer offered for closing.

## 2.0.5

Publisher checks now show partial results and a count of successful checks. Hover over the result or the status bar to see which applications could not be checked and why.

## 2.0.4

With Official websites enabled, DSU checks the bundled [source catalog](sources.json) for updates once a day over HTTPS from this repository. DSU matches application names locally and verifies the publisher or a unique winget ID. It queries GitHub Releases or built-in publisher endpoints for matching applications. Chrome, Edge and VLC use the detected x86, x64 or ARM64 channel. WinRAR uses x64 only. Unknown architectures are skipped. The custom source editor can look up a publisher website using an exact winget package ID or name. Review the domain before testing or saving. Ambiguous page versions are shown as candidates only. The catalog adds version notices only. Disable Official websites to turn off these requests.

For unrecognized programs, open the actions menu and choose “Review suggested source…” when available. Check the address and publisher before using Check or Save. Save adds a local custom source for future scans.

## 2.0.3

The WPF interface keeps the installation result visible until dismissed or the next installation starts. The actions menu opens next to the ellipsis button.

Windows Update searches for drivers alongside application checks. You can use the program list while Windows finishes. DSU caches successful driver searches on this PC for 24 hours and clears the cache after a driver installation. Hover over the status line to review source times. Sources can run in parallel, so their times may add up to more than the overall application check.

## 2.0.2

- Updates includes newer versions of self-updating apps. These stay outside bulk installation. Use the arrows in All Programs to reorder groups in WPF.
- Official websites checks release versions for stable Firefox, Thunderbird and TeamViewer 15. You can disable this source in Settings. A publisher release may precede availability in Microsoft Store. DSU keeps Store installations on their original channel.
- Per-user updates run separately from elevated tasks. DSU retries winget error 0x8A15007D once without elevation and skips the full catalog scan after installation.

## 2.0.1

Select individual updates or all eligible programs from the table. The download button shows the total selection across filters. Hover over a program name to see its path and click to open its folder when available.

The WPF front end uses DSU’s own icons and the existing update engine. Press F9 to switch between WPF and classic mode. Right-click a program or use the dots to open its actions. Settings includes source switches, scheduling, language and notifications. All settings stay in WPF. General includes menu color, close behavior and shortcut cleanup. Files and data manages portable folders, bundle export/import and data location. Start with `--classic` to bypass WPF for this session. Theme changes take effect after restart. Download the Full x64 build for a self-contained installation.

Portable Windows app that finds installed programs and keeps them up to date.

The Programs page shows the active queue and download progress when reported by the installer. Stop queue lets the current installation finish and skips the remaining packages. Use the journal filters to find failed updates. Retry uses a matching package from the current update list. The startup check and the periodic schedule can be enabled independently.

During a check, the Programs page shows the current stage, elapsed time and status of enabled sources. The ring counts processed sources, including skipped, cached and failed checks. Preliminary update counts may change as DSU matches packages. Stop cancels the current check before publication of the new list. An external Windows Update search may still finish in the background. The results panel returns to the list automatically or immediately via Programs.

- Finds programs in the registry (for all users and per user), Microsoft Store apps and portable programs in chosen folders.
- Adding or removing a portable folder refreshes the program list. DSU scans standalone EXEs in that folder and looks for a main EXE in each immediate subfolder or its bin directory.
- Hover over a program name to see its executable path or, if unavailable, its installation folder.
- Checks updates through winget and Chocolatey.
- Right-click an update and choose “Skip version” to hide only that version. Restore it under Ignored. Portable copies are tracked by executable path.
- Checks Microsoft Store via the Microsoft Display Catalog and winget. With Store checks enabled, DSU sends package family names and the Windows region to Microsoft. It filters catalog results by architecture and minimum Windows version. For bundles, both version columns show bundle versions and the app card shows the installed app version.
- Ignores stale catalog entries for 3D Viewer, Paint 3D, Windows Maps and 3D Builder, which Microsoft removed from the Store.
- Marks [Cortana](https://support.microsoft.com/en-us/topic/end-of-support-for-cortana-d025b39f-ee5b-4836-a954-0ab646ee1efa), [Dev Home](https://learn.microsoft.com/windows/dev-home/), [OneNote for Windows 10](https://learn.microsoft.com/microsoft-365-apps/deploy/onenote-for-windows-10-migration-guide), [Windows Mail and Calendar](https://support.microsoft.com/en-us/office/outlook-for-windows-the-future-of-mail-calendar-and-people-on-windows-11-715fc27c-e0f4-4652-9174-47faa751b199) and [Office 2010](https://learn.microsoft.com/lifecycle/products/microsoft-office-2010) as out of support. Direct package updates still take priority.
- Updates offered by winget can be installed individually or with Update all. For catalog-only updates use the Store button. Microsoft Store determines device eligibility and rollout. Missing or incompatible catalog data does not confirm that an app is current.
- Installs updates one at a time; if another installation is running (code 1618) it waits and retries.
- All programs includes ignored entries. The sidebar, footer and cards count the same program rows. Other groups self-updating apps, games, Store-managed apps and components. In Other, rows are grouped by status by default. Click the Status header to filter groups for this session independently of All programs.
- Programs that update themselves (Claude, Chrome, Edge…) can show a newer version under Other. DSU excludes them from manual updates and the update count while self-updating mode is enabled.
- “Check in Microsoft Store” opens the Store only for Store-associated apps. For standalone Claude Desktop, “Open program website” opens the official Claude download page.
- Plain-language errors and an update log.
- Tray icon, scheduled checks, notifications, EN / RO / RU.
- Updates itself from the releases of this repository.

## Downloads

| File | When to use |
|---|---|
| `DSU.exe` | small; needs .NET 10 Desktop Runtime |
| `DSU-full.exe` | larger; runs on any Windows 10/11 without .NET |

Settings are kept in `DSU-data` next to the exe (or `%LOCALAPPDATA%\DSU` if that folder is read-only).
After a Store scan, `store-catalog.txt` in the data folder lists package identifiers, versions and diagnostic results for the most recent check. Review it before sharing.

## Build

Push to `main` builds a test version (Actions → artifact). A commit titled `Release DSU X.Y.Z` publishes a stable release, the build creates its tag.
