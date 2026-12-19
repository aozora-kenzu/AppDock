using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using AppDock.Core.Models;

namespace AppDock.App.Converters;

public static class UiConverters
{
    public static readonly IValueConverter LogLevelToBrush = new FuncValueConverter<AppLogLevel, IBrush>(level =>
        level switch
        {
            AppLogLevel.Success => SolidColorBrush.Parse("#3fb950"),
            AppLogLevel.Warning => SolidColorBrush.Parse("#e3b341"),
            AppLogLevel.Error => SolidColorBrush.Parse("#f85149"),
            _ => SolidColorBrush.Parse("#58a6ff")
        });

    public static readonly IValueConverter PinToBrush = new FuncValueConverter<bool, IBrush>(isPinned =>
        isPinned ? SolidColorBrush.Parse("#e3b341") : SolidColorBrush.Parse("#7d8590"));

    public static readonly IValueConverter TargetKindToLabel = new FuncValueConverter<LaunchTargetKind, string>(kind =>
        kind switch
        {
            LaunchTargetKind.Executable => "EXE",
            LaunchTargetKind.Shortcut => "LNK",
            LaunchTargetKind.BatchScript => "BAT",
            LaunchTargetKind.PowerShellScript => "PS1",
            LaunchTargetKind.InternetShortcut => "URL",
            _ => "APP"
        });

    public static readonly IValueConverter TargetKindToBrush = new FuncValueConverter<LaunchTargetKind, IBrush>(kind =>
        kind switch
        {
            LaunchTargetKind.Executable => SolidColorBrush.Parse("#58a6ff"),
            LaunchTargetKind.Shortcut => SolidColorBrush.Parse("#bc8cff"),
            LaunchTargetKind.BatchScript => SolidColorBrush.Parse("#d29922"),
            LaunchTargetKind.PowerShellScript => SolidColorBrush.Parse("#3fb950"),
            LaunchTargetKind.InternetShortcut => SolidColorBrush.Parse("#e3b341"),
            _ => SolidColorBrush.Parse("#8b949e")
        });

    public static readonly IValueConverter SourceModeToLabel = new FuncValueConverter<ScanSourceMode, string>(mode =>
        mode == ScanSourceMode.BatchFolder ? "BATCH" : "SINGLE");

    public static readonly IValueConverter SourceModeToBrush = new FuncValueConverter<ScanSourceMode, IBrush>(mode =>
        mode == ScanSourceMode.BatchFolder ? SolidColorBrush.Parse("#58a6ff") : SolidColorBrush.Parse("#bc8cff"));

    public static readonly IValueConverter StringNotEmpty = new FuncValueConverter<string?, bool>(s =>
        !string.IsNullOrWhiteSpace(s));

    public static readonly IValueConverter HotkeyTargetToLabel = new FuncValueConverter<HotkeyLaunchTarget, string>(target =>
        target == HotkeyLaunchTarget.MiniLauncher
            ? "Launchpad (1-click grid)"
            : "Full Window");

    public static readonly IValueConverter DockContentModeToLabel = new FuncValueConverter<DockContentMode, string>(mode =>
        mode == DockContentMode.PinnedOnly
            ? "Pinned Apps Only"
            : "All Applications");

    public static readonly IValueConverter DockMiniLauncherPositionToLabel = new FuncValueConverter<DockMiniLauncherPosition, string>(pos =>
        pos == DockMiniLauncherPosition.Left
            ? "Left"
            : "Right (Default)");

    public static readonly IValueConverter DockStatusBarPositionToLabel = new FuncValueConverter<DockStatusBarPosition, string>(pos =>
        pos == DockStatusBarPosition.TopOfScreen
            ? "Top of Screen (macOS / Ubuntu)"
            : "Attached to Dock (Default)");

    public static readonly IValueConverter LaunchpadDisplayModeToLabel = new FuncValueConverter<LaunchpadDisplayMode, string>(mode =>
        mode == LaunchpadDisplayMode.Fullscreen
            ? "Fullscreen (macOS Launchpad)"
            : "Compact Popup (Default)");

    public static readonly IValueConverter LaunchpadTabToLabel = new FuncValueConverter<LaunchpadTab, string>(tab =>
        tab switch
        {
            LaunchpadTab.StartMenu => "Tab 1 — Start Menu (Installed Apps)",
            LaunchpadTab.PinnedApps => "Tab 2 — Pinned Apps",
            _ => "Tab 3 — All Applications"
        });
}
