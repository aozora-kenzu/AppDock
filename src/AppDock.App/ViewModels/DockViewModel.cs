using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AppDock.App.Services;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.ViewModels;

// ViewModel khusus untuk macOS-style Dock, Attached Thin Status Bar, dan halaman pengaturan Dock di Full Mode
public sealed partial class DockViewModel : ObservableObject, IDisposable
{
    private readonly AppCatalogService _catalog;
    private readonly IconExtractionService _iconService;
    private readonly SystemStatusService _statusService;
    private readonly TaskbarVisibilityService _taskbarService;
    private readonly Action<AppEntry> _launchEntry;
    private readonly Action<AppEntry> _launchEntryAsAdmin;
    private readonly Action<AppEntry> _openContainingFolder;
    private readonly Action<AppEntry> _editEntry;
    private readonly Action<AppEntry> _togglePinEntry;
    private readonly Action<AppEntry> _removeEntry;
    private readonly Action _openMiniLauncher;
    private readonly Action _openFullAppDock;
    private readonly Action _openDockSettings;
    private readonly Action _openLaunchpadSettings;
    private readonly Action _notifyCatalogChanged;
    private readonly Action<string, string, AppLogLevel> _showToast;

    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly DispatcherTimer _saveDebounceTimer;

    private bool _suppressUpdates;
    private bool _suppressVolumeWrite;
    private bool _isPollingTelemetry;
    private bool _disposed;

    public event Action? DockVisibilityOrLayoutChanged;

    public ObservableCollection<AppCardViewModel> DockApps { get; } = [];
    public IReadOnlyList<DockContentMode> ContentModes { get; } = [DockContentMode.AllApps, DockContentMode.PinnedOnly];
    public IReadOnlyList<DockMiniLauncherPosition> MiniLauncherPositions { get; } = [DockMiniLauncherPosition.Left, DockMiniLauncherPosition.Right];
    public IReadOnlyList<DockStatusBarPosition> StatusBarPositions { get; } = [DockStatusBarPosition.AttachedToDock, DockStatusBarPosition.TopOfScreen];

    // ==================== PENGATURAN DOCK (PERSISTEN KE data/settings.json) ====================
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _statusBarOnly;
    [ObservableProperty] private bool _autoHide;
    [ObservableProperty] private int _autoHideRevealDelayMs = 0;
    [ObservableProperty] private bool _alwaysOnTop = true;
    [ObservableProperty] private bool _hideWindowsTaskbar;
    [ObservableProperty] private DockContentMode _contentMode = DockContentMode.AllApps;
    [ObservableProperty] private bool _showAppLabels;
    [ObservableProperty] private bool _showRunningIndicator = true;
    [ObservableProperty] private bool _hoverZoomEffect = true;
    [ObservableProperty] private bool _showWindowHoverPreview = true;
    [ObservableProperty] private int _windowPreviewWidth = 240;

    [ObservableProperty] private int _iconSize = 36;
    [ObservableProperty] private int _dockPadding = 10;
    [ObservableProperty] private int _iconSpacing = 8;
    [ObservableProperty] private int _maxWidthPercent = 88;
    [ObservableProperty] private int _statusBarHeight = 28;
    [ObservableProperty] private double _statusBarFontSize = 11.0;
    [ObservableProperty] private double _dockLabelFontSize = 10.0;
    [ObservableProperty] private int _cornerRadius = 12;
    [ObservableProperty] private int _bottomMargin = 10;
    [ObservableProperty] private int _backgroundOpacityPercent = 94;

    [ObservableProperty] private bool _showStatusBar = true;
    [ObservableProperty] private DockStatusBarPosition _statusBarPosition = DockStatusBarPosition.AttachedToDock;
    [ObservableProperty] private bool _showSectionDividers = true;
    [ObservableProperty] private bool _showDateTime = true;
    [ObservableProperty] private bool _showDate = true;
    [ObservableProperty] private bool _showSeconds;
    [ObservableProperty] private bool _use24HourClock = true;
    [ObservableProperty] private bool _showCpuMonitor = true;
    [ObservableProperty] private bool _showRamMonitor = true;
    [ObservableProperty] private bool _showStorageMonitor = true;
    [ObservableProperty] private bool _showNetMonitor = true;
    [ObservableProperty] private bool _showSystemTrayButton = true;
    [ObservableProperty] private bool _showWifiStatus = true;
    [ObservableProperty] private bool _showBluetoothStatus = true;
    [ObservableProperty] private bool _showSoundStatus = true;
    [ObservableProperty] private bool _showBatteryStatus = true;
    [ObservableProperty] private bool _showQuickSettingsButton = true;
    [ObservableProperty] private bool _showAppDockShortcuts = true;
    [ObservableProperty] private bool _showPowerActions = true;
    [ObservableProperty] private bool _showMiniLauncherInDock = true;
    [ObservableProperty] private DockMiniLauncherPosition _miniLauncherPosition = DockMiniLauncherPosition.Right;

    // State drag-and-drop eksternal di atas Dock
    [ObservableProperty] private bool _isExternalFileDragOver;

    // ==================== TELEMETRI LIVE STATUS BAR ====================
    [ObservableProperty] private string _dateTimeText = string.Empty;
    [ObservableProperty] private string _fullDateTooltip = string.Empty;

    [ObservableProperty] private string _cpuText = "CPU 0%";
    [ObservableProperty] private IBrush _cpuBrush = SolidColorBrush.Parse("#3fb950");

    [ObservableProperty] private string _ramText = "RAM 0%";
    [ObservableProperty] private string _ramTooltip = "Memory Usage";
    [ObservableProperty] private IBrush _ramBrush = SolidColorBrush.Parse("#58a6ff");

    [ObservableProperty] private bool _hasStorage;
    [ObservableProperty] private string _storageText = "0/0 GB (0% free)";
    [ObservableProperty] private string _storageTooltip = "Fixed Drives Storage Status";
    [ObservableProperty] private IBrush _storageBrush = SolidColorBrush.Parse("#3fb950");

    [ObservableProperty] private string _netDownText = "↓0 B/s";
    [ObservableProperty] private string _netUpText = "↑0 B/s";
    [ObservableProperty] private string _netTooltip = "Network Throughput";

    [ObservableProperty] private string _wifiIconName = "wifi";
    [ObservableProperty] private string _wifiText = "Wi-Fi";
    [ObservableProperty] private string _wifiTooltip = "Network Status (Click to open Network Settings)";
    [ObservableProperty] private IBrush _wifiBrush = SolidColorBrush.Parse("#58a6ff");

    [ObservableProperty] private string _bluetoothIconName = "bluetooth";
    [ObservableProperty] private string _bluetoothText = "BT";
    [ObservableProperty] private string _bluetoothTooltip = "Bluetooth Status (Click to open Bluetooth Settings)";
    [ObservableProperty] private IBrush _bluetoothBrush = SolidColorBrush.Parse("#8b949e");

    [ObservableProperty] private bool _hasAudioEndpoint = true;
    [ObservableProperty] private int _volumePercent = 50;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private string _volumeIconName = "volume-high";
    [ObservableProperty] private string _volumeText = "50%";
    [ObservableProperty] private IBrush _volumeBrush = SolidColorBrush.Parse("#e6edf3");

    [ObservableProperty] private bool _hasBattery;
    [ObservableProperty] private string _batteryIconName = "battery-full";
    [ObservableProperty] private string _batteryText = "100%";
    [ObservableProperty] private string _batteryTooltip = "Battery Status";
    [ObservableProperty] private IBrush _batteryBrush = SolidColorBrush.Parse("#3fb950");

    // ==================== COMPUTED LAYOUT & STYLING PROPERTIES ====================
    public bool HasDockApps => DockApps.Count > 0;
    public bool ShowEmptyDockHint => DockApps.Count == 0;
    public bool ShowDockWindow => Enabled && !StatusBarOnly;
    public bool IsAnyDesktopBarActive => Enabled || StatusBarOnly;
    public string DockStatusBadgeText => Enabled ? "ON" : (StatusBarOnly ? "TOP BAR" : "OFF");
    public IBrush DockStatusBadgeBrush => Enabled
        ? SolidColorBrush.Parse("#3fb950")
        : StatusBarOnly
            ? SolidColorBrush.Parse("#58a6ff")
            : SolidColorBrush.Parse("#7d8590");

    public double FallbackIconSize => Math.Round(IconSize * 0.70, 1);
    public string AutoHideRevealDelayText => AutoHideRevealDelayMs <= 0 ? "Instant (0 ms)" : $"{AutoHideRevealDelayMs} ms";
    public int WindowPreviewHeight => (int)Math.Round(WindowPreviewWidth * 0.60);
    public string WindowPreviewSizeText => $"{WindowPreviewWidth} × {WindowPreviewHeight} px";
    public double DockTileMinWidth => Math.Max(IconSize + 14, ShowAppLabels ? 58 : IconSize + 14);
    public double DockTileTextMaxWidth => Math.Max(IconSize + 20, 62);
    public double StatusBarIconSize => Math.Clamp(Math.Round(StatusBarFontSize + 1.5, 1), 11.0, 16.0);
    public double DividerHeight => Math.Clamp(StatusBarHeight * 0.48, 10.0, 18.0);
    public double DockDividerHeight => Math.Clamp(IconSize * 0.72, 20.0, 44.0);
    public int DockZoomTopHeadroom => HoverZoomEffect
        ? Math.Max(DockPadding + 4, (int)Math.Ceiling((IconSize + (ShowAppLabels ? 24 : 16)) * 0.14) + 10)
        : Math.Max(4, DockPadding);
    public Thickness DockContentPadding => new(DockPadding, 0, DockPadding, Math.Max(4, DockPadding - 2));
    public Thickness DockItemsMargin => new(6, DockZoomTopHeadroom, 6, 4);
    // Margin dipasang langsung pada tiap Button.dock-app-tile agar ContentPresenter / ItemsControl punya headroom di dalam bounds-nya (anti-clipping!)
    public Thickness DockTileItemMargin => new(0, DockZoomTopHeadroom, 0, 4);
    public Thickness DockMiniLauncherLeftMargin => new(4, DockZoomTopHeadroom, 0, 4);
    public Thickness DockMiniLauncherRightMargin => new(0, DockZoomTopHeadroom, 4, 4);
    public Thickness DockDividerMargin => new(6, DockZoomTopHeadroom, 6, 4);
    public Thickness StatusBarPadding => new(Math.Max(10, DockPadding), 0, Math.Max(10, DockPadding), 0);
    public CornerRadius DockCornerRadius => new(CornerRadius);
    public CornerRadius StatusBarCornerRadius => new(CornerRadius, CornerRadius, 0, 0);
    public bool ShowMiniLauncherOnLeft => ShowMiniLauncherInDock && MiniLauncherPosition == DockMiniLauncherPosition.Left;
    public bool ShowMiniLauncherOnRight => ShowMiniLauncherInDock && MiniLauncherPosition == DockMiniLauncherPosition.Right;
    public bool ShowMiniLauncherLeftDivider => ShowMiniLauncherOnLeft && HasDockApps;
    public bool ShowMiniLauncherRightDivider => ShowMiniLauncherOnRight && HasDockApps;

    // Penempatan Status Bar: menempel di Dock bawah vs terpisah di atas layar (atau Status Bar Only khusus atas layar)
    public bool ShowAttachedStatusBar => Enabled && !StatusBarOnly && ShowStatusBar && StatusBarPosition == DockStatusBarPosition.AttachedToDock;
    public bool ShowTopScreenStatusBar => (StatusBarOnly && ShowStatusBar) || (Enabled && ShowStatusBar && StatusBarPosition == DockStatusBarPosition.TopOfScreen);
    public bool CanChangeStatusBarPosition => ShowStatusBar && !StatusBarOnly;
    public string StatusBarPositionHint => StatusBarOnly
        ? "Locked to Top of Screen in Status Bar Only mode (Desktop Dock is off)."
        : "Attach above the Dock capsule or detach to a full-width top screen bar.";
    public string TopBarSwitchModeMenuHeader => StatusBarOnly ? "Switch to Dock + Status Bar" : "Switch to Status Bar Only";
    public string HideTopBarMenuHeader => StatusBarOnly ? "Disable Top Status Bar" : "Hide Top Status Bar";
    public PlacementMode StatusBarFlyoutPlacement => (StatusBarOnly || StatusBarPosition == DockStatusBarPosition.TopOfScreen)
        ? PlacementMode.Bottom
        : PlacementMode.Top;

    // Lebar tetap proporsional font monospace Ioskeley agar angka dinamis (CPU/RAM/Net/Vol/Bat/Clock) tidak menyebabkan Status Bar bergeser (anti-jitter)
    public double CpuTextWidth => Math.Ceiling(StatusBarFontSize * 5.2);
    public double RamTextWidth => Math.Ceiling(StatusBarFontSize * 5.2);
    public double NetSpeedTextWidth => Math.Ceiling(StatusBarFontSize * 7.2);
    public double VolumeTextWidth => Math.Ceiling(StatusBarFontSize * 2.9);
    public double BatteryTextWidth => Math.Ceiling(StatusBarFontSize * 2.9);
    public double StorageTextMinWidth => Math.Ceiling(StatusBarFontSize * 12.0);
    public double DateTimeTextMinWidth => Math.Ceiling(StatusBarFontSize * (ShowDate ? (ShowSeconds ? 16.2 : 14.0) : (ShowSeconds ? 7.2 : 5.0)));

    public IBrush DockSurfaceBrush
    {
        get
        {
            var alpha = (byte)Math.Clamp(Math.Round(BackgroundOpacityPercent * 2.55), 165, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, 0x0d, 0x11, 0x17));
        }
    }

    public IBrush StatusBarSurfaceBrush
    {
        get
        {
            var alpha = (byte)Math.Clamp(Math.Round(Math.Min(100, BackgroundOpacityPercent + 3) * 2.55), 180, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, 0x16, 0x1b, 0x22));
        }
    }

    // Visibilitas section & garis pemisah otomatis agar tidak pernah ada divider yatim
    public bool ShowBatteryItem => ShowBatteryStatus && HasBattery;
    public bool ShowSoundItem => ShowSoundStatus && HasAudioEndpoint;
    public bool ShowStorageItem => ShowStorageMonitor && HasStorage;
    public bool HasSystemMonitorSection => ShowCpuMonitor || ShowRamMonitor || ShowStorageItem || ShowNetMonitor;
    public bool HasDateTimeSection => ShowDateTime;
    public bool HasQuickSettingsSection => ShowWifiStatus || ShowBluetoothStatus || ShowSoundItem || ShowBatteryItem;
    public bool HasTrayOrQuickSettingsSection => ShowSystemTrayButton || HasQuickSettingsSection;
    public bool HasQuickActionsSection => ShowQuickSettingsButton || ShowAppDockShortcuts;
    public bool HasPowerSection => ShowPowerActions;

    public bool ShowDividerAfterMonitor => ShowSectionDividers && HasSystemMonitorSection &&
                                           (HasDateTimeSection || HasTrayOrQuickSettingsSection || HasQuickActionsSection || HasPowerSection);
    public bool ShowDividerAfterDateTime => ShowSectionDividers && HasDateTimeSection &&
                                            (HasTrayOrQuickSettingsSection || HasQuickActionsSection || HasPowerSection);
    public bool ShowDividerAfterSystemTray => ShowSectionDividers && ShowSystemTrayButton && HasQuickSettingsSection;
    public bool ShowDividerAfterQuickSettings => ShowSectionDividers && HasTrayOrQuickSettingsSection &&
                                                 (HasQuickActionsSection || HasPowerSection);
    public bool ShowDividerAfterQuickActions => ShowSectionDividers && HasQuickActionsSection && HasPowerSection;

    public string AutoHideMenuHeader => AutoHide ? "Disable Auto-Hide Dock" : "Enable Auto-Hide Dock";
    public string HideTaskbarMenuHeader => HideWindowsTaskbar ? "Restore Windows Taskbar" : "Hide Windows Taskbar";

    public DockViewModel(
        AppCatalogService catalog,
        IconExtractionService iconService,
        SystemStatusService statusService,
        TaskbarVisibilityService taskbarService,
        Action<AppEntry> launchEntry,
        Action<AppEntry> launchEntryAsAdmin,
        Action<AppEntry> openContainingFolder,
        Action<AppEntry> editEntry,
        Action<AppEntry> togglePinEntry,
        Action<AppEntry> removeEntry,
        Action openMiniLauncher,
        Action openFullAppDock,
        Action openDockSettings,
        Action openLaunchpadSettings,
        Action notifyCatalogChanged,
        Action<string, string, AppLogLevel> showToast)
    {
        _catalog = catalog;
        _iconService = iconService;
        _statusService = statusService;
        _taskbarService = taskbarService;
        _launchEntry = launchEntry;
        _launchEntryAsAdmin = launchEntryAsAdmin;
        _openContainingFolder = openContainingFolder;
        _editEntry = editEntry;
        _togglePinEntry = togglePinEntry;
        _removeEntry = removeEntry;
        _openMiniLauncher = openMiniLauncher;
        _openFullAppDock = openFullAppDock;
        _openDockSettings = openDockSettings;
        _openLaunchpadSettings = openLaunchpadSettings;
        _notifyCatalogChanged = notifyCatalogChanged;
        _showToast = showToast;

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClockText();

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _telemetryTimer.Tick += (_, _) => _ = PollTelemetryAsync();

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            PersistSettingsNow();
        };

        LoadFromSettings();
    }

    public void LoadFromSettings()
    {
        var d = _catalog.Settings.Dock ?? new DockSettings();
        d.ClampValues();

        _suppressUpdates = true;
        try
        {
            Enabled = d.Enabled;
            StatusBarOnly = d.StatusBarOnly;
            AutoHide = d.AutoHide;
            AutoHideRevealDelayMs = d.AutoHideRevealDelayMs;
            AlwaysOnTop = d.AlwaysOnTop;
            HideWindowsTaskbar = d.HideWindowsTaskbar;
            ContentMode = d.ContentMode;
            ShowAppLabels = d.ShowAppLabels;
            ShowRunningIndicator = d.ShowRunningIndicator;
            HoverZoomEffect = d.HoverZoomEffect;
            ShowWindowHoverPreview = d.ShowWindowHoverPreview;
            WindowPreviewWidth = d.WindowPreviewWidth;

            IconSize = d.IconSize;
            DockPadding = d.DockPadding;
            IconSpacing = d.IconSpacing;
            MaxWidthPercent = d.MaxWidthPercent;
            StatusBarHeight = d.StatusBarHeight;
            StatusBarFontSize = d.StatusBarFontSize;
            DockLabelFontSize = d.DockLabelFontSize;
            CornerRadius = d.CornerRadius;
            BottomMargin = d.BottomMargin;
            BackgroundOpacityPercent = d.BackgroundOpacityPercent;

            ShowStatusBar = d.ShowStatusBar;
            StatusBarPosition = d.StatusBarPosition;
            ShowSectionDividers = d.ShowSectionDividers;
            ShowDateTime = d.ShowDateTime;
            ShowDate = d.ShowDate;
            ShowSeconds = d.ShowSeconds;
            Use24HourClock = d.Use24HourClock;
            ShowCpuMonitor = d.ShowCpuMonitor;
            ShowRamMonitor = d.ShowRamMonitor;
            ShowStorageMonitor = d.ShowStorageMonitor;
            ShowNetMonitor = d.ShowNetMonitor;
            ShowSystemTrayButton = d.ShowSystemTrayButton;
            ShowWifiStatus = d.ShowWifiStatus;
            ShowBluetoothStatus = d.ShowBluetoothStatus;
            ShowSoundStatus = d.ShowSoundStatus;
            ShowBatteryStatus = d.ShowBatteryStatus;
            ShowQuickSettingsButton = d.ShowQuickSettingsButton;
            ShowAppDockShortcuts = d.ShowAppDockShortcuts;
            ShowPowerActions = d.ShowPowerActions;
            ShowMiniLauncherInDock = d.ShowMiniLauncherInDock;
            MiniLauncherPosition = d.MiniLauncherPosition;
        }
        finally
        {
            _suppressUpdates = false;
        }

        UpdateClockText();
        NotifyAllComputedProperties();
        RefreshDockApps();
        SyncTimersWithEnabledState();
        SyncTaskbarVisibility();
    }

    public void RefreshDockApps()
    {
        var filter = ContentMode == DockContentMode.PinnedOnly ? "Pinned" : "All";
        var entries = _catalog.QueryApps(string.Empty, filter, null, null);
        var runningNames = Enabled && ShowRunningIndicator
            ? SystemStatusService.GetRunningProcessNames()
            : null;

        DockApps.Clear();
        foreach (var entry in entries)
        {
            var bmp = _iconService.LoadAppIcon(entry);
            var card = new AppCardViewModel(entry, bmp)
            {
                IsRunning = runningNames is not null && IsEntryRunning(entry, runningNames)
            };
            DockApps.Add(card);
        }

        OnPropertyChanged(nameof(HasDockApps));
        OnPropertyChanged(nameof(ShowEmptyDockHint));
        NotifyMiniLauncherPositionProperties();
        DockVisibilityOrLayoutChanged?.Invoke();
    }

    public void StepVolume(int deltaPercent)
    {
        if (_statusService.StepAudioVolume(deltaPercent))
        {
            _ = PollTelemetryAsync();
        }
    }

    // ==================== COMMANDS ====================

    [RelayCommand]
    private void ToggleDockEnabled()
    {
        if (Enabled)
        {
            Enabled = false;
        }
        else
        {
            Enabled = true;
        }
    }

    [RelayCommand]
    private void ToggleStatusBarOnly()
    {
        StatusBarOnly = !StatusBarOnly;
    }

    [RelayCommand]
    private void SwitchTopBarMode()
    {
        if (StatusBarOnly)
        {
            Enabled = true;
        }
        else
        {
            StatusBarOnly = true;
        }
    }

    [RelayCommand]
    private void HideTopBarFromContextMenu()
    {
        if (StatusBarOnly)
        {
            StatusBarOnly = false;
        }
        else
        {
            ShowStatusBar = false;
        }
    }

    [RelayCommand]
    private void LaunchDockApp(AppCardViewModel? card)
    {
        if (card is null) return;
        _launchEntry(card.Model);
    }

    [RelayCommand]
    private void LaunchDockAppAsAdmin(AppCardViewModel? card)
    {
        if (card is null) return;
        _launchEntryAsAdmin(card.Model);
    }

    [RelayCommand]
    private void OpenDockAppFolder(AppCardViewModel? card)
    {
        if (card is null) return;
        _openContainingFolder(card.Model);
    }

    [RelayCommand]
    private void TogglePinDockApp(AppCardViewModel? card)
    {
        if (card is null) return;
        _togglePinEntry(card.Model);
    }

    [RelayCommand]
    private void EditDockApp(AppCardViewModel? card)
    {
        if (card is null) return;
        _editEntry(card.Model);
    }

    [RelayCommand]
    private void RemoveDockApp(AppCardViewModel? card)
    {
        if (card is null) return;
        _removeEntry(card.Model);
    }

    [RelayCommand]
    private void CloseDockAppWindows(AppCardViewModel? card)
    {
        if (card is null) return;
        var windows = RunningWindowService.FindMatchingWindows(card.Model);
        foreach (var win in windows)
        {
            RunningWindowService.CloseWindow(win.Hwnd);
        }

        if (windows.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(350);
                await PollTelemetryAsync();
            });
        }
    }

    [RelayCommand]
    private void ToggleAutoHide() => AutoHide = !AutoHide;

    [RelayCommand]
    private void ToggleHideWindowsTaskbar() => HideWindowsTaskbar = !HideWindowsTaskbar;

    [RelayCommand]
    private void OpenDockSettingsPage() => _openDockSettings();

    [RelayCommand]
    private void OpenLaunchpadSettingsPage() => _openLaunchpadSettings();

    [RelayCommand]
    private void OpenWindowsSystemTray() => SystemStatusService.OpenWindowsSystemTrayOverflow(_taskbarService);

    public bool ReorderDockApps(string draggedId, string targetId, bool insertAfter)
    {
        if (!_catalog.ReorderApp(draggedId, targetId, insertAfter, syncPinnedWithTarget: true))
        {
            return false;
        }

        _notifyCatalogChanged();
        return true;
    }

    public int HandleExternalFilesDroppedOnDock(IReadOnlyList<string> paths, string? targetAppId, bool insertAfter)
    {
        if (paths.Count == 0) return 0;

        var addedEntries = new List<AppEntry>();
        var unsupported = 0;

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath))
            {
                unsupported++;
                continue;
            }

            if (!ShortcutResolverService.IsSupportedFile(rawPath))
            {
                unsupported++;
                continue;
            }

            var entry = _catalog.AddOrUpdateFromFile(rawPath, "General");
            if (entry is not null)
            {
                entry.IsPinned = true;
                addedEntries.Add(entry);
            }
        }

        if (addedEntries.Count > 0)
        {
            // Jika dijatuhkan di atas ikon tertentu, sisipkan tepat di sisi kiri/kanan ikon target tersebut
            if (!string.IsNullOrWhiteSpace(targetAppId))
            {
                var anchorId = targetAppId;
                var after = insertAfter;
                foreach (var entry in addedEntries)
                {
                    if (!string.Equals(entry.Id, anchorId, StringComparison.OrdinalIgnoreCase))
                    {
                        _catalog.ReorderApp(entry.Id, anchorId, after, syncPinnedWithTarget: false);
                        anchorId = entry.Id;
                        after = true;
                    }
                }
            }

            _catalog.SaveAll();
            _notifyCatalogChanged();
            _showToast(
                "Added to Dock",
                addedEntries.Count == 1
                    ? $"Pinned '{addedEntries[0].Name}' directly to Dock."
                    : $"Pinned {addedEntries.Count} application(s) directly to Dock.",
                AppLogLevel.Success);
            return addedEntries.Count;
        }

        if (unsupported > 0)
        {
            _showToast(
                "Unsupported Drop",
                "Drop .exe, .lnk, .bat, .cmd, .ps1, or .url files directly onto the Dock.",
                AppLogLevel.Warning);
        }

        return 0;
    }

    public void ClearAllDropIndicators()
    {
        foreach (var card in DockApps)
        {
            card.ShowDropIndicatorLeft = false;
            card.ShowDropIndicatorRight = false;
            card.IsDraggingInDock = false;
        }
        IsExternalFileDragOver = false;
    }

    [RelayCommand]
    private void ToggleMute()
    {
        if (_statusService.ToggleAudioMute())
        {
            _ = PollTelemetryAsync();
        }
    }

    [RelayCommand]
    private void OpenWifiSettings() => SystemStatusService.OpenSystemSettingsUri("ms-settings:network-wifi");

    [RelayCommand]
    private void OpenBluetoothSettings() => SystemStatusService.OpenSystemSettingsUri("ms-settings:bluetooth");

    [RelayCommand]
    private void OpenSoundSettings() => SystemStatusService.OpenSystemSettingsUri("ms-settings:sound");

    [RelayCommand]
    private void OpenBatterySettings() => SystemStatusService.OpenSystemSettingsUri("ms-settings:batterysaver");

    [RelayCommand]
    private void OpenStorageSettings() => SystemStatusService.OpenSystemSettingsUri("ms-settings:storagesense");

    [RelayCommand]
    private void OpenDateTimeSettings() => SystemStatusService.OpenSystemSettingsUri("ms-settings:dateandtime");

    [RelayCommand]
    private void OpenTaskManager()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "taskmgr.exe",
                UseShellExecute = true
            });
        }
        catch { }
    }

    [RelayCommand]
    private void OpenWindowsQuickSettings() => SystemStatusService.OpenWindowsQuickSettings();

    [RelayCommand]
    private void OpenMiniFromDock() => _openMiniLauncher();

    [RelayCommand]
    private void OpenFullFromDock() => _openFullAppDock();

    [RelayCommand]
    private void ResetDockDefaults()
    {
        var currentEnabled = Enabled;
        var currentStatusBarOnly = StatusBarOnly;
        _catalog.Settings.Dock = DockSettings.CreateDefaults(
            preserveEnabled: true,
            currentEnabled: currentEnabled,
            preserveStatusBarOnly: true,
            currentStatusBarOnly: currentStatusBarOnly);
        _catalog.SaveSettings();
        LoadFromSettings();
        DockVisibilityOrLayoutChanged?.Invoke();
        _showToast("Dock Reset", "Restored default Dock size, typography, and status bar modules.", AppLogLevel.Info);
    }

    [RelayCommand]
    private void RestoreWindowsTaskbar()
    {
        HideWindowsTaskbar = false;
        _taskbarService.RestoreTaskbarForce();
        PersistSettingsNow();
        SyncWorkspaceLayout();
        DockVisibilityOrLayoutChanged?.Invoke();
        _showToast("Taskbar Restored", "Windows Taskbar and work area restored.", AppLogLevel.Success);
    }

    [RelayCommand]
    private void ConfirmRestartSystem()
    {
        _taskbarService.RestoreIfHidden();
        SystemStatusService.ExecuteSystemRestart();
    }

    [RelayCommand]
    private void ConfirmShutdownSystem()
    {
        _taskbarService.RestoreIfHidden();
        SystemStatusService.ExecuteSystemShutdown();
    }

    public void NotifyWorkspaceChanged()
    {
        _taskbarService.ScheduleRefreshMaximizedWindows(180);
    }

    // ==================== CHANGE HOOKS (LIVE APPLY) ====================

    partial void OnEnabledChanged(bool value)
    {
        if (!_suppressUpdates && value && StatusBarOnly)
        {
            _suppressUpdates = true;
            StatusBarOnly = false;
            _suppressUpdates = false;
        }

        OnPropertyChanged(nameof(ShowDockWindow));
        OnPropertyChanged(nameof(IsAnyDesktopBarActive));
        OnPropertyChanged(nameof(DockStatusBadgeText));
        OnPropertyChanged(nameof(DockStatusBadgeBrush));
        NotifyStatusBarPlacementProperties();
        SyncTimersWithEnabledState();
        SyncWorkspaceLayout();
        OnSettingChanged(refreshApps: value);
    }

    partial void OnStatusBarOnlyChanged(bool value)
    {
        if (!_suppressUpdates && value)
        {
            _suppressUpdates = true;
            Enabled = false;
            ShowStatusBar = true;
            StatusBarPosition = DockStatusBarPosition.TopOfScreen;
            _suppressUpdates = false;
        }

        OnPropertyChanged(nameof(ShowDockWindow));
        OnPropertyChanged(nameof(IsAnyDesktopBarActive));
        OnPropertyChanged(nameof(DockStatusBadgeText));
        OnPropertyChanged(nameof(DockStatusBadgeBrush));
        NotifyStatusBarPlacementProperties();
        NotifyDividerProperties();
        SyncTimersWithEnabledState();
        SyncWorkspaceLayout();
        OnSettingChanged();
    }

    partial void OnAutoHideChanged(bool value)
    {
        OnPropertyChanged(nameof(AutoHideMenuHeader));
        OnSettingChanged();
    }

    partial void OnAutoHideRevealDelayMsChanged(int value)
    {
        OnPropertyChanged(nameof(AutoHideRevealDelayText));
        OnSettingChanged();
    }

    partial void OnAlwaysOnTopChanged(bool value) => OnSettingChanged();

    partial void OnHideWindowsTaskbarChanged(bool value)
    {
        OnPropertyChanged(nameof(HideTaskbarMenuHeader));
        SyncWorkspaceLayout();
        OnSettingChanged();
    }
    partial void OnContentModeChanged(DockContentMode value) => OnSettingChanged(refreshApps: true);

    partial void OnShowAppLabelsChanged(bool value)
    {
        OnPropertyChanged(nameof(DockTileMinWidth));
        NotifyZoomHeadroomProperties();
        OnSettingChanged();
    }

    partial void OnShowRunningIndicatorChanged(bool value) => OnSettingChanged(refreshApps: true);

    partial void OnHoverZoomEffectChanged(bool value)
    {
        NotifyZoomHeadroomProperties();
        OnSettingChanged();
    }

    partial void OnShowWindowHoverPreviewChanged(bool value) => OnSettingChanged();

    partial void OnWindowPreviewWidthChanged(int value)
    {
        OnPropertyChanged(nameof(WindowPreviewHeight));
        OnPropertyChanged(nameof(WindowPreviewSizeText));
        OnSettingChanged();
    }

    partial void OnIconSizeChanged(int value)
    {
        OnPropertyChanged(nameof(FallbackIconSize));
        OnPropertyChanged(nameof(DockTileMinWidth));
        OnPropertyChanged(nameof(DockTileTextMaxWidth));
        OnPropertyChanged(nameof(DockDividerHeight));
        NotifyZoomHeadroomProperties();
        OnSettingChanged();
    }

    partial void OnDockPaddingChanged(int value)
    {
        OnPropertyChanged(nameof(DockContentPadding));
        OnPropertyChanged(nameof(StatusBarPadding));
        NotifyZoomHeadroomProperties();
        OnSettingChanged();
    }

    partial void OnIconSpacingChanged(int value) => OnSettingChanged();
    partial void OnMaxWidthPercentChanged(int value) => OnSettingChanged();

    partial void OnStatusBarHeightChanged(int value)
    {
        OnPropertyChanged(nameof(DividerHeight));
        OnSettingChanged();
    }

    partial void OnStatusBarFontSizeChanged(double value)
    {
        OnPropertyChanged(nameof(StatusBarIconSize));
        NotifyAntiJitterWidthProperties();
        OnSettingChanged();
    }

    partial void OnDockLabelFontSizeChanged(double value) => OnSettingChanged();

    partial void OnCornerRadiusChanged(int value)
    {
        OnPropertyChanged(nameof(DockCornerRadius));
        OnPropertyChanged(nameof(StatusBarCornerRadius));
        OnSettingChanged();
    }

    partial void OnBottomMarginChanged(int value) => OnSettingChanged();

    partial void OnBackgroundOpacityPercentChanged(int value)
    {
        OnPropertyChanged(nameof(DockSurfaceBrush));
        OnPropertyChanged(nameof(StatusBarSurfaceBrush));
        OnSettingChanged();
    }

    partial void OnShowStatusBarChanged(bool value)
    {
        if (!_suppressUpdates && !value && StatusBarOnly)
        {
            _suppressUpdates = true;
            StatusBarOnly = false;
            _suppressUpdates = false;
            OnPropertyChanged(nameof(ShowDockWindow));
            OnPropertyChanged(nameof(IsAnyDesktopBarActive));
            OnPropertyChanged(nameof(DockStatusBadgeText));
            OnPropertyChanged(nameof(DockStatusBadgeBrush));
            SyncTimersWithEnabledState();
        }

        NotifyStatusBarPlacementProperties();
        SyncWorkspaceLayout();
        OnStatusModuleSettingChanged();
    }

    partial void OnStatusBarPositionChanged(DockStatusBarPosition value)
    {
        if (!_suppressUpdates && StatusBarOnly && value != DockStatusBarPosition.TopOfScreen)
        {
            _suppressUpdates = true;
            StatusBarPosition = DockStatusBarPosition.TopOfScreen;
            _suppressUpdates = false;
        }

        NotifyStatusBarPlacementProperties();
        SyncWorkspaceLayout();
        OnSettingChanged();
    }

    partial void OnShowSectionDividersChanged(bool value) => OnStatusModuleSettingChanged();

    partial void OnShowDateTimeChanged(bool value)
    {
        UpdateClockText();
        NotifyAntiJitterWidthProperties();
        OnStatusModuleSettingChanged();
    }

    partial void OnShowDateChanged(bool value)
    {
        UpdateClockText();
        NotifyAntiJitterWidthProperties();
        OnSettingChanged();
    }

    partial void OnShowSecondsChanged(bool value)
    {
        UpdateClockText();
        NotifyAntiJitterWidthProperties();
        OnSettingChanged();
    }

    partial void OnUse24HourClockChanged(bool value)
    {
        UpdateClockText();
        NotifyAntiJitterWidthProperties();
        OnSettingChanged();
    }

    partial void OnShowCpuMonitorChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowRamMonitorChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowStorageMonitorChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowNetMonitorChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowSystemTrayButtonChanged(bool value) => OnStatusModuleSettingChanged();
    partial void OnShowWifiStatusChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowBluetoothStatusChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowSoundStatusChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowBatteryStatusChanged(bool value) => OnStatusModuleSettingChanged(repoll: true);
    partial void OnShowQuickSettingsButtonChanged(bool value) => OnStatusModuleSettingChanged();
    partial void OnShowAppDockShortcutsChanged(bool value) => OnStatusModuleSettingChanged();
    partial void OnShowPowerActionsChanged(bool value) => OnStatusModuleSettingChanged();

    partial void OnShowMiniLauncherInDockChanged(bool value)
    {
        NotifyMiniLauncherPositionProperties();
        OnSettingChanged();
    }

    partial void OnMiniLauncherPositionChanged(DockMiniLauncherPosition value)
    {
        NotifyMiniLauncherPositionProperties();
        OnSettingChanged();
    }

    partial void OnVolumePercentChanged(int value)
    {
        if (_suppressVolumeWrite) return;
        _statusService.SetAudioVolumePercent(value);
        IsMuted = value == 0;
        UpdateVolumeVisuals(value, IsMuted);
    }

    private void OnStatusModuleSettingChanged(bool repoll = false)
    {
        NotifyDividerProperties();
        OnSettingChanged();
        if (repoll && IsAnyDesktopBarActive && ShowStatusBar)
        {
            _ = PollTelemetryAsync();
        }
    }

    private void OnSettingChanged(bool refreshApps = false)
    {
        if (_suppressUpdates) return;

        if (refreshApps)
        {
            RefreshDockApps();
        }
        else
        {
            DockVisibilityOrLayoutChanged?.Invoke();
        }

        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void PersistSettingsNow()
    {
        var d = _catalog.Settings.Dock ?? new DockSettings();
        d.Enabled = Enabled;
        d.StatusBarOnly = StatusBarOnly;
        d.AutoHide = AutoHide;
        d.AutoHideRevealDelayMs = AutoHideRevealDelayMs;
        d.AlwaysOnTop = AlwaysOnTop;
        d.HideWindowsTaskbar = HideWindowsTaskbar;
        d.ContentMode = ContentMode;
        d.ShowAppLabels = ShowAppLabels;
        d.ShowRunningIndicator = ShowRunningIndicator;
        d.HoverZoomEffect = HoverZoomEffect;
        d.ShowWindowHoverPreview = ShowWindowHoverPreview;
        d.WindowPreviewWidth = WindowPreviewWidth;

        d.IconSize = IconSize;
        d.DockPadding = DockPadding;
        d.IconSpacing = IconSpacing;
        d.MaxWidthPercent = MaxWidthPercent;
        d.StatusBarHeight = StatusBarHeight;
        d.StatusBarFontSize = StatusBarFontSize;
        d.DockLabelFontSize = DockLabelFontSize;
        d.CornerRadius = CornerRadius;
        d.BottomMargin = BottomMargin;
        d.BackgroundOpacityPercent = BackgroundOpacityPercent;

        d.ShowStatusBar = ShowStatusBar;
        d.StatusBarPosition = StatusBarPosition;
        d.ShowSectionDividers = ShowSectionDividers;
        d.ShowDateTime = ShowDateTime;
        d.ShowDate = ShowDate;
        d.ShowSeconds = ShowSeconds;
        d.Use24HourClock = Use24HourClock;
        d.ShowCpuMonitor = ShowCpuMonitor;
        d.ShowRamMonitor = ShowRamMonitor;
        d.ShowStorageMonitor = ShowStorageMonitor;
        d.ShowNetMonitor = ShowNetMonitor;
        d.ShowSystemTrayButton = ShowSystemTrayButton;
        d.ShowWifiStatus = ShowWifiStatus;
        d.ShowBluetoothStatus = ShowBluetoothStatus;
        d.ShowSoundStatus = ShowSoundStatus;
        d.ShowBatteryStatus = ShowBatteryStatus;
        d.ShowQuickSettingsButton = ShowQuickSettingsButton;
        d.ShowAppDockShortcuts = ShowAppDockShortcuts;
        d.ShowPowerActions = ShowPowerActions;
        d.ShowMiniLauncherInDock = ShowMiniLauncherInDock;
        d.MiniLauncherPosition = MiniLauncherPosition;

        d.ClampValues();
        _catalog.Settings.Dock = d;
        _catalog.SaveSettings();
    }

    private void SyncTimersWithEnabledState()
    {
        if (IsAnyDesktopBarActive)
        {
            UpdateClockText();
            if (!_clockTimer.IsEnabled) _clockTimer.Start();
            if (!_telemetryTimer.IsEnabled) _telemetryTimer.Start();
            _ = PollTelemetryAsync();
        }
        else
        {
            _clockTimer.Stop();
            _telemetryTimer.Stop();
        }
    }

    private void UpdateClockText()
    {
        var now = DateTime.Now;
        var timeFmt = Use24HourClock
            ? (ShowSeconds ? "HH:mm:ss" : "HH:mm")
            : (ShowSeconds ? "hh:mm:ss tt" : "hh:mm tt");

        DateTimeText = ShowDate
            ? $"{now:ddd, dd MMM} · {now.ToString(timeFmt)}"
            : now.ToString(timeFmt);
        FullDateTooltip = now.ToString("dddd, dd MMMM yyyy — HH:mm:ss") + " (Click for Date & Time settings)";
    }

    private async Task PollTelemetryAsync()
    {
        if (_disposed || !IsAnyDesktopBarActive || _isPollingTelemetry) return;
        _isPollingTelemetry = true;

        try
        {
            var incCpu = ShowStatusBar && ShowCpuMonitor;
            var incRam = ShowStatusBar && ShowRamMonitor;
            var incStorage = ShowStatusBar && ShowStorageMonitor;
            var incNet = ShowStatusBar && ShowNetMonitor;
            var incBat = ShowStatusBar && ShowBatteryStatus;
            var incAud = ShowStatusBar && ShowSoundStatus;
            var incWifi = ShowStatusBar && ShowWifiStatus;
            var incBt = ShowStatusBar && ShowBluetoothStatus;
            var incRunning = ShowDockWindow && ShowRunningIndicator && DockApps.Count > 0;

            var result = await Task.Run(() =>
            {
                var snap = _statusService.CaptureSnapshot(incCpu, incRam, incStorage, incNet, incBat, incAud, incWifi, incBt);
                var procs = incRunning ? SystemStatusService.GetRunningProcessNames() : null;
                return (snap, procs);
            });

            if (_disposed) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ApplyTelemetrySnapshot(result.snap);
                if (result.procs is not null)
                {
                    foreach (var card in DockApps)
                    {
                        card.IsRunning = IsEntryRunning(card.Model, result.procs);
                    }
                }
            });
        }
        catch { }
        finally
        {
            _isPollingTelemetry = false;
        }
    }

    private void ApplyTelemetrySnapshot(SystemStatusSnapshot s)
    {
        // CPU
        var cpuInt = (int)Math.Round(s.CpuPercent);
        CpuText = $"CPU {cpuInt}%";
        CpuBrush = cpuInt >= 85
            ? SolidColorBrush.Parse("#f85149")
            : cpuInt >= 60
                ? SolidColorBrush.Parse("#e3b341")
                : SolidColorBrush.Parse("#3fb950");

        // RAM
        var ramInt = (int)Math.Round(s.RamPercent);
        RamText = $"RAM {ramInt}%";
        RamTooltip = $"Memory: {s.RamUsedGb:0.0} / {s.RamTotalGb:0.0} GB ({ramInt}%) — Click for Task Manager";
        RamBrush = ramInt >= 85
            ? SolidColorBrush.Parse("#f85149")
            : ramInt >= 70
                ? SolidColorBrush.Parse("#d29922")
                : SolidColorBrush.Parse("#58a6ff");

        // Storage (HDD/SSD/NVMe)
        var storageChanged = HasStorage != s.HasStorage;
        HasStorage = s.HasStorage;
        if (s.HasStorage)
        {
            StorageText = SystemStatusService.FormatStorageSummary(s.StorageUsedBytes, s.StorageTotalBytes, s.StorageFreePercent);
            StorageTooltip = s.StorageTooltip;
            StorageBrush = s.StorageFreePercent <= 10
                ? SolidColorBrush.Parse("#f85149")
                : s.StorageFreePercent <= 20
                    ? SolidColorBrush.Parse("#e3b341")
                    : SolidColorBrush.Parse("#3fb950");
        }

        // Network throughput (terpisah Download & Upload)
        var downStr = SystemStatusService.FormatSpeed(s.NetDownloadBytesPerSec);
        var upStr = SystemStatusService.FormatSpeed(s.NetUploadBytesPerSec);
        NetDownText = $"↓{downStr}";
        NetUpText = $"↑{upStr}";
        NetTooltip = $"Download: {downStr} | Upload: {upStr} — Click for Network Settings";

        // Wi-Fi / LAN
        if (s.WifiConnected)
        {
            WifiIconName = "wifi";
            WifiText = s.WifiSsid.Length > 14 ? s.WifiSsid[..13] + "…" : s.WifiSsid;
            WifiTooltip = $"Wi-Fi: {s.WifiSsid} ({s.WifiSignalPercent}% signal) — Click for Network Settings";
            WifiBrush = SolidColorBrush.Parse("#3fb950");
        }
        else if (s.EthernetConnected)
        {
            WifiIconName = "globe";
            WifiText = "LAN";
            WifiTooltip = "Ethernet Connected — Click for Network Settings";
            WifiBrush = SolidColorBrush.Parse("#58a6ff");
        }
        else
        {
            WifiIconName = "wifi-off";
            WifiText = "Off";
            WifiTooltip = "Disconnected — Click for Network Settings";
            WifiBrush = SolidColorBrush.Parse("#7d8590");
        }

        // Bluetooth
        if (s.BluetoothAvailable)
        {
            BluetoothIconName = "bluetooth";
            BluetoothText = s.BluetoothConnectedCount > 0 ? $"BT {s.BluetoothConnectedCount}" : "BT";
            BluetoothTooltip = s.BluetoothConnectedCount > 0
                ? $"Bluetooth On ({s.BluetoothConnectedCount} connected) — Click for Bluetooth Settings"
                : "Bluetooth On — Click for Bluetooth Settings";
            BluetoothBrush = s.BluetoothConnectedCount > 0
                ? SolidColorBrush.Parse("#58a6ff")
                : SolidColorBrush.Parse("#8b949e");
        }
        else
        {
            BluetoothIconName = "bluetooth-off";
            BluetoothText = "BT";
            BluetoothTooltip = "Bluetooth Off / Unavailable — Click for Bluetooth Settings";
            BluetoothBrush = SolidColorBrush.Parse("#7d8590");
        }

        // Audio Volume
        var audioChanged = HasAudioEndpoint != s.HasAudioEndpoint;
        HasAudioEndpoint = s.HasAudioEndpoint;
        if (s.HasAudioEndpoint)
        {
            _suppressVolumeWrite = true;
            VolumePercent = s.VolumePercent;
            IsMuted = s.IsMuted;
            _suppressVolumeWrite = false;
            UpdateVolumeVisuals(s.VolumePercent, s.IsMuted);
        }

        // Battery
        var batChanged = HasBattery != s.HasBattery;
        HasBattery = s.HasBattery;
        if (s.HasBattery)
        {
            BatteryText = $"{s.BatteryPercent}%";
            if (s.IsBatteryCharging)
            {
                BatteryIconName = "battery-charging";
                BatteryBrush = SolidColorBrush.Parse("#3fb950");
                BatteryTooltip = $"Battery {s.BatteryPercent}% (Charging) — Click for Power Settings";
            }
            else if (s.BatteryPercent <= 20)
            {
                BatteryIconName = "battery-low";
                BatteryBrush = SolidColorBrush.Parse("#f85149");
                BatteryTooltip = $"Battery {s.BatteryPercent}% (Low) — Click for Power Settings";
            }
            else if (s.BatteryPercent <= 65)
            {
                BatteryIconName = "battery-medium";
                BatteryBrush = SolidColorBrush.Parse("#e3b341");
                BatteryTooltip = $"Battery {s.BatteryPercent}% — Click for Power Settings";
            }
            else
            {
                BatteryIconName = "battery-full";
                BatteryBrush = SolidColorBrush.Parse("#3fb950");
                BatteryTooltip = $"Battery {s.BatteryPercent}% — Click for Power Settings";
            }
        }

        if (audioChanged || batChanged || storageChanged)
        {
            NotifyDividerProperties();
        }
    }

    private void UpdateVolumeVisuals(int percent, bool muted)
    {
        if (muted || percent == 0)
        {
            VolumeIconName = "volume-mute";
            VolumeText = "Mute";
            VolumeBrush = SolidColorBrush.Parse("#f85149");
        }
        else if (percent < 45)
        {
            VolumeIconName = "volume-low";
            VolumeText = $"{percent}%";
            VolumeBrush = SolidColorBrush.Parse("#e6edf3");
        }
        else
        {
            VolumeIconName = "volume-high";
            VolumeText = $"{percent}%";
            VolumeBrush = SolidColorBrush.Parse("#e6edf3");
        }
    }

    private static bool IsEntryRunning(AppEntry entry, HashSet<string> runningProcessNames)
    {
        if (entry.TargetKind is not (LaunchTargetKind.Executable or LaunchTargetKind.Shortcut))
        {
            return false;
        }

        var fileName = Path.GetFileNameWithoutExtension(entry.TargetPath);
        return !string.IsNullOrWhiteSpace(fileName) && runningProcessNames.Contains(fileName);
    }

    private void NotifyAllComputedProperties()
    {
        OnPropertyChanged(nameof(DockStatusBadgeText));
        OnPropertyChanged(nameof(DockStatusBadgeBrush));
        OnPropertyChanged(nameof(FallbackIconSize));
        OnPropertyChanged(nameof(AutoHideRevealDelayText));
        OnPropertyChanged(nameof(WindowPreviewHeight));
        OnPropertyChanged(nameof(WindowPreviewSizeText));
        OnPropertyChanged(nameof(DockTileMinWidth));
        OnPropertyChanged(nameof(DockTileTextMaxWidth));
        OnPropertyChanged(nameof(StatusBarIconSize));
        OnPropertyChanged(nameof(DividerHeight));
        OnPropertyChanged(nameof(DockDividerHeight));
        OnPropertyChanged(nameof(DockContentPadding));
        OnPropertyChanged(nameof(StatusBarPadding));
        OnPropertyChanged(nameof(DockCornerRadius));
        OnPropertyChanged(nameof(StatusBarCornerRadius));
        OnPropertyChanged(nameof(DockSurfaceBrush));
        OnPropertyChanged(nameof(StatusBarSurfaceBrush));
        NotifyMiniLauncherPositionProperties();
        NotifyStatusBarPlacementProperties();
        NotifyAntiJitterWidthProperties();
        NotifyZoomHeadroomProperties();
        NotifyDividerProperties();
    }

    private void NotifyMiniLauncherPositionProperties()
    {
        OnPropertyChanged(nameof(ShowMiniLauncherOnLeft));
        OnPropertyChanged(nameof(ShowMiniLauncherOnRight));
        OnPropertyChanged(nameof(ShowMiniLauncherLeftDivider));
        OnPropertyChanged(nameof(ShowMiniLauncherRightDivider));
    }

    private void NotifyStatusBarPlacementProperties()
    {
        OnPropertyChanged(nameof(ShowDockWindow));
        OnPropertyChanged(nameof(IsAnyDesktopBarActive));
        OnPropertyChanged(nameof(ShowAttachedStatusBar));
        OnPropertyChanged(nameof(ShowTopScreenStatusBar));
        OnPropertyChanged(nameof(CanChangeStatusBarPosition));
        OnPropertyChanged(nameof(StatusBarPositionHint));
        OnPropertyChanged(nameof(TopBarSwitchModeMenuHeader));
        OnPropertyChanged(nameof(HideTopBarMenuHeader));
        OnPropertyChanged(nameof(StatusBarFlyoutPlacement));
    }

    private void NotifyAntiJitterWidthProperties()
    {
        OnPropertyChanged(nameof(CpuTextWidth));
        OnPropertyChanged(nameof(RamTextWidth));
        OnPropertyChanged(nameof(NetSpeedTextWidth));
        OnPropertyChanged(nameof(VolumeTextWidth));
        OnPropertyChanged(nameof(BatteryTextWidth));
        OnPropertyChanged(nameof(StorageTextMinWidth));
        OnPropertyChanged(nameof(DateTimeTextMinWidth));
    }

    private void NotifyZoomHeadroomProperties()
    {
        OnPropertyChanged(nameof(DockZoomTopHeadroom));
        OnPropertyChanged(nameof(DockItemsMargin));
        OnPropertyChanged(nameof(DockTileItemMargin));
        OnPropertyChanged(nameof(DockMiniLauncherLeftMargin));
        OnPropertyChanged(nameof(DockMiniLauncherRightMargin));
        OnPropertyChanged(nameof(DockDividerMargin));
    }

    private void NotifyDividerProperties()
    {
        OnPropertyChanged(nameof(ShowBatteryItem));
        OnPropertyChanged(nameof(ShowSoundItem));
        OnPropertyChanged(nameof(ShowStorageItem));
        OnPropertyChanged(nameof(HasSystemMonitorSection));
        OnPropertyChanged(nameof(HasDateTimeSection));
        OnPropertyChanged(nameof(HasQuickSettingsSection));
        OnPropertyChanged(nameof(HasTrayOrQuickSettingsSection));
        OnPropertyChanged(nameof(HasQuickActionsSection));
        OnPropertyChanged(nameof(HasPowerSection));
        OnPropertyChanged(nameof(ShowDividerAfterMonitor));
        OnPropertyChanged(nameof(ShowDividerAfterDateTime));
        OnPropertyChanged(nameof(ShowDividerAfterSystemTray));
        OnPropertyChanged(nameof(ShowDividerAfterQuickSettings));
        OnPropertyChanged(nameof(ShowDividerAfterQuickActions));
        OnPropertyChanged(nameof(AutoHideMenuHeader));
        OnPropertyChanged(nameof(HideTaskbarMenuHeader));
    }

    private void SyncWorkspaceLayout()
    {
        var hideTb = Enabled && HideWindowsTaskbar;
        _taskbarService.ApplyDesiredState(hideTb);
    }

    private void SyncTaskbarVisibility() => SyncWorkspaceLayout();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _clockTimer.Stop();
        _telemetryTimer.Stop();
        if (_saveDebounceTimer.IsEnabled)
        {
            _saveDebounceTimer.Stop();
            PersistSettingsNow();
        }
        _taskbarService.RestoreIfHidden();
    }
}
