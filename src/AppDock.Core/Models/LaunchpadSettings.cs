namespace AppDock.Core.Models;

public enum LaunchpadDisplayMode
{
    Compact,
    Fullscreen
}

public enum LaunchpadTab
{
    StartMenu,
    PinnedApps,
    AllApplications
}

// Pengaturan lengkap untuk Launchpad (mode Compact Popup atau Fullscreen gaya macOS Launchpad + 3 Tab)
public sealed class LaunchpadSettings
{
    public LaunchpadDisplayMode DisplayMode { get; set; } = LaunchpadDisplayMode.Compact;
    public LaunchpadTab DefaultTab { get; set; } = LaunchpadTab.StartMenu;

    // Ukuran ikon, tile, teks & jarak
    public int IconSize { get; set; } = 44;                     // 28 - 96 px
    public int TileWidth { get; set; } = 108;                   // 84 - 172 px
    public int TileHeight { get; set; } = 106;                  // 84 - 172 px
    public double LabelFontSize { get; set; } = 11.0;           // 9 - 18 px
    public int TileSpacing { get; set; } = 10;                  // 4 - 28 px

    // Dimensi jendela Compact & layout Fullscreen
    public int PopupWidth { get; set; } = 680;                  // 520 - 1200 px
    public int PopupHeight { get; set; } = 520;                 // 400 - 860 px
    public int FullscreenContentWidthPercent { get; set; } = 80; // 50 - 96 %
    public int CornerRadius { get; set; } = 10;                 // 4 - 24 px
    public int BackgroundOpacityPercent { get; set; } = 94;     // 60 - 100 %

    // Visibilitas & perilaku
    public bool ShowAppLabels { get; set; } = true;
    public bool ShowPinBadges { get; set; } = true;
    public bool CloseOnLaunch { get; set; } = true;
    public bool CloseOnBackdropClick { get; set; } = true;

    public void ClampValues()
    {
        IconSize = Math.Clamp(IconSize, 28, 96);
        TileWidth = Math.Clamp(TileWidth, 84, 172);
        TileHeight = Math.Clamp(TileHeight, 84, 172);
        LabelFontSize = Math.Clamp(Math.Round(LabelFontSize, 1), 9.0, 18.0);
        TileSpacing = Math.Clamp(TileSpacing, 4, 28);
        PopupWidth = Math.Clamp(PopupWidth, 520, 1200);
        PopupHeight = Math.Clamp(PopupHeight, 400, 860);
        FullscreenContentWidthPercent = Math.Clamp(FullscreenContentWidthPercent, 50, 96);
        CornerRadius = Math.Clamp(CornerRadius, 4, 24);
        BackgroundOpacityPercent = Math.Clamp(BackgroundOpacityPercent, 60, 100);
    }

    public static LaunchpadSettings CreateDefaults() => new();
}
