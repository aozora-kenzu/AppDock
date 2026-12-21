using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AppDock.App.Services;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly PortableStorageService _storage;
    private readonly ShortcutResolverService _resolver;
    private readonly FolderScannerService _scanner;
    private readonly AppCatalogService _catalog;
    private readonly ProcessLauncherService _launcher;
    private readonly IconExtractionService _iconService;
    private readonly SourceWatcherService _watcher;
    private readonly GitHubUpdateService _updateService;
    private readonly LogService _log;

    private AppUpdateCheckResult? _latestUpdateResult;
    private string? _editingAppId;
    private string? _editingSourceId;
    private ScanSource? _pendingPickerSource;
    private Action? _pendingConfirmAction;
    private string _pendingDropFolderPath = string.Empty;
    private bool _suppressAnimationRelay;
    private readonly DispatcherTimer _searchDebounceTimer;

    public event Action? FocusSearchRequested;
    public event Action? HideToTrayRequested;
    public event Action? ShowWindowRequested;
    public event Action? ToggleMiniLauncherRequested;
    public event Action? HideMiniLauncherRequested;
    public event Action? OpenFullFromMiniRequested;
    public event Action? ExitAppRequested;
    public event Action<bool, string>? HotkeyConfigChanged;
    public event Action<bool>? AnimationStateChanged;
    public event Action? TrayMenuRefreshRequested;
    public event Action? RestartForUpdateRequested;

    [ObservableProperty] private IReadOnlyList<AppCardViewModel> _displayedApps = [];
    public ObservableCollection<AppCardViewModel> MiniApps { get; } = [];
    public ObservableCollection<CategoryNavItem> Categories { get; } = [];
    public ObservableCollection<ScanSourceItemViewModel> ScanSources { get; } = [];
    public ObservableCollection<LogEntry> LogEntries { get; } = [];
    public ObservableCollection<ToastItemViewModel> Toasts { get; } = [];
    public ObservableCollection<ScanCandidateItemViewModel> PickerCandidates { get; } = [];

    public DockViewModel Dock { get; }
    public LaunchpadViewModel Launchpad { get; }
    public InstalledAppsViewModel InstalledApps { get; }

    public IReadOnlyList<string> HotkeyPresets => HotkeyParser.RecommendedPresets;
    public IReadOnlyList<HotkeyLaunchTarget> HotkeyTargetOptions { get; } = [HotkeyLaunchTarget.MiniLauncher, HotkeyLaunchTarget.FullWindow];
    public IReadOnlyList<LaunchWindowMode> WindowModes { get; } = [LaunchWindowMode.Normal, LaunchWindowMode.Minimized, LaunchWindowMode.Hidden];
    public IReadOnlyList<int> DepthOptions { get; } = [1, 2, 3, 4];

    // Metadata About & Runtime
    public string AppVersionDisplay => AppVersionInfo.DisplayVersion;
    public string AboutSubtitleDisplay => AppVersionInfo.Tagline;
    public string AboutStackDisplay => AppVersionInfo.StackSummary;
    public string AppFolderPath => _storage.AppFolderPath;
    public string DataFolderPath => _storage.DataFolderPath;

    // Navigasi & Filter
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _miniSearchQuery = string.Empty;
    [ObservableProperty] private string _activeNavFilter = "All";
    [ObservableProperty] private string? _activeCategoryFilter;
    [ObservableProperty] private string? _activeSourceIdFilter;
    [ObservableProperty] private bool _isDockSettingsPageActive;
    [ObservableProperty] private bool _isLaunchpadSettingsPageActive;
    [ObservableProperty] private bool _isInstalledAppsPageActive;
    [ObservableProperty] private string _activeViewTitle = "All Applications";
    [ObservableProperty] private bool _isGridView = true;
    [ObservableProperty] private bool _isSidebarVisible = true;
    [ObservableProperty] private bool _isLiveLogsVisible;
    [ObservableProperty] private bool _isDragOver;
    [ObservableProperty] private bool _isBusyScanning;
    [ObservableProperty] private string _statusSummary = "Ready";

    // Counter Sidebar
    [ObservableProperty] private int _totalAppsCount;
    [ObservableProperty] private int _pinnedAppsCount;
    [ObservableProperty] private int _recentAppsCount;
    [ObservableProperty] private int _missingAppsCount;

    // Status Update & Settings
    [ObservableProperty] private bool _autoCheckUpdatesOnStartup = true;
    [ObservableProperty] private bool _forceSmoothAnimations = true;
    [ObservableProperty] private bool _reducedMotion;
    [ObservableProperty] private bool _minimizeToTray;
    [ObservableProperty] private bool _closeToTray = true;
    [ObservableProperty] private bool _startMinimized;
    [ObservableProperty] private bool _hideOnLaunch;
    [ObservableProperty] private bool _globalHotkeyEnabled = true;
    [ObservableProperty] private string _globalHotkeyGesture = "Alt+Space";
    [ObservableProperty] private HotkeyLaunchTarget _globalHotkeyTarget = HotkeyLaunchTarget.MiniLauncher;
    [ObservableProperty] private string _hotkeyStatusText = "Not registered yet";
    [ObservableProperty] private bool _preferRelativePaths = true;
    [ObservableProperty] private bool _rescanSourcesOnStartup = true;
    [ObservableProperty] private string _customIgnorePatternsText = string.Empty;

    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isUpdatingApp;
    [ObservableProperty] private bool _canSelfUpdate;
    [ObservableProperty] private bool _hasReleaseUrl;
    [ObservableProperty] private bool _hasUpdateBadge;
    [ObservableProperty] private string _updateStatusMessage = "Click 'Check for Updates' to query GitHub Releases.";

    // Visibilitas Modal Custom (Zero OS MessageBox)
    [ObservableProperty] private bool _isEditAppModalOpen;
    [ObservableProperty] private bool _isSourceModalOpen;
    [ObservableProperty] private bool _isQuickPickerModalOpen;
    [ObservableProperty] private bool _isDropFolderModalOpen;
    [ObservableProperty] private bool _isSettingsModalOpen;
    [ObservableProperty] private bool _isAboutModalOpen;
    [ObservableProperty] private bool _isConfirmModalOpen;

    // Form Edit / Add App Modal
    [ObservableProperty] private string _editModalTitle = "Add Application";
    [ObservableProperty] private string _editAppName = string.Empty;
    [ObservableProperty] private string _editAppTargetPath = string.Empty;
    [ObservableProperty] private string _editAppArguments = string.Empty;
    [ObservableProperty] private string _editAppWorkingDir = string.Empty;
    [ObservableProperty] private string _editAppCategory = "General";
    [ObservableProperty] private string _editAppTags = string.Empty;
    [ObservableProperty] private string _editAppDescription = string.Empty;
    [ObservableProperty] private string _editAppCustomIconPath = string.Empty;
    [ObservableProperty] private bool _editAppRunAsAdmin;
    [ObservableProperty] private bool _editAppPinned;
    [ObservableProperty] private LaunchWindowMode _editAppWindowMode = LaunchWindowMode.Normal;

    // Form Add / Edit Source Modal
    [ObservableProperty] private string _sourceModalTitle = "Add Scan Folder";
    [ObservableProperty] private string _sourceName = string.Empty;
    [ObservableProperty] private string _sourceFolderPath = string.Empty;
    [ObservableProperty] private bool _sourceIsBatchMode = true;
    [ObservableProperty] private int _sourceMaxDepth = 3;
    [ObservableProperty] private bool _sourceIncludeExe = true;
    [ObservableProperty] private bool _sourceIncludeLnk = true;
    [ObservableProperty] private bool _sourceIncludeBatCmd = true;
    [ObservableProperty] private bool _sourceIncludePs1 = true;
    [ObservableProperty] private bool _sourceIncludeUrl = true;
    [ObservableProperty] private bool _sourceAutoWatch = true;
    [ObservableProperty] private bool _sourceAutoCategory = true;
    [ObservableProperty] private string _sourceDefaultCategory = "Portable";

    // Modal Quick Picker & Drop Folder Choice
    [ObservableProperty] private string _quickPickerTitle = "Select Applications";
    [ObservableProperty] private string _quickPickerSubtitle = string.Empty;
    [ObservableProperty] private string _dropFolderDisplayPath = string.Empty;

    // Modal Confirm Custom
    [ObservableProperty] private string _confirmTitle = "Confirm Action";
    [ObservableProperty] private string _confirmMessage = string.Empty;
    [ObservableProperty] private string _confirmPrimaryText = "Confirm";

    public bool IsAppsWorkspaceVisible => !IsDockSettingsPageActive && !IsLaunchpadSettingsPageActive && !IsInstalledAppsPageActive;
    public bool IsAllNavActive => IsAppsWorkspaceVisible && ActiveSourceIdFilter is null && ActiveCategoryFilter is null && ActiveNavFilter == "All";
    public bool IsPinnedNavActive => IsAppsWorkspaceVisible && ActiveSourceIdFilter is null && ActiveCategoryFilter is null && ActiveNavFilter == "Pinned";
    public bool IsRecentNavActive => IsAppsWorkspaceVisible && ActiveSourceIdFilter is null && ActiveCategoryFilter is null && ActiveNavFilter == "Recent";
    public bool IsMissingNavActive => IsAppsWorkspaceVisible && ActiveSourceIdFilter is null && ActiveCategoryFilter is null && ActiveNavFilter == "Missing";
    public bool HasDisplayedApps => DisplayedApps.Count > 0;
    public bool ShowEmptyState => DisplayedApps.Count == 0;
    public bool HasMiniApps => MiniApps.Count > 0;
    public bool ShowMiniEmptyState => MiniApps.Count == 0;
    public string MiniStatusText => string.IsNullOrWhiteSpace(MiniSearchQuery)
        ? $"{MiniApps.Count} app(s) · Click icon to launch"
        : $"{MiniApps.Count} match(es) · Enter to launch first";

    public MainWindowViewModel(
        PortableStorageService storage,
        ShortcutResolverService resolver,
        FolderScannerService scanner,
        AppCatalogService catalog,
        ProcessLauncherService launcher,
        IconExtractionService iconService,
        SourceWatcherService watcher,
        GitHubUpdateService updateService,
        SystemStatusService statusService,
        TaskbarVisibilityService taskbarService,
        InstalledAppsScannerService installedScanner,
        LogService log)
    {
        _storage = storage;
        _resolver = resolver;
        _scanner = scanner;
        _catalog = catalog;
        _launcher = launcher;
        _iconService = iconService;
        _watcher = watcher;
        _updateService = updateService;
        _log = log;

        _log.EntryAdded += OnLogEntryAdded;
        _watcher.SourceChanged += OnWatchedSourceChanged;
        _storage.CorruptFileDetected += OnCorruptStorageFileDetected;

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            RefreshDisplayedAppsOnly();
        };

        LoadFromCatalog();

        Dock = new DockViewModel(
            _catalog,
            _iconService,
            statusService,
            taskbarService,
            entry => ExecuteLaunch(entry, forceAdmin: false, fromMiniLauncher: true),
            entry => ExecuteLaunch(entry, forceAdmin: true, fromMiniLauncher: true),
            entry => _launcher.OpenContainingFolder(entry),
            entry =>
            {
                OpenFullFromMiniRequested?.Invoke();
                OpenEditAppModal(new AppCardViewModel(entry, _iconService.LoadAppIcon(entry)));
            },
            entry =>
            {
                entry.IsPinned = !entry.IsPinned;
                _catalog.SaveAll();
                RefreshUiCollections();
                ShowToast(
                    entry.IsPinned ? "Pinned to Dock" : "Unpinned",
                    entry.IsPinned ? $"Pinned '{entry.Name}' to Dock." : $"Unpinned '{entry.Name}' from Dock.",
                    AppLogLevel.Info);
            },
            entry =>
            {
                _catalog.RemoveApp(entry.Id);
                RefreshUiCollections();
                _log.Info("Catalog", $"Removed '{entry.Name}' from Dock context menu.");
                ShowToast("Removed", $"'{entry.Name}' removed from AppDock.", AppLogLevel.Info);
            },
            () => ToggleMiniLauncherRequested?.Invoke(),
            () => OpenFullFromMiniRequested?.Invoke(),
            () =>
            {
                OpenFullFromMiniRequested?.Invoke();
                SelectDockPage();
            },
            () =>
            {
                OpenFullFromMiniRequested?.Invoke();
                SelectLaunchpadPage();
            },
            RefreshUiCollections,
            ShowToast);

        InstalledApps = new InstalledAppsViewModel(
            installedScanner,
            _catalog,
            _iconService,
            _log,
            RefreshUiCollections,
            SelectDockPage,
            ShowToast);

        Launchpad = new LaunchpadViewModel(
            _catalog,
            _iconService,
            InstalledApps,
            entry => ExecuteLaunch(entry, forceAdmin: false, fromMiniLauncher: true),
            ExecuteLaunchInstalledApp,
            () => ToggleMiniLauncherRequested?.Invoke(),
            () => HideMiniLauncherRequested?.Invoke(),
            () => OpenFullFromMiniRequested?.Invoke(),
            ShowToast);
    }

    public AppSettings CurrentSettings => _catalog.Settings;
    public IReadOnlyList<AppEntry> GetPinnedEntries() => _catalog.Apps.Where(static a => a.IsPinned).OrderBy(static a => a.SortOrder).ToList();

    public void InitializeAsyncWorkflows()
    {
        _watcher.SyncWatchers(_catalog.Sources);

        if (_catalog.Settings.RescanSourcesOnStartup && _catalog.Sources.Count > 0)
        {
            _ = RescanAllSourcesAsync(silent: true);
        }

        if (_catalog.Settings.AutoCheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesAsync(silentIfUpToDate: true);
        }

        // Pra-pindai Windows Start Menu secara ringan di background agar Tab 1 Launchpad langsung siap
        InstalledApps.EnsureLoaded();
    }

    public void ReportHotkeyRegistrationStatus(bool success, string message)
    {
        HotkeyStatusText = message;
        if (!success && GlobalHotkeyEnabled)
        {
            _log.Warning("Hotkey", message);
            ShowToast("Global Hotkey", message, AppLogLevel.Warning);
        }
        else if (success && GlobalHotkeyEnabled)
        {
            _log.Success("Hotkey", message);
        }
    }

    private void LoadFromCatalog()
    {
        _catalog.LoadAll();
        var s = _catalog.Settings;

        _suppressAnimationRelay = true;
        ForceSmoothAnimations = s.ForceSmoothAnimations;
        ReducedMotion = s.ReducedMotion;
        _suppressAnimationRelay = false;

        IsGridView = s.ViewMode == AppViewMode.Grid;
        IsSidebarVisible = !s.SidebarCollapsed;
        IsLiveLogsVisible = s.ShowLiveLogs;
        AutoCheckUpdatesOnStartup = s.AutoCheckUpdatesOnStartup;
        MinimizeToTray = s.MinimizeToTray;
        CloseToTray = s.CloseToTray;
        StartMinimized = s.StartMinimized;
        HideOnLaunch = s.HideOnLaunch;
        GlobalHotkeyEnabled = s.GlobalHotkeyEnabled;
        GlobalHotkeyGesture = string.IsNullOrWhiteSpace(s.GlobalHotkeyGesture) ? "Alt+Space" : s.GlobalHotkeyGesture;
        GlobalHotkeyTarget = s.GlobalHotkeyTarget;
        PreferRelativePaths = s.PreferRelativePaths;
        RescanSourcesOnStartup = s.RescanSourcesOnStartup;
        CustomIgnorePatternsText = string.Join(", ", s.CustomIgnorePatterns);

        foreach (var entry in _log.GetSnapshot())
        {
            LogEntries.Add(entry);
        }

        RefreshUiCollections();
    }

    public void RefreshUiCollections()
    {
        TotalAppsCount = _catalog.Apps.Count;
        PinnedAppsCount = _catalog.Apps.Count(static a => a.IsPinned);
        RecentAppsCount = _catalog.Apps.Count(static a => a.LastLaunchedUtc.HasValue);
        MissingAppsCount = _catalog.Apps.Count(static a => a.IsMissing);

        // Rebuild Categories
        var catGroups = _catalog.Apps
            .GroupBy(static a => string.IsNullOrWhiteSpace(a.Category) ? "General" : a.Category.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(static g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Categories.Clear();
        foreach (var g in catGroups)
        {
            Categories.Add(new CategoryNavItem
            {
                Name = g.Key,
                Count = g.Count(),
                IsActive = string.Equals(ActiveCategoryFilter, g.Key, StringComparison.OrdinalIgnoreCase)
            });
        }

        // Rebuild Scan Sources
        ScanSources.Clear();
        foreach (var src in _catalog.Sources)
        {
            ScanSources.Add(new ScanSourceItemViewModel(src)
            {
                IsActive = string.Equals(ActiveSourceIdFilter, src.Id, StringComparison.OrdinalIgnoreCase)
            });
        }

        // Query Displayed Apps (1 notifikasi tunggal agar layout tidak patah-patah)
        var filtered = _catalog.QueryApps(SearchQuery, ActiveNavFilter, ActiveCategoryFilter, ActiveSourceIdFilter);
        var nextDisplayed = new List<AppCardViewModel>(filtered.Count);
        foreach (var entry in filtered)
        {
            var bmp = _iconService.LoadAppIcon(entry);
            nextDisplayed.Add(new AppCardViewModel(entry, bmp));
        }
        DisplayedApps = nextDisplayed;

        UpdateActiveViewTitle();
        NotifyNavProperties();
        RefreshMiniApps();
        Dock?.RefreshDockApps();
        InstalledApps?.SyncAllCatalogStates();
        Launchpad?.RefreshItems();
        StatusSummary = $"{DisplayedApps.Count} shown / {TotalAppsCount} total · {ScanSources.Count} source(s)";
        TrayMenuRefreshRequested?.Invoke();
    }

    // Pembaruan ringan khusus saat mengetik di SearchBox: tidak menyentuh Dock, Launchpad, InstalledApps, maupun Tray Menu
    private void RefreshDisplayedAppsOnly()
    {
        var filtered = _catalog.QueryApps(SearchQuery, ActiveNavFilter, ActiveCategoryFilter, ActiveSourceIdFilter);
        var nextDisplayed = new List<AppCardViewModel>(filtered.Count);
        foreach (var entry in filtered)
        {
            var bmp = _iconService.LoadAppIcon(entry);
            nextDisplayed.Add(new AppCardViewModel(entry, bmp));
        }
        DisplayedApps = nextDisplayed;
        OnPropertyChanged(nameof(HasDisplayedApps));
        OnPropertyChanged(nameof(ShowEmptyState));
        StatusSummary = $"{DisplayedApps.Count} shown / {TotalAppsCount} total · {ScanSources.Count} source(s)";
    }

    public void RefreshMiniApps()
    {
        var items = _catalog.QueryApps(MiniSearchQuery, "All", null, null);
        MiniApps.Clear();
        foreach (var entry in items)
        {
            var bmp = _iconService.LoadAppIcon(entry);
            MiniApps.Add(new AppCardViewModel(entry, bmp));
        }

        OnPropertyChanged(nameof(HasMiniApps));
        OnPropertyChanged(nameof(ShowMiniEmptyState));
        OnPropertyChanged(nameof(MiniStatusText));
    }

    private void UpdateActiveViewTitle()
    {
        if (!string.IsNullOrWhiteSpace(ActiveSourceIdFilter))
        {
            var src = _catalog.Sources.FirstOrDefault(s => string.Equals(s.Id, ActiveSourceIdFilter, StringComparison.OrdinalIgnoreCase));
            ActiveViewTitle = src is null ? "Scan Source" : $"Source: {src.Name}";
        }
        else if (!string.IsNullOrWhiteSpace(ActiveCategoryFilter))
        {
            ActiveViewTitle = $"Category: {ActiveCategoryFilter}";
        }
        else
        {
            ActiveViewTitle = ActiveNavFilter switch
            {
                "Pinned" => "Pinned Applications",
                "Recent" => "Recently Launched",
                "Missing" => "Missing Targets",
                _ => "All Applications"
            };
        }
    }

    private void NotifyNavProperties()
    {
        OnPropertyChanged(nameof(IsAppsWorkspaceVisible));
        OnPropertyChanged(nameof(IsAllNavActive));
        OnPropertyChanged(nameof(IsPinnedNavActive));
        OnPropertyChanged(nameof(IsRecentNavActive));
        OnPropertyChanged(nameof(IsMissingNavActive));
        OnPropertyChanged(nameof(HasDisplayedApps));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnIsDockSettingsPageActiveChanged(bool value) => NotifyNavProperties();
    partial void OnIsLaunchpadSettingsPageActiveChanged(bool value) => NotifyNavProperties();
    partial void OnIsInstalledAppsPageActiveChanged(bool value) => NotifyNavProperties();

    partial void OnSearchQueryChanged(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            _searchDebounceTimer.Stop();
            RefreshDisplayedAppsOnly();
            return;
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    partial void OnMiniSearchQueryChanged(string value) => RefreshMiniApps();

    partial void OnForceSmoothAnimationsChanged(bool value)
    {
        if (_suppressAnimationRelay) return;
        _suppressAnimationRelay = true;
        var (forceSmooth, reduced) = AnimationPolicyHelper.ApplyForceSmoothToggle(value, ReducedMotion);
        ForceSmoothAnimations = forceSmooth;
        ReducedMotion = reduced;
        _suppressAnimationRelay = false;

        _catalog.Settings.ForceSmoothAnimations = forceSmooth;
        _catalog.Settings.ReducedMotion = reduced;
        _catalog.SaveSettings();
        ApplyEffectiveAnimationState();
    }

    partial void OnReducedMotionChanged(bool value)
    {
        if (_suppressAnimationRelay) return;
        _suppressAnimationRelay = true;
        var (forceSmooth, reduced) = AnimationPolicyHelper.ApplyReducedMotionToggle(value, ForceSmoothAnimations);
        ForceSmoothAnimations = forceSmooth;
        ReducedMotion = reduced;
        _suppressAnimationRelay = false;

        _catalog.Settings.ForceSmoothAnimations = forceSmooth;
        _catalog.Settings.ReducedMotion = reduced;
        _catalog.SaveSettings();
        ApplyEffectiveAnimationState();
    }

    partial void OnAutoCheckUpdatesOnStartupChanged(bool value)
    {
        _catalog.Settings.AutoCheckUpdatesOnStartup = value;
        _catalog.SaveSettings();
    }

    public void ApplyEffectiveAnimationState()
    {
        var osEnabled = OsAnimationDetector.IsWindowsAnimationEnabled();
        var enableAnimations = AnimationPolicyHelper.ShouldEnableAnimations(ForceSmoothAnimations, ReducedMotion, osEnabled);
        AnimationStateChanged?.Invoke(enableAnimations);
    }

    // ==================== NAVIGASI & VIEW MODE ====================

    [RelayCommand]
    private void SelectNavFilter(string filter)
    {
        IsDockSettingsPageActive = false;
        IsLaunchpadSettingsPageActive = false;
        IsInstalledAppsPageActive = false;
        ActiveNavFilter = string.IsNullOrWhiteSpace(filter) ? "All" : filter;
        ActiveCategoryFilter = null;
        ActiveSourceIdFilter = null;
        RefreshUiCollections();
    }

    [RelayCommand]
    private void SelectCategory(string category)
    {
        IsDockSettingsPageActive = false;
        IsLaunchpadSettingsPageActive = false;
        IsInstalledAppsPageActive = false;
        ActiveCategoryFilter = category;
        ActiveSourceIdFilter = null;
        RefreshUiCollections();
    }

    [RelayCommand]
    private void SelectSourceFilter(string sourceId)
    {
        IsDockSettingsPageActive = false;
        IsLaunchpadSettingsPageActive = false;
        IsInstalledAppsPageActive = false;
        ActiveSourceIdFilter = sourceId;
        ActiveCategoryFilter = null;
        RefreshUiCollections();
    }

    [RelayCommand]
    private void SelectDockPage()
    {
        IsDockSettingsPageActive = true;
        IsLaunchpadSettingsPageActive = false;
        IsInstalledAppsPageActive = false;
        ActiveCategoryFilter = null;
        ActiveSourceIdFilter = null;
        foreach (var cat in Categories) cat.IsActive = false;
        foreach (var src in ScanSources) src.IsActive = false;
        NotifyNavProperties();
    }

    [RelayCommand]
    private void SelectLaunchpadPage()
    {
        IsDockSettingsPageActive = false;
        IsLaunchpadSettingsPageActive = true;
        IsInstalledAppsPageActive = false;
        ActiveCategoryFilter = null;
        ActiveSourceIdFilter = null;
        foreach (var cat in Categories) cat.IsActive = false;
        foreach (var src in ScanSources) src.IsActive = false;
        NotifyNavProperties();
    }

    [RelayCommand]
    private void SelectInstalledAppsPage()
    {
        IsDockSettingsPageActive = false;
        IsLaunchpadSettingsPageActive = false;
        IsInstalledAppsPageActive = true;
        ActiveCategoryFilter = null;
        ActiveSourceIdFilter = null;
        foreach (var cat in Categories) cat.IsActive = false;
        foreach (var src in ScanSources) src.IsActive = false;
        NotifyNavProperties();
        InstalledApps.EnsureLoaded();
    }

    [RelayCommand]
    private void SetGridView()
    {
        IsGridView = true;
        _catalog.Settings.ViewMode = AppViewMode.Grid;
        _catalog.SaveSettings();
    }

    [RelayCommand]
    private void SetListView()
    {
        IsGridView = false;
        _catalog.Settings.ViewMode = AppViewMode.List;
        _catalog.SaveSettings();
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarVisible = !IsSidebarVisible;
        _catalog.Settings.SidebarCollapsed = !IsSidebarVisible;
        _catalog.SaveSettings();
    }

    [RelayCommand]
    private void ToggleLiveLogs()
    {
        IsLiveLogsVisible = !IsLiveLogsVisible;
        _catalog.Settings.ShowLiveLogs = IsLiveLogsVisible;
        _catalog.SaveSettings();
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    [RelayCommand]
    private void ClearLogs()
    {
        _log.Clear();
        LogEntries.Clear();
    }

    // ==================== LAUNCH & APP ACTIONS ====================

    [RelayCommand]
    private void LaunchApp(AppCardViewModel? card)
    {
        if (card is null) return;
        ExecuteLaunch(card.Model, forceAdmin: false, fromMiniLauncher: false);
    }

    [RelayCommand]
    private void LaunchAppAsAdmin(AppCardViewModel? card)
    {
        if (card is null) return;
        ExecuteLaunch(card.Model, forceAdmin: true, fromMiniLauncher: false);
    }

    [RelayCommand]
    private void LaunchMiniApp(AppCardViewModel? card)
    {
        if (card is null) return;
        HideMiniLauncherRequested?.Invoke();
        MiniSearchQuery = string.Empty;
        ExecuteLaunch(card.Model, forceAdmin: false, fromMiniLauncher: true);
    }

    [RelayCommand]
    private void LaunchFirstMiniApp()
    {
        var first = MiniApps.FirstOrDefault();
        if (first is not null)
        {
            LaunchMiniApp(first);
        }
    }

    [RelayCommand]
    private void ClearMiniSearch() => MiniSearchQuery = string.Empty;

    [RelayCommand]
    private void OpenMiniLauncher() => ToggleMiniLauncherRequested?.Invoke();

    [RelayCommand]
    private void OpenFullFromMini()
    {
        HideMiniLauncherRequested?.Invoke();
        OpenFullFromMiniRequested?.Invoke();
    }

    public void LaunchEntryById(string appId)
    {
        var entry = _catalog.Apps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            ExecuteLaunch(entry, forceAdmin: false, fromMiniLauncher: false);
        }
    }

    private void ExecuteLaunch(AppEntry entry, bool forceAdmin, bool fromMiniLauncher)
    {
        var result = _launcher.Launch(entry, forceAdmin);
        _catalog.SaveAll();
        RefreshUiCollections();

        if (result.Success)
        {
            _log.Success("Launch", result.Message);
            if (!fromMiniLauncher && _catalog.Settings.HideOnLaunch)
            {
                HideToTrayRequested?.Invoke();
            }
        }
        else
        {
            _log.Error("Launch", result.Message);
            ShowToast("Launch Failed", result.Message, AppLogLevel.Error);
        }
    }

    private void ExecuteLaunchInstalledApp(InstalledWindowsApp app)
    {
        var result = _launcher.LaunchAdHoc(
            app.Name,
            app.TargetPath,
            app.OriginPath,
            app.Arguments,
            app.WorkingDirectory,
            app.TargetKind);
        if (result.Success)
        {
            _log.Success("Launchpad", result.Message);
        }
        else
        {
            _log.Error("Launchpad", result.Message);
            ShowToast("Launch Failed", result.Message, AppLogLevel.Error);
        }
    }

    [RelayCommand]
    private void TogglePin(AppCardViewModel? card)
    {
        if (card is null) return;
        card.Model.IsPinned = !card.Model.IsPinned;
        _catalog.SaveAll();
        RefreshUiCollections();
    }

    [RelayCommand]
    private void OpenAppFolder(AppCardViewModel? card)
    {
        if (card is null) return;
        _launcher.OpenContainingFolder(card.Model);
    }

    [RelayCommand]
    private void MoveAppUp(AppCardViewModel? card)
    {
        if (card is null) return;
        if (_catalog.MoveAppByOffset(card.Id, -1))
        {
            RefreshUiCollections();
        }
    }

    [RelayCommand]
    private void MoveAppDown(AppCardViewModel? card)
    {
        if (card is null) return;
        if (_catalog.MoveAppByOffset(card.Id, 1))
        {
            RefreshUiCollections();
        }
    }

    public void ReorderAppCards(string draggedId, string targetId)
    {
        if (_catalog.ReorderApp(draggedId, targetId))
        {
            RefreshUiCollections();
            _log.Info("Catalog", "Updated custom card order.");
        }
    }

    [RelayCommand]
    private void RequestDeleteApp(AppCardViewModel? card)
    {
        if (card is null) return;
        OpenConfirmModal(
            "Remove Application",
            $"Remove '{card.Name}' from AppDock? The original file on disk will NOT be deleted.",
            "Remove",
            () =>
            {
                _catalog.RemoveApp(card.Id);
                RefreshUiCollections();
                _log.Info("Catalog", $"Removed '{card.Name}' from launcher.");
                ShowToast("Removed", $"'{card.Name}' removed from AppDock.", AppLogLevel.Info);
            });
    }

    // ==================== DRAG & DROP UNIVERSAL ====================

    public void HandleDroppedPaths(IReadOnlyList<string> paths)
    {
        IsDragOver = false;
        if (paths.Count == 0) return;

        var files = new List<string>();
        var folders = new List<string>();

        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                folders.Add(path);
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
        }

        var addedFiles = 0;
        var unsupportedFiles = 0;
        foreach (var file in files)
        {
            if (!ShortcutResolverService.IsSupportedFile(file))
            {
                unsupportedFiles++;
                continue;
            }

            var entry = _catalog.AddOrUpdateFromFile(file, ActiveCategoryFilter ?? "General");
            if (entry is not null)
            {
                addedFiles++;
            }
        }

        if (addedFiles > 0)
        {
            _catalog.SaveAll();
            RefreshUiCollections();
            _log.Success("Drop", $"Added/updated {addedFiles} shortcut(s) via Drag & Drop.");
            ShowToast("Shortcuts Added", $"Added {addedFiles} application(s) to AppDock.", AppLogLevel.Success);
        }

        if (unsupportedFiles > 0 && addedFiles == 0 && folders.Count == 0)
        {
            ShowToast("Unsupported File", "Supported targets: .exe, .lnk, .bat, .cmd, .ps1, .url, or folders.", AppLogLevel.Warning);
        }

        // Jika folder di-drop, tanyakan apakah mau Batch Folder Auto-Scan atau Single App Folder
        if (folders.Count == 1)
        {
            _pendingDropFolderPath = folders[0];
            DropFolderDisplayPath = folders[0];
            IsDropFolderModalOpen = true;
        }
        else if (folders.Count > 1)
        {
            // Multi-folder drop langsung didaftarkan sebagai Batch Auto-Scan agar cepat
            _ = AddMultipleDroppedBatchFoldersAsync(folders);
        }
    }

    private async Task AddMultipleDroppedBatchFoldersAsync(IReadOnlyList<string> folders)
    {
        var totalAdded = 0;
        IsBusyScanning = true;
        try
        {
            await Task.Run(() =>
            {
                foreach (var folder in folders)
                {
                    var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    var src = new ScanSource
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? folder : name,
                        FolderPath = folder,
                        Mode = ScanSourceMode.BatchFolder,
                        MaxDepth = 3,
                        AutoWatch = true,
                        AutoCategoryFromSubfolder = true,
                        DefaultCategory = string.IsNullOrWhiteSpace(name) ? "Portable" : name
                    };
                    _catalog.AddOrUpdateSource(src);
                    var summary = _catalog.RescanSource(src);
                    totalAdded += summary.Added;
                }
            });
        }
        finally
        {
            IsBusyScanning = false;
        }

        _watcher.SyncWatchers(_catalog.Sources);
        RefreshUiCollections();
        ShowToast("Batch Folders Added", $"Registered {folders.Count} folder(s) and discovered {totalAdded} app(s).", AppLogLevel.Success);
    }

    [RelayCommand]
    private void ChooseDropFolderAsBatch()
    {
        var path = _pendingDropFolderPath;
        IsDropFolderModalOpen = false;
        if (string.IsNullOrWhiteSpace(path)) return;
        OpenNewSourceModal(ScanSourceMode.BatchFolder, path);
    }

    [RelayCommand]
    private void ChooseDropFolderAsSingle()
    {
        var path = _pendingDropFolderPath;
        IsDropFolderModalOpen = false;
        if (string.IsNullOrWhiteSpace(path)) return;
        OpenNewSourceModal(ScanSourceMode.SingleFolder, path);
    }

    [RelayCommand]
    private void CloseDropFolderModal() => IsDropFolderModalOpen = false;

    // ==================== ADD / EDIT APPLICATION MODAL ====================

    [RelayCommand]
    private void OpenAddAppModal()
    {
        _editingAppId = null;
        EditModalTitle = "Add Application";
        EditAppName = string.Empty;
        EditAppTargetPath = string.Empty;
        EditAppArguments = string.Empty;
        EditAppWorkingDir = string.Empty;
        EditAppCategory = ActiveCategoryFilter ?? "General";
        EditAppTags = string.Empty;
        EditAppDescription = string.Empty;
        EditAppCustomIconPath = string.Empty;
        EditAppRunAsAdmin = false;
        EditAppPinned = false;
        EditAppWindowMode = LaunchWindowMode.Normal;
        IsEditAppModalOpen = true;
    }

    [RelayCommand]
    private void OpenEditAppModal(AppCardViewModel? card)
    {
        if (card is null) return;
        var m = card.Model;
        _editingAppId = m.Id;
        EditModalTitle = $"Edit — {m.Name}";
        EditAppName = m.Name;
        EditAppTargetPath = m.TargetPath;
        EditAppArguments = m.Arguments;
        EditAppWorkingDir = m.WorkingDirectory;
        EditAppCategory = string.IsNullOrWhiteSpace(m.Category) ? "General" : m.Category;
        EditAppTags = string.Join(", ", m.Tags);
        EditAppDescription = m.Description;
        EditAppCustomIconPath = m.CustomIconPath;
        EditAppRunAsAdmin = m.RunAsAdmin;
        EditAppPinned = m.IsPinned;
        EditAppWindowMode = m.WindowMode;
        IsEditAppModalOpen = true;
    }

    public void PopulateEditAppFromPickedFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        var resolved = _resolver.Resolve(filePath);
        if (string.IsNullOrWhiteSpace(EditAppName))
        {
            EditAppName = resolved.DisplayName;
        }
        EditAppTargetPath = resolved.TargetPath;
        if (string.IsNullOrWhiteSpace(EditAppArguments))
        {
            EditAppArguments = resolved.Arguments;
        }
        if (string.IsNullOrWhiteSpace(EditAppWorkingDir))
        {
            EditAppWorkingDir = resolved.WorkingDirectory;
        }
    }

    [RelayCommand]
    private void SaveEditAppModal()
    {
        if (string.IsNullOrWhiteSpace(EditAppTargetPath))
        {
            ShowToast("Validation", "Target path or URL is required.", AppLogLevel.Warning);
            return;
        }

        var existing = _editingAppId is not null
            ? _catalog.Apps.FirstOrDefault(a => string.Equals(a.Id, _editingAppId, StringComparison.OrdinalIgnoreCase))
            : null;

        var entry = existing ?? new AppEntry();
        var oldIcon = entry.CustomIconPath;
        var oldTarget = entry.TargetPath;

        var fallbackName = PortableStorageService.IsWebOrUri(EditAppTargetPath)
            ? EditAppTargetPath
            : ShortcutResolverService.CleanDisplayName(Path.GetFileNameWithoutExtension(EditAppTargetPath));

        entry.Name = string.IsNullOrWhiteSpace(EditAppName) ? fallbackName : EditAppName.Trim();
        entry.TargetPath = EditAppTargetPath.Trim();
        entry.Arguments = EditAppArguments.Trim();
        entry.WorkingDirectory = EditAppWorkingDir.Trim();
        entry.Category = string.IsNullOrWhiteSpace(EditAppCategory) ? "General" : EditAppCategory.Trim();
        entry.Tags = EditAppTags
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        entry.Description = EditAppDescription.Trim();
        entry.CustomIconPath = EditAppCustomIconPath.Trim();
        entry.RunAsAdmin = EditAppRunAsAdmin;
        entry.IsPinned = EditAppPinned;
        entry.WindowMode = EditAppWindowMode;
        entry.TargetKind = PortableStorageService.IsWebOrUri(entry.TargetPath)
            ? LaunchTargetKind.InternetShortcut
            : ShortcutResolverService.ClassifyExtension(entry.TargetPath);

        if (!string.Equals(oldIcon, entry.CustomIconPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(oldTarget, entry.TargetPath, StringComparison.OrdinalIgnoreCase))
        {
            _iconService.InvalidateEntryIcon(entry);
        }

        _catalog.UpdateApp(entry);
        IsEditAppModalOpen = false;
        RefreshUiCollections();
        _log.Success("Catalog", $"Saved application '{entry.Name}'.");
        ShowToast("Saved", $"'{entry.Name}' saved.", AppLogLevel.Success);
    }

    [RelayCommand]
    private void CloseEditAppModal() => IsEditAppModalOpen = false;

    // ==================== SCAN SOURCES (BATCH & SINGLE) ====================

    [RelayCommand]
    private void OpenAddBatchSourceModal() => OpenNewSourceModal(ScanSourceMode.BatchFolder, string.Empty);

    [RelayCommand]
    private void OpenAddSingleSourceModal() => OpenNewSourceModal(ScanSourceMode.SingleFolder, string.Empty);

    public void OpenNewSourceModal(ScanSourceMode mode, string initialPath)
    {
        _editingSourceId = null;
        SourceIsBatchMode = mode == ScanSourceMode.BatchFolder;
        SourceModalTitle = SourceIsBatchMode ? "Add Batch Folder (Auto-Scan)" : "Add Single App Folder";
        SourceFolderPath = initialPath;
        var folderName = string.IsNullOrWhiteSpace(initialPath)
            ? string.Empty
            : Path.GetFileName(initialPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        SourceName = folderName;
        SourceMaxDepth = SourceIsBatchMode ? 3 : 2;
        SourceIncludeExe = true;
        SourceIncludeLnk = true;
        SourceIncludeBatCmd = true;
        SourceIncludePs1 = true;
        SourceIncludeUrl = true;
        SourceAutoWatch = SourceIsBatchMode;
        SourceAutoCategory = SourceIsBatchMode;
        SourceDefaultCategory = string.IsNullOrWhiteSpace(folderName) ? "Portable" : folderName;
        IsSourceModalOpen = true;
    }

    [RelayCommand]
    private void OpenEditSourceModal(ScanSourceItemViewModel? item)
    {
        if (item is null) return;
        var m = item.Model;
        _editingSourceId = m.Id;
        SourceIsBatchMode = m.Mode == ScanSourceMode.BatchFolder;
        SourceModalTitle = $"Edit Source — {m.Name}";
        SourceName = m.Name;
        SourceFolderPath = _storage.ResolveRuntimePath(m.FolderPath);
        SourceMaxDepth = Math.Clamp(m.MaxDepth, 1, 4);
        SourceIncludeExe = m.IncludeExe;
        SourceIncludeLnk = m.IncludeLnk;
        SourceIncludeBatCmd = m.IncludeBatCmd;
        SourceIncludePs1 = m.IncludePs1;
        SourceIncludeUrl = m.IncludeUrl;
        SourceAutoWatch = m.AutoWatch;
        SourceAutoCategory = m.AutoCategoryFromSubfolder;
        SourceDefaultCategory = string.IsNullOrWhiteSpace(m.DefaultCategory) ? "Portable" : m.DefaultCategory;
        IsSourceModalOpen = true;
    }

    public void SetPickedSourceFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        SourceFolderPath = folderPath;
        var folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(SourceName) && !string.IsNullOrWhiteSpace(folderName))
        {
            SourceName = folderName;
        }
        if ((string.IsNullOrWhiteSpace(SourceDefaultCategory) || SourceDefaultCategory == "Portable") &&
            !string.IsNullOrWhiteSpace(folderName))
        {
            SourceDefaultCategory = folderName;
        }
    }

    [RelayCommand]
    private async Task SaveAndScanSourceAsync()
    {
        var resolvedDir = _storage.ResolveRuntimePath(SourceFolderPath);
        if (string.IsNullOrWhiteSpace(resolvedDir) || !Directory.Exists(resolvedDir))
        {
            ShowToast("Invalid Folder", "Please select an existing folder path.", AppLogLevel.Warning);
            return;
        }

        var folderName = Path.GetFileName(resolvedDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var source = new ScanSource
        {
            Id = _editingSourceId ?? Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(SourceName) ? folderName : SourceName.Trim(),
            FolderPath = resolvedDir,
            Mode = SourceIsBatchMode ? ScanSourceMode.BatchFolder : ScanSourceMode.SingleFolder,
            MaxDepth = Math.Clamp(SourceMaxDepth, 1, 4),
            IncludeExe = SourceIncludeExe,
            IncludeLnk = SourceIncludeLnk,
            IncludeBatCmd = SourceIncludeBatCmd,
            IncludePs1 = SourceIncludePs1,
            IncludeUrl = SourceIncludeUrl,
            AutoWatch = SourceAutoWatch,
            AutoCategoryFromSubfolder = SourceAutoCategory,
            DefaultCategory = string.IsNullOrWhiteSpace(SourceDefaultCategory) ? "Portable" : SourceDefaultCategory.Trim(),
            Enabled = true
        };

        IsSourceModalOpen = false;
        IsBusyScanning = true;

        try
        {
            var candidates = await Task.Run(() => _scanner.ScanFolder(source, _catalog.Settings.CustomIgnorePatterns));
            if (candidates.Count == 0)
            {
                _catalog.AddOrUpdateSource(source);
                _watcher.SyncWatchers(_catalog.Sources);
                RefreshUiCollections();
                _log.Warning("Scanner", $"No supported applications found in '{resolvedDir}'.");
                ShowToast("No Apps Found", $"Registered '{source.Name}', but no matching executables/scripts were found.", AppLogLevel.Warning);
                return;
            }

            // Pada Single Folder dengan > 1 kandidat, buka Quick Picker agar user bisa centang yang diinginkan
            if (source.Mode == ScanSourceMode.SingleFolder && candidates.Count > 1)
            {
                _pendingPickerSource = source;
                QuickPickerTitle = $"Select Apps from '{source.Name}'";
                QuickPickerSubtitle = $"{candidates.Count} candidate(s) detected in {resolvedDir}. Top candidate is pre-selected.";
                PickerCandidates.Clear();
                foreach (var c in candidates)
                {
                    PickerCandidates.Add(new ScanCandidateItemViewModel(c));
                }
                IsQuickPickerModalOpen = true;
                return;
            }

            _catalog.AddOrUpdateSource(source);
            var summary = _catalog.ApplyCandidates(source, candidates, markUnseenMissing: true);
            _watcher.SyncWatchers(_catalog.Sources);
            RefreshUiCollections();
            _log.Success("Scanner", $"Added source '{source.Name}': +{summary.Added} new, {summary.Updated} updated.");
            ShowToast("Scan Complete", $"'{source.Name}': +{summary.Added} added, {summary.Updated} synced.", AppLogLevel.Success);
        }
        finally
        {
            IsBusyScanning = false;
        }
    }

    [RelayCommand]
    private void CloseSourceModal() => IsSourceModalOpen = false;

    [RelayCommand]
    private void ConfirmQuickPicker()
    {
        if (_pendingPickerSource is null)
        {
            IsQuickPickerModalOpen = false;
            return;
        }

        var selected = PickerCandidates.Select(static vm => vm.Model).ToList();
        _catalog.AddOrUpdateSource(_pendingPickerSource);
        var summary = _catalog.ApplyCandidates(_pendingPickerSource, selected, markUnseenMissing: true);
        var srcName = _pendingPickerSource.Name;
        _pendingPickerSource = null;
        IsQuickPickerModalOpen = false;

        _watcher.SyncWatchers(_catalog.Sources);
        RefreshUiCollections();
        _log.Success("Scanner", $"Imported from '{srcName}': +{summary.Added} added, {summary.Updated} synced.");
        ShowToast("Apps Added", $"Added {summary.Added} application(s) from '{srcName}'.", AppLogLevel.Success);
    }

    [RelayCommand]
    private void SelectAllPickerCandidates()
    {
        foreach (var item in PickerCandidates) item.IsSelected = true;
    }

    [RelayCommand]
    private void SelectNonePickerCandidates()
    {
        foreach (var item in PickerCandidates) item.IsSelected = false;
    }

    [RelayCommand]
    private void CloseQuickPicker()
    {
        _pendingPickerSource = null;
        IsQuickPickerModalOpen = false;
    }

    [RelayCommand]
    private async Task RescanSingleSourceAsync(ScanSourceItemViewModel? item)
    {
        if (item is null || IsBusyScanning) return;
        IsBusyScanning = true;
        try
        {
            var candidates = await Task.Run(() => _catalog.ScanSourceCandidates(item.Model));
            var summary = _catalog.ApplyRescanCandidates(item.Model, candidates);
            _iconService.ClearEntryFastCache();
            RefreshUiCollections();
            ShowToast("Source Rescanned", $"'{item.Name}': +{summary.Added} added, {summary.Updated} synced.", AppLogLevel.Success);
        }
        finally
        {
            IsBusyScanning = false;
        }
    }

    [RelayCommand]
    private Task RescanAllSourcesCommandAsync() => RescanAllSourcesAsync(silent: false);

    public async Task RescanAllSourcesAsync(bool silent = false)
    {
        if (IsBusyScanning) return;
        if (_catalog.Sources.Count == 0)
        {
            if (!silent)
            {
                ShowToast("No Sources", "Add a Batch or Single folder source first.", AppLogLevel.Info);
            }
            return;
        }

        IsBusyScanning = true;
        try
        {
            var enabledSources = _catalog.Sources.Where(static s => s.Enabled).ToList();
            var scannedResults = await Task.Run(() =>
            {
                var list = new List<(ScanSource Source, IReadOnlyList<ScanCandidate>? Candidates)>(enabledSources.Count);
                foreach (var src in enabledSources)
                {
                    list.Add((src, _catalog.ScanSourceCandidates(src)));
                }
                return list;
            });

            var addedTotal = 0;
            var syncedTotal = 0;
            foreach (var (src, candidates) in scannedResults)
            {
                var s = _catalog.ApplyRescanCandidates(src, candidates);
                addedTotal += s.Added;
                syncedTotal += s.Updated;
            }

            _iconService.ClearEntryFastCache();
            RefreshUiCollections();
            if (!silent)
            {
                ShowToast("Rescan Complete", $"Scanned {_catalog.Sources.Count} source(s): +{addedTotal} added, {syncedTotal} synced.", AppLogLevel.Success);
            }
        }
        finally
        {
            IsBusyScanning = false;
        }
    }

    [RelayCommand]
    private void RequestRemoveSource(ScanSourceItemViewModel? item)
    {
        if (item is null) return;
        OpenConfirmModal(
            "Remove Scan Source",
            $"Remove source '{item.Name}' and its auto-discovered entries from AppDock? Your files on disk remain untouched.",
            "Remove Source",
            () =>
            {
                if (string.Equals(ActiveSourceIdFilter, item.Id, StringComparison.OrdinalIgnoreCase))
                {
                    ActiveSourceIdFilter = null;
                }
                _catalog.RemoveSource(item.Id, alsoRemoveApps: true);
                _watcher.SyncWatchers(_catalog.Sources);
                RefreshUiCollections();
                _log.Info("Scanner", $"Removed scan source '{item.Name}'.");
                ShowToast("Source Removed", $"'{item.Name}' removed.", AppLogLevel.Info);
            });
    }

    // ==================== SETTINGS & ABOUT & UPDATE ====================

    [RelayCommand]
    private void OpenSettingsModal() => IsSettingsModalOpen = true;

    [RelayCommand]
    private void CloseSettingsModal() => IsSettingsModalOpen = false;

    [RelayCommand]
    private void SaveSettingsModal()
    {
        var s = _catalog.Settings;
        s.MinimizeToTray = MinimizeToTray;
        s.CloseToTray = CloseToTray;
        s.StartMinimized = StartMinimized;
        s.HideOnLaunch = HideOnLaunch;
        s.GlobalHotkeyEnabled = GlobalHotkeyEnabled;
        s.GlobalHotkeyGesture = string.IsNullOrWhiteSpace(GlobalHotkeyGesture) ? "Alt+Space" : GlobalHotkeyGesture.Trim();
        s.GlobalHotkeyTarget = GlobalHotkeyTarget;
        s.PreferRelativePaths = PreferRelativePaths;
        s.RescanSourcesOnStartup = RescanSourcesOnStartup;
        s.AutoCheckUpdatesOnStartup = AutoCheckUpdatesOnStartup;
        s.ForceSmoothAnimations = ForceSmoothAnimations;
        s.ReducedMotion = ReducedMotion;
        s.CustomIgnorePatterns = CustomIgnorePatternsText
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _catalog.SaveSettings();
        ApplyEffectiveAnimationState();
        HotkeyConfigChanged?.Invoke(s.GlobalHotkeyEnabled, s.GlobalHotkeyGesture);
        IsSettingsModalOpen = false;
        _log.Success("Settings", "Saved portable settings to data/settings.json.");
        ShowToast("Settings Saved", "Configuration updated.", AppLogLevel.Success);
    }

    [RelayCommand]
    private void OpenAboutModal() => IsAboutModalOpen = true;

    [RelayCommand]
    private void CloseAboutModal() => IsAboutModalOpen = false;

    [RelayCommand]
    private Task CheckForUpdatesCommandAsync() => CheckForUpdatesAsync(silentIfUpToDate: false);

    public async Task CheckForUpdatesAsync(bool silentIfUpToDate = false)
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        UpdateStatusMessage = "Checking GitHub Releases...";

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(AppVersionInfo.CurrentVersion);
            _latestUpdateResult = result;
            UpdateStatusMessage = result.Message;
            CanSelfUpdate = result.CanSelfUpdate;
            HasReleaseUrl = !string.IsNullOrWhiteSpace(result.ReleaseUrl);
            HasUpdateBadge = result.UpdateAvailable;

            if (result.UpdateAvailable)
            {
                _log.Success("Update", result.Message);
                ShowToast("Update Available", result.Message, AppLogLevel.Success);
            }
            else if (!silentIfUpToDate)
            {
                ShowToast("Application Update", result.Message, result.Success ? AppLogLevel.Info : AppLogLevel.Warning);
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task UpdateAndRestartAsync()
    {
        if (IsUpdatingApp || _latestUpdateResult is null || !_latestUpdateResult.CanSelfUpdate)
        {
            return;
        }

        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
        {
            ShowToast("Update Failed", "Cannot determine current AppDock executable path.", AppLogLevel.Error);
            return;
        }

        IsUpdatingApp = true;
        try
        {
            var progress = new Progress<string>(msg => UpdateStatusMessage = msg);
            var stagedExe = await _updateService.DownloadAndVerifyUpdateAsync(
                _latestUpdateResult,
                _storage.UpdatesDir,
                progress);

            UpdateStatusMessage = "Applying update and restarting...";
            _log.Success("Update", $"Downloaded & verified v{_latestUpdateResult.LatestVersion}. Restarting...");

            // Luncurkan updater terlebih dahulu; hanya lepaskan single-instance mutex setelah updater dipastikan berjalan
            GitHubUpdateService.LaunchSelfReplaceUpdater(_storage.UpdatesDir, Environment.ProcessId, currentExe, stagedExe);
            Program.ReleaseInstanceGuard();
            RestartForUpdateRequested?.Invoke();
        }
        catch (Exception ex)
        {
            UpdateStatusMessage = $"Update failed: {ex.Message}";
            _log.Error("Update", ex.Message);
            ShowToast("Update Failed", ex.Message, AppLogLevel.Error);
        }
        finally
        {
            IsUpdatingApp = false;
        }
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        if (!string.IsNullOrWhiteSpace(_latestUpdateResult?.ReleaseUrl))
        {
            ProcessLauncherService.OpenExternalUrl(_latestUpdateResult.ReleaseUrl);
        }
    }

    [RelayCommand]
    private void OpenExternalLink(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            ProcessLauncherService.OpenExternalUrl(url);
        }
    }

    [RelayCommand]
    private void OpenRuntimeFolder(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            ProcessLauncherService.OpenFolder(path);
        }
    }

    [RelayCommand]
    private void TriggerFocusSearch() => FocusSearchRequested?.Invoke();

    [RelayCommand]
    private void TriggerShowWindow() => ShowWindowRequested?.Invoke();

    [RelayCommand]
    private void TriggerExitApp() => ExitAppRequested?.Invoke();

    // ==================== CONFIRM & TOAST ====================

    private void OpenConfirmModal(string title, string message, string primaryText, Action onConfirmed)
    {
        ConfirmTitle = title;
        ConfirmMessage = message;
        ConfirmPrimaryText = primaryText;
        _pendingConfirmAction = onConfirmed;
        IsConfirmModalOpen = true;
    }

    [RelayCommand]
    private void AcceptConfirmModal()
    {
        var act = _pendingConfirmAction;
        _pendingConfirmAction = null;
        IsConfirmModalOpen = false;
        act?.Invoke();
    }

    [RelayCommand]
    private void CancelConfirmModal()
    {
        _pendingConfirmAction = null;
        IsConfirmModalOpen = false;
    }

    public void ShowToast(string title, string message, AppLogLevel level = AppLogLevel.Info)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var toast = new ToastItemViewModel { Title = title, Message = message, Level = level };
            Toasts.Add(toast);
            while (Toasts.Count > 4)
            {
                Toasts.RemoveAt(0);
            }

            _ = Task.Delay(3800).ContinueWith(_ =>
            {
                Dispatcher.UIThread.Post(() => Toasts.Remove(toast));
            });
        });
    }

    [RelayCommand]
    private void DismissToast(ToastItemViewModel? toast)
    {
        if (toast is not null)
        {
            Toasts.Remove(toast);
        }
    }

    private void OnLogEntryAdded(LogEntry entry)
    {
        Dispatcher.UIThread.Post(() =>
        {
            LogEntries.Add(entry);
            while (LogEntries.Count > 300)
            {
                LogEntries.RemoveAt(0);
            }
        });
    }

    private void OnCorruptStorageFileDetected(string filePath, string backupPath, string errorMessage)
    {
        var fileName = Path.GetFileName(filePath);
        var backupName = string.IsNullOrWhiteSpace(backupPath) ? "none" : Path.GetFileName(backupPath);
        ShowToast(
            "Corrupt Data Detected",
            $"'{fileName}' could not be read (backup: {backupName}). Check Logs for details.",
            AppLogLevel.Warning);
    }

    private void OnWatchedSourceChanged(string sourceId)
    {
        Dispatcher.UIThread.Post(() => _ = HandleWatchedSourceChangedAsync(sourceId));
    }

    private async Task HandleWatchedSourceChangedAsync(string sourceId)
    {
        var src = _catalog.Sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.OrdinalIgnoreCase));
        if (src is null || !src.Enabled) return;

        var candidates = await Task.Run(() => _catalog.ScanSourceCandidates(src));
        // Pastikan source masih ada setelah pemindaian disk selesai
        var currentSrc = _catalog.Sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.OrdinalIgnoreCase));
        if (currentSrc is null) return;

        var summary = _catalog.ApplyRescanCandidates(currentSrc, candidates);
        _iconService.ClearEntryFastCache();
        RefreshUiCollections();
        if (summary.Added > 0)
        {
            ShowToast("Auto-Watch Sync", $"Discovered +{summary.Added} new app(s) in '{currentSrc.Name}'.", AppLogLevel.Success);
        }
    }

    public void Dispose()
    {
        _searchDebounceTimer.Stop();
        _log.EntryAdded -= OnLogEntryAdded;
        _watcher.SourceChanged -= OnWatchedSourceChanged;
        _storage.CorruptFileDetected -= OnCorruptStorageFileDetected;
        _watcher.Dispose();
        Launchpad.Dispose();
        InstalledApps.Dispose();
        Dock.Dispose();
    }
}
