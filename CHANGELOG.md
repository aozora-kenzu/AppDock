# Changelog

All notable changes to **AppDock** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.2] - 2026-12-21

Security, thread-safety, storage protection & watcher reliability fixes

### Security
- **Mandatory SHA-256 Checksum for Self-Update**: `CanSelfUpdate` and `DownloadAndVerifyUpdateAsync` now require a valid `.sha256` release asset and abort self-update if the checksum asset is missing or fails verification.

### Fixed
- **Thread-Safe Catalog Synchronization**: Added lock synchronization (`_syncRoot`) in `AppCatalogService`, separated pure disk scanning (`ScanSourceCandidates`) from catalog mutations (`ApplyRescanCandidates`), and serialized all rescan and `SourceWatcherService` updates onto the UI thread to prevent race conditions.
- **Shortcut `.lnk` Deduplication on Target Changes**: Prioritized `OriginPath` for `.lnk` shortcuts in `BuildDedupKey` so retargeted shortcuts update their existing catalog entry instead of creating duplicate entries.
- **Icon Cache Invalidation**: Keyed `_entryIconCache` with a source signature (`CustomIconPath|TargetPath|OriginPath`), invalidated entry icons when `TargetPath` changes in Edit App, and cleared the fast-path cache after rescans so updated executable icons refresh automatically.
- **In-Place File Change Detection in `SourceWatcherService`**: Subscribed to `FileSystemWatcher.Changed` alongside `Created`, `Deleted`, and `Renamed` so in-place shortcut or script edits trigger debounced rescans.
- **Safe Snapshot on `Shell:AppsFolder` STA Enumeration**: Added cancellation and synchronized snapshot copying in `InstalledAppsScannerService` so a 5-second timeout cannot race with the background STA COM enumeration thread.
- **Single-Instance Mutex Release Order on Update**: Validated updater process startup before calling `Program.ReleaseInstanceGuard()` so failed updater launches do not drop the single-instance guard.
- **Corrupt JSON Backup & Overwrite Protection**: `PortableStorageService` now backs up unreadable JSON files to `.corrupt.<timestamp>.bak`, logs and notifies via toast, and blocks empty autosave overwrites until valid data is saved.

## [1.0.1] - 2026-12-19

Status Bar Only mode, Dock context menu, drag-drop reorder & tray overflow

### Added
- **Top Status Bar Only Mode (Without Desktop Dock)**: Added a dedicated **Status Bar Only — Top of Screen (without Dock)** toggle in **Dock Settings**, header bar, System Tray menu, and Top Status Bar right-click menu. Runs live system telemetry, clock, System Tray overflow (`^`), quick settings, and power actions strictly locked to the top of the screen (`ABE_TOP` AppBar) without showing the bottom Dock or hiding the Windows Taskbar.
- **Dock Right-Click Context Menu**: Right-click any Dock application icon for quick actions (*Launch*, *Run as Administrator*, *Open Containing Folder*, *Close Running Window(s)*, *Pin / Unpin*, *Edit Application*, *Remove from AppDock*, *Dock Settings*) or right-click the Dock background for *Open Launchpad*, *Open Full AppDock*, *Dock / Launchpad Settings*, *Toggle Auto-Hide*, and *Hide / Restore Windows Taskbar*.
- **Direct Drag & Drop Icon Reordering in Dock**: Left-click and drag any Dock icon horizontally (7 DIP threshold) with live left/right drop insertion indicators to reorder icons directly and persist `SortOrder` to `data/apps.json`.
- **External Shortcut Drag & Drop Directly onto Dock**: Drop `.exe`, `.lnk`, `.bat`, `.cmd`, `.ps1`, or `.url` files from Desktop or File Explorer directly onto the Dock to add, auto-pin, and insert them at the exact drop slot (including instant Auto-Hide reveal when dragging to the bottom screen edge).
- **Windows System Tray Overflow (`^`) Button in Status Bar**: Added a `^` chevron button with a vertical divider immediately left of Wi-Fi on both the Top Status Bar and Attached Status Bar (toggleable in **Dock Settings**). Works seamlessly even while **Hide Windows Taskbar** is active via temporary shell tray reveal without disturbing maximized windows' Work Area.

## [1.0.0] - 2026-12-19

Portable Windows launcher with macOS-style Dock, Launchpad, and auto-scan

### Added
- **Universal Drag & Drop Onboarding**: Drop `.exe`, `.lnk`, `.bat`, `.cmd`, `.ps1`, `.url`, or folders directly onto AppDock; dropped folders prompt **Batch Folder Auto-Scan** or **Single App Folder** mode.
- **Batch Folder Auto-Scan & Auto-Watch**: Scan parent portable folders (`MaxDepth` 1-4) with smart noise filtering (`unins*`, `*uninstall*`, `*crashpad*`, `*updater*`, `createdump.exe`, `bin/`, `obj/`, `node_modules/`, `.git/`), automatic subfolder categorization, and debounced `FileSystemWatcher` synchronization while preserving user-edited app names, categories, tags, and arguments.
- **Single Folder Scan with Quick Picker**: Rank primary executable candidates automatically and open a clean checkbox picker modal whenever multiple executables or scripts are present.
- **Native Icon Extraction & Portable Cache**: Extract high-resolution icons from `.exe`, `.lnk`, `.ico`, and custom images into `data/icons-cache/` with an O(1) in-memory icon cache for instant startup and zero-lag typing, plus custom icon overrides per app.
- **Portable Relative Paths & Launch Controls**: Automatically store relative paths when targets share the launcher drive, flag missing targets with a red `MISSING` badge, and configure per-app arguments, working directory, *Run as Administrator*, *Pin*, and launch window mode (`Normal` / `Minimized` / `Hidden`).
- **Accurate Ranked Search (`AppSearchMatcher`)**: Unified zero-lag debounced search across Main Window, all 3 Launchpad tabs, and Installed Apps prioritizing exact, prefix, word-boundary/CamelCase, multi-word, word-initials acronym, and executable filename matches while rejecting directory path, generic category, and random subsequence noise.
- **System Tray, Win32 Global Hotkey & 3-Tab Launchpad (Compact / Fullscreen)**: Native Avalonia `TrayIcon` with *Open Launchpad*, *Show / Hide Desktop Dock*, *Show / Hide Full AppDock*, *Pinned Apps* submenu, and *Rescan All Sources* alongside a customizable Win32 `RegisterHotKey` shortcut (`Alt+Space` default). Pressing the hotkey summons the frameless **Launchpad** organized into 3 tabs (**Tab 1: Start Menu** installed Windows/Store apps, **Tab 2: Pinned Apps**, **Tab 3: All Applications**) with `Ctrl+1/2/3` shortcuts, 1-click launch, right-click pin to Dock, automatic top offset below the Top Status Bar in Fullscreen mode, and a dedicated **Launchpad** settings page supporting **Compact Popup** or **Fullscreen (macOS Launchpad)** mode with live controls for icon size, tile dimensions, label font size, spacing, opacity, and corner radius.
- **macOS-Style Desktop Dock & Thin Status Bar (Attached or Top-of-Screen)**: Optional floating bottom Dock (`DockWindow`) with smooth 60fps slide/fade reveal & hide animations, configurable **Auto-Hide Reveal Delay** (`Instant 0 ms`–`1000 ms`), and **Live Window Hover Highlight Preview** (`DockPreviewWindow`, supporting single and multiple open windows with live thumbnails, focus/restore, quick close, and adjustable card size). Paired with an anti-jitter thin status bar that can be **attached to the Dock** or **detached to a full-width top screen bar** (`TopStatusBarWindow`, registered as a native Windows AppBar `ABE_TOP`). Displays live **System Monitor** (`CPU`, `RAM`, `Storage` HDD/SSD/NVMe used/total & `% free`, split `Download` & `Upload` speed), **Date & Time**, **System Quick Settings** (`Wi-Fi/LAN`, `Bluetooth`, `Sound` with volume flyout slider & scroll-wheel control, `Battery`), quick actions (`Win+A`, Full AppDock), and **Restart / Shutdown** buttons with confirmation popups separated by vertical dividers, a left/right configurable **Launchpad** icon pinned in the Dock, optional **Hide Windows Taskbar** via native `SHAppBarMessage` with automatic Work Area expansion and restore on exit + emergency **Restore Taskbar** action, plus a dedicated **Dock** configuration page in Full Mode for live adjustments of dock size, icon size, font sizes, spacing, opacity, auto-hide & reveal delay, hover preview size, and module visibility.
- **Windows Installed Apps Picker (Read-Only)**: Dedicated **Installed Apps** page in Full Mode scanning Windows Start Menu shortcuts and Microsoft Store / UWP apps (`shell:AppsFolder`) with instant ranked search, Desktop/Store filters, native icon extraction, and 1-click **Add** / **Pin to Dock** actions (Zero Registry).
- **Zed.dev GitHub Dark Workspace**: Frameless custom titlebar, collapsible sidebar (`Ctrl+B`), instant `Ctrl+K` search, Grid Cards & Compact List views, `Shift+Drag` card reorder, collapsible secret-redacted Live Logs drawer, in-app toast notifications, `ForceSmoothAnimations` / `ReducedMotion` toggles, single-instance named mutex, persistent `data/window-state.json`, and SHA-256 verified **Update & Restart** via GitHub Releases.
