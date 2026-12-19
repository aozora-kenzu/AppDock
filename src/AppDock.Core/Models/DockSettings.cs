namespace AppDock.Core.Models;

public enum DockContentMode
{
    AllApps,
    PinnedOnly
}

public enum DockMiniLauncherPosition
{
    Left,
    Right
}

public enum DockStatusBarPosition
{
    AttachedToDock,
    TopOfScreen
}

// Pengaturan lengkap untuk macOS-style Dock dan Thin Status Bar yang menempel di atasnya
public sealed class DockSettings
{
    // Mode & perilaku Dock
    public bool Enabled { get; set; }
    public bool StatusBarOnly { get; set; }                 // Aktifkan Top Status Bar saja tanpa Dock (hanya di atas layar)
    public bool AutoHide { get; set; }
    public int AutoHideRevealDelayMs { get; set; } = 0;     // 0 (Instant) - 1000 ms
    public bool AlwaysOnTop { get; set; } = true;
    public bool HideWindowsTaskbar { get; set; }
    public DockContentMode ContentMode { get; set; } = DockContentMode.AllApps;
    public bool ShowAppLabels { get; set; }
    public bool ShowRunningIndicator { get; set; } = true;
    public bool HoverZoomEffect { get; set; } = true;
    public bool ShowWindowHoverPreview { get; set; } = true;
    public int WindowPreviewWidth { get; set; } = 240;      // 160 - 420 px

    // Ukuran Dock, Ikon, Font & Tampilan
    public int IconSize { get; set; } = 36;                 // 24 - 64 px
    public int DockPadding { get; set; } = 10;              // 4 - 20 px
    public int IconSpacing { get; set; } = 8;               // 2 - 20 px
    public int MaxWidthPercent { get; set; } = 88;          // 45 - 98 %
    public int StatusBarHeight { get; set; } = 28;          // 22 - 40 px
    public double StatusBarFontSize { get; set; } = 11.0;   // 9 - 16 px
    public double DockLabelFontSize { get; set; } = 10.0;   // 8 - 14 px
    public int CornerRadius { get; set; } = 12;             // 4 - 24 px
    public int BottomMargin { get; set; } = 10;             // 0 - 48 px
    public int BackgroundOpacityPercent { get; set; } = 94; // 65 - 100 %

    // Attached Thin Status Bar (menempel di atas Dock atau terpisah di atas layar ala macOS/Ubuntu)
    public bool ShowStatusBar { get; set; } = true;
    public DockStatusBarPosition StatusBarPosition { get; set; } = DockStatusBarPosition.AttachedToDock;
    public bool ShowSectionDividers { get; set; } = true;

    // Date & Time
    public bool ShowDateTime { get; set; } = true;
    public bool ShowDate { get; set; } = true;
    public bool ShowSeconds { get; set; }
    public bool Use24HourClock { get; set; } = true;

    // System Monitor
    public bool ShowCpuMonitor { get; set; } = true;
    public bool ShowRamMonitor { get; set; } = true;
    public bool ShowStorageMonitor { get; set; } = true;
    public bool ShowNetMonitor { get; set; } = true;

    // System Quick Settings & Actions langsung di Status Bar
    public bool ShowSystemTrayButton { get; set; } = true;
    public bool ShowWifiStatus { get; set; } = true;
    public bool ShowBluetoothStatus { get; set; } = true;
    public bool ShowSoundStatus { get; set; } = true;
    public bool ShowBatteryStatus { get; set; } = true;
    public bool ShowQuickSettingsButton { get; set; } = true;
    public bool ShowAppDockShortcuts { get; set; } = true;
    public bool ShowPowerActions { get; set; } = true;
    public bool ShowMiniLauncherInDock { get; set; } = true;
    public DockMiniLauncherPosition MiniLauncherPosition { get; set; } = DockMiniLauncherPosition.Right;

    public void ClampValues()
    {
        if (StatusBarOnly)
        {
            Enabled = false;
            ShowStatusBar = true;
            StatusBarPosition = DockStatusBarPosition.TopOfScreen;
        }

        AutoHideRevealDelayMs = Math.Clamp(AutoHideRevealDelayMs, 0, 1000);
        WindowPreviewWidth = Math.Clamp(WindowPreviewWidth, 160, 420);
        IconSize = Math.Clamp(IconSize, 24, 64);
        DockPadding = Math.Clamp(DockPadding, 4, 20);
        IconSpacing = Math.Clamp(IconSpacing, 2, 20);
        MaxWidthPercent = Math.Clamp(MaxWidthPercent, 45, 98);
        StatusBarHeight = Math.Clamp(StatusBarHeight, 22, 40);
        StatusBarFontSize = Math.Clamp(Math.Round(StatusBarFontSize, 1), 9.0, 16.0);
        DockLabelFontSize = Math.Clamp(Math.Round(DockLabelFontSize, 1), 8.0, 14.0);
        CornerRadius = Math.Clamp(CornerRadius, 4, 24);
        BottomMargin = Math.Clamp(BottomMargin, 0, 48);
        BackgroundOpacityPercent = Math.Clamp(BackgroundOpacityPercent, 65, 100);
    }

    public static DockSettings CreateDefaults(
        bool preserveEnabled = false,
        bool currentEnabled = false,
        bool preserveStatusBarOnly = false,
        bool currentStatusBarOnly = false)
    {
        var defaults = new DockSettings
        {
            Enabled = preserveEnabled && currentEnabled,
            StatusBarOnly = preserveStatusBarOnly && currentStatusBarOnly
        };
        defaults.ClampValues();
        return defaults;
    }
}
