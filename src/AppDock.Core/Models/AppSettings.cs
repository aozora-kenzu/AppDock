namespace AppDock.Core.Models;

public enum AppViewMode
{
    Grid,
    List
}

public enum HotkeyLaunchTarget
{
    MiniLauncher,
    FullWindow
}

// Pengaturan persisten AppDock yang disimpan ke data/settings.json
public sealed class AppSettings
{
    public AppViewMode ViewMode { get; set; } = AppViewMode.Grid;
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;
    public bool ForceSmoothAnimations { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    public bool HideOnLaunch { get; set; }
    public bool GlobalHotkeyEnabled { get; set; } = true;
    public string GlobalHotkeyGesture { get; set; } = "Alt+Space";
    public HotkeyLaunchTarget GlobalHotkeyTarget { get; set; } = HotkeyLaunchTarget.MiniLauncher;
    public bool PreferRelativePaths { get; set; } = true;
    public bool ShowLiveLogs { get; set; }
    public bool SidebarCollapsed { get; set; }
    public bool RescanSourcesOnStartup { get; set; } = true;
    public List<string> CustomIgnorePatterns { get; set; } = [];
    public DockSettings Dock { get; set; } = new();
    public LaunchpadSettings Launchpad { get; set; } = new();
}
