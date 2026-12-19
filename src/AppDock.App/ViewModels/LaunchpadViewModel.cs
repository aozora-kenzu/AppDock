using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AppDock.App.Services;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.ViewModels;

// Item tile terpadu untuk semua 3 tab di Launchpad (Start Menu Windows, Pinned Apps, All Applications)
public sealed partial class LaunchpadItemViewModel : ObservableObject, IDisposable
{
    private readonly InstalledAppItemViewModel? _installedSource;

    public AppEntry? CatalogEntry { get; }
    public InstalledAppItemViewModel? InstalledSource => _installedSource;

    public string Name { get; }
    public string Subtitle { get; }
    public string FallbackIconName { get; }
    public bool IsFromStartMenu => _installedSource is not null;
    public bool IsMissing => CatalogEntry?.IsMissing ?? false;

    [ObservableProperty] private Bitmap? _iconBitmap;
    [ObservableProperty] private bool _isPinned;

    public bool HasIcon => IconBitmap is not null;
    public bool ShowFallbackIcon => IconBitmap is null;

    public LaunchpadItemViewModel(AppEntry entry, Bitmap? iconBitmap)
    {
        CatalogEntry = entry;
        Name = entry.Name;
        Subtitle = entry.Category;
        IconBitmap = iconBitmap;
        IsPinned = entry.IsPinned;
        FallbackIconName = entry.TargetKind switch
        {
            LaunchTargetKind.BatchScript or LaunchTargetKind.PowerShellScript => "terminal",
            LaunchTargetKind.InternetShortcut => "globe",
            LaunchTargetKind.Shortcut => "link",
            _ => "rocket"
        };
    }

    public LaunchpadItemViewModel(InstalledAppItemViewModel installed)
    {
        _installedSource = installed;
        Name = installed.Name;
        Subtitle = installed.SourceBadge;
        FallbackIconName = installed.FallbackIconName;
        IconBitmap = installed.IconBitmap;
        IsPinned = installed.IsPinned;

        _installedSource.PropertyChanged += OnInstalledSourcePropertyChanged;
    }

    private void OnInstalledSourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_installedSource is null) return;
        if (e.PropertyName == nameof(InstalledAppItemViewModel.IconBitmap))
        {
            IconBitmap = _installedSource.IconBitmap;
        }
        else if (e.PropertyName == nameof(InstalledAppItemViewModel.IsPinned))
        {
            IsPinned = _installedSource.IsPinned;
        }
    }

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIcon));
        OnPropertyChanged(nameof(ShowFallbackIcon));
    }

    public void Dispose()
    {
        if (_installedSource is not null)
        {
            _installedSource.PropertyChanged -= OnInstalledSourcePropertyChanged;
        }
    }
}

// ViewModel lengkap untuk Launchpad (3 Tab: Start Menu Windows, Pinned Apps, All Applications)
// serta halaman pengaturan Launchpad (Compact Popup vs Fullscreen ala macOS, ukuran ikon, tile, teks, dll.)
public sealed partial class LaunchpadViewModel : ObservableObject, IDisposable
{
    private readonly AppCatalogService _catalog;
    private readonly IconExtractionService _iconService;
    private readonly InstalledAppsViewModel _installedApps;
    private readonly Action<AppEntry> _launchCatalogEntry;
    private readonly Action<InstalledWindowsApp> _launchInstalledApp;
    private readonly Action _toggleLaunchpad;
    private readonly Action _hideLaunchpad;
    private readonly Action _openFullAppDock;
    private readonly Action<string, string, AppLogLevel> _showToast;
    private readonly DispatcherTimer _saveDebounceTimer;
    private readonly DispatcherTimer _searchDebounceTimer;
    private readonly Dictionary<InstalledAppItemViewModel, LaunchpadItemViewModel> _installedTilePool = [];

    private bool _suppressUpdates;
    private bool _disposed;

    public event Action? LayoutOrStyleChanged;

    [ObservableProperty] private IReadOnlyList<LaunchpadItemViewModel> _displayedItems = [];

    public IReadOnlyList<LaunchpadDisplayMode> DisplayModes { get; } =
        [LaunchpadDisplayMode.Compact, LaunchpadDisplayMode.Fullscreen];

    public IReadOnlyList<LaunchpadTab> AvailableTabs { get; } =
        [LaunchpadTab.StartMenu, LaunchpadTab.PinnedApps, LaunchpadTab.AllApplications];

    // ==================== STATE RUNTIME LAUNCHPAD ====================
    [ObservableProperty] private LaunchpadTab _activeTab = LaunchpadTab.StartMenu;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private int _startMenuCount;
    [ObservableProperty] private int _pinnedAppsCount;
    [ObservableProperty] private int _allApplicationsCount;
    [ObservableProperty] private bool _isScanningStartMenu;

    // ==================== PENGATURAN PERSISTEN (data/settings.json) ====================
    [ObservableProperty] private LaunchpadDisplayMode _displayMode = LaunchpadDisplayMode.Compact;
    [ObservableProperty] private LaunchpadTab _defaultTab = LaunchpadTab.StartMenu;

    [ObservableProperty] private int _iconSize = 44;
    [ObservableProperty] private int _tileWidth = 108;
    [ObservableProperty] private int _tileHeight = 106;
    [ObservableProperty] private double _labelFontSize = 11.0;
    [ObservableProperty] private int _tileSpacing = 10;

    [ObservableProperty] private int _popupWidth = 680;
    [ObservableProperty] private int _popupHeight = 520;
    [ObservableProperty] private int _fullscreenContentWidthPercent = 80;
    [ObservableProperty] private int _cornerRadius = 10;
    [ObservableProperty] private int _backgroundOpacityPercent = 94;

    [ObservableProperty] private bool _showAppLabels = true;
    [ObservableProperty] private bool _showPinBadges = true;
    [ObservableProperty] private bool _closeOnLaunch = true;
    [ObservableProperty] private bool _closeOnBackdropClick = true;

    // ==================== COMPUTED LAYOUT & STYLING PROPERTIES ====================
    public bool IsFullscreenMode => DisplayMode == LaunchpadDisplayMode.Fullscreen;
    public bool IsCompactMode => DisplayMode == LaunchpadDisplayMode.Compact;
    public string ModeBadgeText => IsFullscreenMode ? "FULL" : "MINI";

    public bool IsStartMenuTabActive => ActiveTab == LaunchpadTab.StartMenu;
    public bool IsPinnedTabActive => ActiveTab == LaunchpadTab.PinnedApps;
    public bool IsAllAppsTabActive => ActiveTab == LaunchpadTab.AllApplications;

    public bool HasDisplayedItems => DisplayedItems.Count > 0;
    public bool ShowEmptyState => DisplayedItems.Count == 0 && !(IsStartMenuTabActive && IsScanningStartMenu);
    public bool ShowStartMenuScanningState => IsStartMenuTabActive && IsScanningStartMenu && DisplayedItems.Count == 0;

    public double FallbackIconSize => Math.Round(IconSize * 0.68, 1);
    public double IconSlotSize => IconSize + 6;
    public double TileTextMaxWidth => Math.Max(60, TileWidth - 14);
    public Thickness TileMargin => new(0, 0, TileSpacing, TileSpacing);
    public CornerRadius ShellCornerRadius => IsFullscreenMode ? new CornerRadius(0) : new CornerRadius(CornerRadius);
    public Thickness ShellBorderThickness => IsFullscreenMode ? new Thickness(0) : new Thickness(1);
    public Thickness WorkspacePadding => IsFullscreenMode ? new Thickness(28, 18, 28, 20) : new Thickness(14, 12, 10, 10);

    public IBrush LaunchpadSurfaceBrush
    {
        get
        {
            var alpha = (byte)Math.Clamp(Math.Round(BackgroundOpacityPercent * 2.55), 150, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, 0x0d, 0x11, 0x17));
        }
    }

    public IBrush LaunchpadHeaderBrush
    {
        get
        {
            var alpha = IsFullscreenMode
                ? (byte)0x00
                : (byte)Math.Clamp(Math.Round(Math.Min(100, BackgroundOpacityPercent + 3) * 2.55), 165, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, 0x16, 0x1b, 0x22));
        }
    }

    public string SearchPlaceholderText => ActiveTab switch
    {
        LaunchpadTab.StartMenu => "Search Windows Start Menu apps... (Enter to launch)",
        LaunchpadTab.PinnedApps => "Search Pinned apps... (Enter to launch)",
        _ => "Search All Applications... (Enter to launch)"
    };

    public string StatusText
    {
        get
        {
            var tabName = ActiveTab switch
            {
                LaunchpadTab.StartMenu => "Start Menu",
                LaunchpadTab.PinnedApps => "Pinned Apps",
                _ => "All Applications"
            };

            if (IsStartMenuTabActive && IsScanningStartMenu)
            {
                return "Scanning Windows Start Menu & Store apps...";
            }

            return string.IsNullOrWhiteSpace(SearchQuery)
                ? $"{DisplayedItems.Count} app(s) in {tabName} · Click icon to launch"
                : $"{DisplayedItems.Count} match(es) in {tabName} · Enter to launch first";
        }
    }

    public string EmptyStateTitle => ActiveTab switch
    {
        LaunchpadTab.StartMenu => "No installed Windows apps matched",
        LaunchpadTab.PinnedApps => "No pinned applications",
        _ => "No applications found"
    };

    public string EmptyStateSubtitle => ActiveTab switch
    {
        LaunchpadTab.StartMenu => "Try clearing your search or click Refresh to rescan Windows Start Menu.",
        LaunchpadTab.PinnedApps => "Pin your favorite apps in AppDock or from Installed Apps to see them here.",
        _ => "Add apps in Full AppDock or clear your search filter."
    };

    public LaunchpadViewModel(
        AppCatalogService catalog,
        IconExtractionService iconService,
        InstalledAppsViewModel installedApps,
        Action<AppEntry> launchCatalogEntry,
        Action<InstalledWindowsApp> launchInstalledApp,
        Action toggleLaunchpad,
        Action hideLaunchpad,
        Action openFullAppDock,
        Action<string, string, AppLogLevel> showToast)
    {
        _catalog = catalog;
        _iconService = iconService;
        _installedApps = installedApps;
        _launchCatalogEntry = launchCatalogEntry;
        _launchInstalledApp = launchInstalledApp;
        _toggleLaunchpad = toggleLaunchpad;
        _hideLaunchpad = hideLaunchpad;
        _openFullAppDock = openFullAppDock;
        _showToast = showToast;

        _installedApps.ItemsUpdated += OnInstalledAppsUpdated;
        _installedApps.PropertyChanged += OnInstalledAppsPropertyChanged;

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            PersistSettingsNow();
        };

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            RefreshItems();
        };

        LoadFromSettings();
    }

    public void LoadFromSettings()
    {
        var lp = _catalog.Settings.Launchpad ?? new LaunchpadSettings();
        lp.ClampValues();

        _suppressUpdates = true;
        try
        {
            DisplayMode = lp.DisplayMode;
            DefaultTab = lp.DefaultTab;
            ActiveTab = lp.DefaultTab;

            IconSize = lp.IconSize;
            TileWidth = lp.TileWidth;
            TileHeight = lp.TileHeight;
            LabelFontSize = lp.LabelFontSize;
            TileSpacing = lp.TileSpacing;

            PopupWidth = lp.PopupWidth;
            PopupHeight = lp.PopupHeight;
            FullscreenContentWidthPercent = lp.FullscreenContentWidthPercent;
            CornerRadius = lp.CornerRadius;
            BackgroundOpacityPercent = lp.BackgroundOpacityPercent;

            ShowAppLabels = lp.ShowAppLabels;
            ShowPinBadges = lp.ShowPinBadges;
            CloseOnLaunch = lp.CloseOnLaunch;
            CloseOnBackdropClick = lp.CloseOnBackdropClick;
        }
        finally
        {
            _suppressUpdates = false;
        }

        IsScanningStartMenu = _installedApps.IsScanning;
        NotifyAllComputedProperties();
        RefreshItems();
    }

    public void PrepareForShow()
    {
        _searchDebounceTimer.Stop();
        _suppressUpdates = true;
        try
        {
            SearchQuery = string.Empty;
            ActiveTab = DefaultTab;
        }
        finally
        {
            _suppressUpdates = false;
        }

        // Pastikan tab 1 (Start Menu) selalu siap dengan data terbaru jika belum pernah di-scan
        if (!_installedApps.HasScannedOnce && !_installedApps.IsScanning)
        {
            _installedApps.EnsureLoaded();
        }

        RefreshItems();
    }

    public void RefreshItems()
    {
        if (_disposed) return;

        StartMenuCount = _installedApps.AllItems.Count;
        PinnedAppsCount = _catalog.Apps.Count(static a => a.IsPinned);
        AllApplicationsCount = _catalog.Apps.Count;

        var q = SearchQuery.Trim();
        var nextItems = new List<LaunchpadItemViewModel>();

        if (ActiveTab == LaunchpadTab.StartMenu)
        {
            var allInstalled = _installedApps.AllItems;

            // Bersihkan pool jika daftar Start Menu di-rescan ulang
            if (_installedTilePool.Count > allInstalled.Count + 16)
            {
                var activeSet = allInstalled.ToHashSet();
                var stale = _installedTilePool.Keys.Where(k => !activeSet.Contains(k)).ToList();
                foreach (var key in stale)
                {
                    _installedTilePool[key].Dispose();
                    _installedTilePool.Remove(key);
                }
            }

            if (string.IsNullOrWhiteSpace(q))
            {
                nextItems.Capacity = allInstalled.Count;
                foreach (var item in allInstalled)
                {
                    nextItems.Add(GetOrCreateInstalledTile(item));
                }
            }
            else
            {
                var scored = new List<(InstalledAppItemViewModel Item, int Score)>();
                foreach (var item in allInstalled)
                {
                    var score = AppSearchMatcher.ScoreApp(
                        item.Name,
                        item.Model.TargetPath,
                        item.Category,
                        tags: null,
                        query: q,
                        includeCategory: false);
                    if (score > 0)
                    {
                        scored.Add((item, score));
                    }
                }

                scored.Sort(static (a, b) =>
                {
                    var cmp = b.Score.CompareTo(a.Score);
                    if (cmp != 0) return cmp;
                    cmp = b.Item.IsPinned.CompareTo(a.Item.IsPinned);
                    if (cmp != 0) return cmp;
                    return StringComparer.OrdinalIgnoreCase.Compare(a.Item.Name, b.Item.Name);
                });

                nextItems.Capacity = scored.Count;
                foreach (var (item, _) in scored)
                {
                    nextItems.Add(GetOrCreateInstalledTile(item));
                }
            }
        }
        else
        {
            var navFilter = ActiveTab == LaunchpadTab.PinnedApps ? "Pinned" : "All";
            var entries = _catalog.QueryApps(q, navFilter, null, null);
            nextItems.Capacity = entries.Count;
            foreach (var entry in entries)
            {
                var bmp = _iconService.LoadAppIcon(entry);
                nextItems.Add(new LaunchpadItemViewModel(entry, bmp));
            }
        }

        // Ganti seluruh daftar dalam 1 notifikasi tunggal (hindari ratusan layout pass per ketikan)
        DisplayedItems = nextItems;
        NotifyTabAndStateProperties();
    }

    private LaunchpadItemViewModel GetOrCreateInstalledTile(InstalledAppItemViewModel installed)
    {
        if (!_installedTilePool.TryGetValue(installed, out var tile))
        {
            tile = new LaunchpadItemViewModel(installed);
            _installedTilePool[installed] = tile;
        }
        return tile;
    }

    // ==================== COMMANDS ====================

    [RelayCommand]
    private void SelectTab(string? tabName)
    {
        var nextTab = tabName switch
        {
            "PinnedApps" or "Pinned" => LaunchpadTab.PinnedApps,
            "AllApplications" or "All" => LaunchpadTab.AllApplications,
            _ => LaunchpadTab.StartMenu
        };

        ActiveTab = nextTab;
        if (nextTab == LaunchpadTab.StartMenu && !_installedApps.HasScannedOnce && !_installedApps.IsScanning)
        {
            _installedApps.EnsureLoaded();
        }
        RefreshItems();
    }

    public void SelectTabEnum(LaunchpadTab tab)
    {
        ActiveTab = tab;
        if (tab == LaunchpadTab.StartMenu && !_installedApps.HasScannedOnce && !_installedApps.IsScanning)
        {
            _installedApps.EnsureLoaded();
        }
        RefreshItems();
    }

    [RelayCommand]
    private void LaunchItem(LaunchpadItemViewModel? item)
    {
        if (item is null) return;

        if (CloseOnLaunch)
        {
            _hideLaunchpad();
        }

        SearchQuery = string.Empty;

        if (item.CatalogEntry is not null)
        {
            _launchCatalogEntry(item.CatalogEntry);
        }
        else if (item.InstalledSource is not null)
        {
            _launchInstalledApp(item.InstalledSource.Model);
        }
    }

    [RelayCommand]
    private void LaunchFirstItem()
    {
        if (_searchDebounceTimer.IsEnabled)
        {
            _searchDebounceTimer.Stop();
            RefreshItems();
        }

        var first = DisplayedItems.FirstOrDefault();
        if (first is not null)
        {
            LaunchItem(first);
        }
    }

    [RelayCommand]
    private void PinInstalledItemToDock(LaunchpadItemViewModel? item)
    {
        if (item?.InstalledSource is null) return;
        _installedApps.TogglePinForAddedAppCommand.Execute(item.InstalledSource);
        RefreshItems();
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    [RelayCommand]
    private void RefreshStartMenu()
    {
        _ = _installedApps.ScanInstalledAppsAsync();
    }

    [RelayCommand]
    private void OpenLaunchpad() => _toggleLaunchpad();

    [RelayCommand]
    private void OpenFullAppDock()
    {
        _hideLaunchpad();
        _openFullAppDock();
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        _catalog.Settings.Launchpad = LaunchpadSettings.CreateDefaults();
        _catalog.SaveSettings();
        LoadFromSettings();
        LayoutOrStyleChanged?.Invoke();
        _showToast("Launchpad Reset", "Restored default Launchpad mode, icon size, and typography.", AppLogLevel.Info);
    }

    // ==================== CHANGE HOOKS (LIVE APPLY) ====================

    partial void OnSearchQueryChanged(string value)
    {
        if (_suppressUpdates) return;

        if (string.IsNullOrEmpty(value))
        {
            _searchDebounceTimer.Stop();
            RefreshItems();
            return;
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    partial void OnActiveTabChanged(LaunchpadTab value)
    {
        NotifyTabAndStateProperties();
    }

    partial void OnDisplayModeChanged(LaunchpadDisplayMode value)
    {
        OnPropertyChanged(nameof(IsFullscreenMode));
        OnPropertyChanged(nameof(IsCompactMode));
        OnPropertyChanged(nameof(ModeBadgeText));
        OnPropertyChanged(nameof(ShellCornerRadius));
        OnPropertyChanged(nameof(ShellBorderThickness));
        OnPropertyChanged(nameof(WorkspacePadding));
        OnPropertyChanged(nameof(LaunchpadHeaderBrush));
        OnSettingChanged();
    }

    partial void OnDefaultTabChanged(LaunchpadTab value) => OnSettingChanged();

    partial void OnIconSizeChanged(int value)
    {
        // Pastikan lebar & tinggi tile selalu cukup menampung ikon yang diperbesar
        if (!_suppressUpdates)
        {
            var minTile = Math.Clamp(value + 44, 84, 172);
            if (TileWidth < minTile) TileWidth = minTile;
            if (TileHeight < minTile) TileHeight = minTile;
        }
        OnPropertyChanged(nameof(FallbackIconSize));
        OnPropertyChanged(nameof(IconSlotSize));
        OnSettingChanged();
    }

    partial void OnTileWidthChanged(int value)
    {
        OnPropertyChanged(nameof(TileTextMaxWidth));
        OnSettingChanged();
    }

    partial void OnTileHeightChanged(int value) => OnSettingChanged();
    partial void OnLabelFontSizeChanged(double value) => OnSettingChanged();

    partial void OnTileSpacingChanged(int value)
    {
        OnPropertyChanged(nameof(TileMargin));
        OnSettingChanged();
    }

    partial void OnPopupWidthChanged(int value) => OnSettingChanged();
    partial void OnPopupHeightChanged(int value) => OnSettingChanged();
    partial void OnFullscreenContentWidthPercentChanged(int value) => OnSettingChanged();

    partial void OnCornerRadiusChanged(int value)
    {
        OnPropertyChanged(nameof(ShellCornerRadius));
        OnSettingChanged();
    }

    partial void OnBackgroundOpacityPercentChanged(int value)
    {
        OnPropertyChanged(nameof(LaunchpadSurfaceBrush));
        OnPropertyChanged(nameof(LaunchpadHeaderBrush));
        OnSettingChanged();
    }

    partial void OnShowAppLabelsChanged(bool value) => OnSettingChanged();
    partial void OnShowPinBadgesChanged(bool value) => OnSettingChanged();
    partial void OnCloseOnLaunchChanged(bool value) => OnSettingChanged();
    partial void OnCloseOnBackdropClickChanged(bool value) => OnSettingChanged();

    private void OnSettingChanged()
    {
        if (_suppressUpdates) return;

        LayoutOrStyleChanged?.Invoke();
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void PersistSettingsNow()
    {
        var lp = _catalog.Settings.Launchpad ?? new LaunchpadSettings();
        lp.DisplayMode = DisplayMode;
        lp.DefaultTab = DefaultTab;
        lp.IconSize = IconSize;
        lp.TileWidth = TileWidth;
        lp.TileHeight = TileHeight;
        lp.LabelFontSize = LabelFontSize;
        lp.TileSpacing = TileSpacing;
        lp.PopupWidth = PopupWidth;
        lp.PopupHeight = PopupHeight;
        lp.FullscreenContentWidthPercent = FullscreenContentWidthPercent;
        lp.CornerRadius = CornerRadius;
        lp.BackgroundOpacityPercent = BackgroundOpacityPercent;
        lp.ShowAppLabels = ShowAppLabels;
        lp.ShowPinBadges = ShowPinBadges;
        lp.CloseOnLaunch = CloseOnLaunch;
        lp.CloseOnBackdropClick = CloseOnBackdropClick;

        lp.ClampValues();
        _catalog.Settings.Launchpad = lp;
        _catalog.SaveSettings();
    }

    private void OnInstalledAppsUpdated()
    {
        Dispatcher.UIThread.Post(RefreshItems);
    }

    private void OnInstalledAppsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstalledAppsViewModel.IsScanning))
        {
            Dispatcher.UIThread.Post(() =>
            {
                IsScanningStartMenu = _installedApps.IsScanning;
                NotifyTabAndStateProperties();
            });
        }
    }

    private void NotifyAllComputedProperties()
    {
        OnPropertyChanged(nameof(IsFullscreenMode));
        OnPropertyChanged(nameof(IsCompactMode));
        OnPropertyChanged(nameof(ModeBadgeText));
        OnPropertyChanged(nameof(FallbackIconSize));
        OnPropertyChanged(nameof(IconSlotSize));
        OnPropertyChanged(nameof(TileTextMaxWidth));
        OnPropertyChanged(nameof(TileMargin));
        OnPropertyChanged(nameof(ShellCornerRadius));
        OnPropertyChanged(nameof(ShellBorderThickness));
        OnPropertyChanged(nameof(WorkspacePadding));
        OnPropertyChanged(nameof(LaunchpadSurfaceBrush));
        OnPropertyChanged(nameof(LaunchpadHeaderBrush));
        NotifyTabAndStateProperties();
    }

    private void NotifyTabAndStateProperties()
    {
        OnPropertyChanged(nameof(IsStartMenuTabActive));
        OnPropertyChanged(nameof(IsPinnedTabActive));
        OnPropertyChanged(nameof(IsAllAppsTabActive));
        OnPropertyChanged(nameof(HasDisplayedItems));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowStartMenuScanningState));
        OnPropertyChanged(nameof(SearchPlaceholderText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateSubtitle));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _installedApps.ItemsUpdated -= OnInstalledAppsUpdated;
        _installedApps.PropertyChanged -= OnInstalledAppsPropertyChanged;
        _searchDebounceTimer.Stop();

        if (_saveDebounceTimer.IsEnabled)
        {
            _saveDebounceTimer.Stop();
            PersistSettingsNow();
        }

        foreach (var item in _installedTilePool.Values)
        {
            item.Dispose();
        }
        _installedTilePool.Clear();
        DisplayedItems = [];
    }
}
