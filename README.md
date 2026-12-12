# DIMEX Software Updater (DSU)

Portable Windows app that finds installed programs and keeps them up to date.

- Finds programs in the registry (for all users and per user), Microsoft Store apps and portable programs in chosen folders.
- Checks updates through winget and Chocolatey.
- Installs updates one at a time; if another installation is running (code 1618) it waits and retries.
- Programs that update themselves (Claude, Chrome, Edge…) are marked and left alone.
- Plain-language errors and an update log.
- Tray icon, scheduled checks, notifications, RU / RO.
- Updates itself from the releases of this repository.

## Downloads

| File | When to use |
|---|---|
| `DSU.exe` | small; needs .NET 10 Desktop Runtime |
| `DSU-full.exe` | larger; runs on any Windows 10/11 without .NET |

Settings are kept in `DSU-data` next to the exe (or `%LOCALAPPDATA%\DSU` if that folder is read-only).

## Build

Push to `main` builds a test version (Actions → artifact). A `vX.Y.Z` tag publishes a release.
