<div align="center">

<img src="src/AppDock.App/Assets/appicon.png" alt="AppDock Logo" width="96" height="96" />

<h1>AppDock v1 (v1.0.1)</h1>

<p><strong>Universal Portable Windows Application Launcher with Drag &amp; Drop, Batch/Single Auto-Scan, System Tray &amp; Global Hotkey</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> &middot; 100% Portable Single-File &middot; Styled with Zed.dev Layout, GitHub Dark Palette &amp; Ioskeley Mono</p>

<p>
  <a href="https://github.com/aozora-kenzu/AppDock/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/AppDock/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/AppDock/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/AppDock/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/AppDock/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/AppDock?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/AppDock/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/AppDock?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/AppDock?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/AppDock/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/AppDock/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/main-workspace.png" alt="AppDock v1 Main Workspace" width="900" />

</div>

---

## Overview

**AppDock v1** is a fast, 100% portable universal application launcher for Windows built natively on **.NET 10** and **Avalonia UI 12** (zero WebView2, Electron, WinForms, or WPF overhead). Organize portable tools, installed applications, scripts, and web shortcuts inside a clean Zed-inspired **GitHub Dark** deck with instant `Ctrl+K` fuzzy search, **System Tray** integration, and a customizable Win32 **Global Hotkey** (`Alt+Space` default).

Add apps effortlessly via **Universal Drag & Drop** (`.exe`, `.lnk`, `.bat`, `.cmd`, `.ps1`, `.url`, or folders), **Batch Folder Auto-Scan** with real-time `FileSystemWatcher` synchronization, or **Single App Folder Scan** with a smart multi-candidate **Quick Picker**. Every catalog entry, source rule, icon cache, window geometry, and log stays strictly inside `data/` alongside `AppDock.exe` — zero Windows Registry entries and zero `%AppData%` writes.

---

## Screenshots

| Main Launcher Workspace (Grid View) | Desktop Dock & Status Bar Settings |
| :---: | :---: |
| <img src="docs/screenshots/main-workspace.png" alt="Main Workspace" /> | <img src="docs/screenshots/dock-settings.png" alt="Dock Settings" /> |

| 3-Tab Launchpad (Compact / Fullscreen) | Settings & Global Hotkey Modal |
| :---: | :---: |
| <img src="docs/screenshots/launchpad-popup.png" alt="Launchpad Popup" /> | <img src="docs/screenshots/settings-modal.png" alt="Settings Modal" /> |

---

## Highlights

- **Universal Drag & Drop Onboarding**
  Drop `.exe`, `.lnk` (resolved via Windows Shell Link COM), `.bat`, `.cmd`, `.ps1`, `.url`, or folders directly onto the window. Dropping a folder opens a quick mode selector to register it as a **Batch Folder** or **Single App Folder**.
- **Batch Folder Auto-Scan & Smart Executable Filter**
  Register portable suite roots (e.g., `D:\PortableApps\`) with configurable `MaxDepth` (1-4), extension filters, automatic category assignment from subfolder names, and debounced `FileSystemWatcher` auto-sync. Noise binaries (`unins*.exe`, `*uninstall*`, `*crashpad*`, `*updater*`, `createdump.exe`, `bin/`, `obj/`, `node_modules/`, `.git/`) are skipped automatically, and user-edited names/categories/arguments are never overwritten on rescan.
- **Single Folder Scan & Quick Picker**
  Point to a single application directory; AppDock ranks the main executable candidate and opens a checkbox **Quick Picker** modal whenever multiple launchable targets exist.
- **Native Icon Cache & Relative Path Portability**
  Extracts native icons into `data/icons-cache/` for instant startup, supports custom icon overrides, automatically stores relative paths when targets share the launcher drive, and flags unavailable targets with a red `MISSING` badge.
- **1-Click Tabbed Launchpad (Compact or Fullscreen), System Tray & Global Hotkey**
  Summon a frameless `Topmost` **Launchpad** from anywhere via Win32 `RegisterHotKey` (`Alt+Space` default, switchable to Full Window in Settings) or from the Dock icon. Organized into 3 fast tabs (**Tab 1: Start Menu** Windows/Store apps, **Tab 2: Pinned Apps**, **Tab 3: All Applications**) with `Ctrl+1/2/3` switching, accurate zero-lag ranked search, single-click launch, and a dedicated **Launchpad** settings page to switch between **Compact Popup** and **Fullscreen (macOS Launchpad)** modes (with automatic top offset below the Top Status Bar) and customize icon size, tile dimensions, label font size, spacing, opacity, and corner radius live. Also includes a System Tray menu with *Open Launchpad*, *Desktop Dock*, and *Pinned Apps*.
- **macOS-Style Desktop Dock & Thin Status Bar (Attached or Top-of-Screen)**
  Enable a floating `Topmost` macOS-style Dock with smooth 60fps slide & fade reveal animations, configurable **Auto-Hide Reveal Delay** (`Instant 0 ms` up to `1000 ms`), **Live Window Hover Highlight Previews** (supports single and multiple open windows per app with live thumbnails, 1-click focus/restore, quick close, and adjustable preview size), **Right-Click Context Menu** (per-icon actions & Dock controls), **Direct Drag & Drop Icon Reordering** with drop insertion indicators, and **External Shortcut Drag & Drop** (drop `.exe`, `.lnk`, `.bat`, `.cmd`, `.ps1`, or `.url` directly onto the Dock to auto-pin at the drop slot) — paired with a thin anti-jitter status bar either **attached directly above the Dock**, **detached to a full-width top screen bar**, or enabled standalone in **Status Bar Only (Top of Screen)** mode without the Dock (native Windows AppBar `ABE_TOP` with automatic Work Area reservation). Shows live **System Monitor** (`CPU %`, `RAM %`, `Storage` HDD/SSD/NVMe used/total & `% free`, split `Download` & `Upload` speed), **Date & Time**, **Windows System Tray Overflow (`^`)** button next to Wi-Fi with divider (works even when the Taskbar is hidden), **System Quick Settings** (`Wi-Fi/LAN`, `Bluetooth`, `Sound` with master volume flyout slider & scroll-wheel control, `Battery %`), quick actions (`Win+A`, Full AppDock), and **Restart / Shutdown** buttons with confirmation popups cleanly separated by vertical dividers, plus a pinned **Launchpad** icon configurable to the left or right end of the Dock. Customize every detail live from the dedicated **Dock** page in Full Mode — icon size, dock padding/width, status bar & label font sizes, corner radius, opacity, auto-hide & reveal delay, hover preview size, optional **Hide Windows Taskbar** (reclaims full bottom Work Area for maximized windows and auto-restores on exit + quick **Restore Taskbar** button), running indicators, and per-module visibility.
- **Windows Installed Apps Picker (100% Read-Only)**
  Browse installed Windows Desktop (Start Menu) and Microsoft Store / UWP (`shell:AppsFolder`) applications directly from the **Installed Apps** sidebar page — filter by name or type and click **Add** or **Pin to Dock** in one click with zero Registry writes.
- **Enterprise-Clean Portability & Self-Update**
  Per-folder single-instance named mutex, monitor-validated `data/window-state.json`, instant `ForceSmoothAnimations` / `ReducedMotion` toggles, collapsible Live Logs drawer, in-app GitHub Dark toast notifications (zero OS `MessageBox`), and SHA-256 verified **Update & Restart** via GitHub Releases without touching `data/`.

---

## Supported Capabilities

| Category | Included Features |
| :--- | :--- |
| **Onboarding Flows** | Universal Drag & Drop (files & folders), Batch Folder Auto-Scan (`MaxDepth` 1-4 + `FileSystemWatcher`), Single Folder Scan with Quick Picker, Manual Add/Edit Modal |
| **Target Formats** | `.exe`, `.lnk` (Shell Link target/args/workdir/icon resolver), `.bat`, `.cmd`, `.ps1` (`pwsh` / `powershell`), `.url` (INI URL & icon parser), and direct `https://` links |
| **Organization & Search** | Zero-lag ranked search (`Ctrl+K`, `AppSearchMatcher`: exact/prefix/word-boundary/CamelCase, multi-word, initials acronym, executable filename, tags & non-generic categories), Library filters (`All`, `Pinned`, `Recent`, `Missing`), Categories, Scan Sources, Grid & Compact List views, `Shift+Drag` & Up/Down reorder |
| **Desktop Dock & Launchpad** | Floating macOS-style Dock (`DockWindow`) with 60fps slide/fade animations, configurable Auto-Hide Reveal Delay (`0–1000 ms`), Live Window Hover Highlight Preview (`DockPreviewWindow`, single & multi-window), right-click context menu, direct drag & drop icon reorder & external shortcut drop, attached / top / **Status Bar Only** (`TopStatusBarWindow`, AppBar `ABE_TOP`) with live telemetry, System Tray overflow (`^`) & power actions, and 3-Tab Compact/Fullscreen **Launchpad** |
| **Launch & System Integration** | One-click Launch & double-click launch, *Run as Administrator* (UAC), *Open Containing Folder*, `Normal`/`Minimized`/`Hidden` window modes, read-only Windows Installed Apps picker (Start Menu & Store UWP), System Tray with Pinned Apps menu, customizable Win32 Global Hotkey |
| **Portability & Reliability** | 100% portable `data/` directory, relative path auto-storage, O(1) RAM icon cache, single-instance named mutex, monitor-checked `window-state.json`, `ForceSmoothAnimations` override, secret-redacted Live Logs, SHA-256 verified **Update & Restart** |

---

## Portable Setup & Directory Layout

Download either the standalone `AppDock.exe` or the portable `AppDock-v1.0.1-win-x64-portable.zip` archive from the [Releases](https://github.com/aozora-kenzu/AppDock/releases) page (verify integrity via `.sha256`) and place `AppDock.exe` in any writable folder (e.g., `D:\Tools\AppDock\`).

All catalogs, scan sources, icon caches, settings, window state, and logs stay strictly inside `data/` next to `AppDock.exe` — zero installer, zero Registry, zero `%AppData%`:

```text
AppDock/
├── AppDock.exe
└── data/
    ├── apps.json              # Application catalog, pins, tags, launch counters & custom order
    ├── sources.json           # Registered Batch & Single folder scan sources
    ├── settings.json          # Hotkey, tray behavior, relative paths, ignore patterns & animations
    ├── window-state.json      # Persisted window position, size & Maximized state
    ├── icons-cache/           # Cached PNG icons extracted from .exe / .lnk / custom icons
    ├── updates/               # Temporary staging folder for SHA-256 verified self-updates
    └── logs/                  # Daily secret-redacted diagnostic logs
```

---

## Build, Test & Publish from Source

### Prerequisites
- [Windows 10 (1903+) / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### One-Command Portable Build
```bat
build.bat --no-pause
```

This runs `dotnet test`, publishes a self-contained single-file `win-x64` binary to `dist\win-x64\AppDock.exe`, and generates `dist\win-x64\AppDock.exe.sha256`.

---

## Solution Architecture

```text
AppDock/
├── AppDock.slnx
├── build.bat
├── scripts/
│   ├── generate-icon.ps1      # Programmatic GitHub Dark appicon.png + multi-size icon.ico
│   └── publish.ps1            # Unit tests + single-file publish + SHA-256 generator
├── src/
│   ├── AppDock.Core/          # Models, FolderScannerService, ShortcutResolverService, AppCatalogService,
│   │                          # AppSearchMatcher, ProcessLauncherService, SourceWatcherService,
│   │                          # PortableStorageService, HotkeyParser, SingleInstanceGuard, GitHubUpdateService, LogService
│   └── AppDock.App/           # Avalonia UI 12 shell, Zed.dev GitHub Dark theme, DockWindow, TopStatusBarWindow,
│                              # DockPreviewWindow, Launchpad (MiniDockWindow), InstalledAppsScannerService,
│                              # RunningWindowService, TaskbarVisibilityService, IconExtractionService, GlobalHotkeyService & Modals
└── tests/
    └── AppDock.Core.Tests/    # xUnit test suite for scanner, catalog, hotkey, storage, mutex & updater
```

---

## Support & Links

- **Developer:** Aozora Kenzu
- **Organization:** AKZ Team
- **Email:** [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [https://github.com/aozora-kenzu/AppDock](https://github.com/aozora-kenzu/AppDock)

---

## License

MIT License — Copyright &copy; 2026 Aozora Kenzu / AKZ Team. See [LICENSE](LICENSE) for details.
