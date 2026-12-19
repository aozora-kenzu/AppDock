using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AppDock.App.Services;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.ViewModels;

public sealed partial class InstalledAppItemViewModel : ObservableObject
{
    public InstalledWindowsApp Model { get; }

    [ObservableProperty] private Bitmap? _iconBitmap;
    [ObservableProperty] private bool _isAdded;
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private string? _catalogAppId;

    public string Name => Model.Name;
    public string Category => Model.Category;
    public string TargetDisplay => Model.TargetPath;
    public string SourceBadge => Model.SourceBadge;
    public bool IsStoreApp => Model.IsStoreApp;
    public bool HasIcon => IconBitmap is not null;
    public bool ShowFallbackIcon => IconBitmap is null;
    public bool CanAdd => !IsAdded;
    public bool CanPinOnly => IsAdded && !IsPinned;
    public bool CanUnpin => IsAdded && IsPinned;

    public IBrush SourceBadgeBrush => IsStoreApp
        ? SolidColorBrush.Parse("#bc8cff")
        : SolidColorBrush.Parse("#58a6ff");

    public string FallbackIconName => IsStoreApp ? "windows" : "rocket";

    public InstalledAppItemViewModel(InstalledWindowsApp model)
    {
        Model = model;
    }

    public void SyncCatalogState(AppEntry? existing)
    {
        CatalogAppId = existing?.Id;
        IsAdded = existing is not null;
        IsPinned = existing?.IsPinned ?? false;
        NotifyActionProperties();
    }

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIcon));
        OnPropertyChanged(nameof(ShowFallbackIcon));
    }

    private void NotifyActionProperties()
    {
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(CanPinOnly));
        OnPropertyChanged(nameof(CanUnpin));
    }
}

// ViewModel khusus untuk halaman Windows Installed Apps (read-only discovery -> Add / Pin ke AppDock & Dock)
public sealed partial class InstalledAppsViewModel : ObservableObject, IDisposable
{
    private readonly InstalledAppsScannerService _scanner;
    private readonly AppCatalogService _catalog;
    private readonly IconExtractionService _iconService;
    private readonly Action _notifyCatalogChanged;
    private readonly Action _openDockSettings;
    private readonly Action<string, string, AppLogLevel> _showToast;
    private readonly LogService _log;

    private readonly List<InstalledAppItemViewModel> _allItems = [];
    private readonly DispatcherTimer _searchDebounceTimer;
    private CancellationTokenSource? _scanCts;
    private bool _hasScannedOnce;
    private bool _disposed;

    [ObservableProperty] private IReadOnlyList<InstalledAppItemViewModel> _filteredApps = [];
    public IReadOnlyList<InstalledAppItemViewModel> AllItems => _allItems;
    public bool HasScannedOnce => _hasScannedOnce;
    public event Action? ItemsUpdated;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _activeFilter = "All"; // All, Desktop, Store, NotAdded
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private int _totalDiscoveredCount;
    [ObservableProperty] private string _summaryText = "Click Refresh to scan installed Windows applications.";

    public bool HasFilteredApps => FilteredApps.Count > 0;
    public bool ShowEmptyState => !IsScanning && FilteredApps.Count == 0;
    public bool IsFilterAll => ActiveFilter == "All";
    public bool IsFilterDesktop => ActiveFilter == "Desktop";
    public bool IsFilterStore => ActiveFilter == "Store";
    public bool IsFilterNotAdded => ActiveFilter == "NotAdded";

    public InstalledAppsViewModel(
        InstalledAppsScannerService scanner,
        AppCatalogService catalog,
        IconExtractionService iconService,
        LogService log,
        Action notifyCatalogChanged,
        Action openDockSettings,
        Action<string, string, AppLogLevel> showToast)
    {
        _scanner = scanner;
        _catalog = catalog;
        _iconService = iconService;
        _log = log;
        _notifyCatalogChanged = notifyCatalogChanged;
        _openDockSettings = openDockSettings;
        _showToast = showToast;

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            ApplyFilter();
        };
    }

    public void EnsureLoaded()
    {
        if (!_hasScannedOnce && !IsScanning)
        {
            _ = ScanInstalledAppsAsync();
        }
        else
        {
            SyncAllCatalogStates();
        }
    }

    public void SyncAllCatalogStates()
    {
        if (_allItems.Count == 0) return;

        foreach (var item in _allItems)
        {
            var existing = _catalog.FindByTargetOrOrigin(item.Model.TargetPath, item.Model.OriginPath);
            item.SyncCatalogState(existing);
        }

        if (ActiveFilter == "NotAdded")
        {
            ApplyFilter();
        }
        else
        {
            UpdateSummaryText();
        }
    }

    [RelayCommand]
    public async Task ScanInstalledAppsAsync()
    {
        if (IsScanning || _disposed) return;

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        IsScanning = true;
        SummaryText = "Scanning Windows Start Menu & installed Store apps...";
        OnPropertyChanged(nameof(ShowEmptyState));

        try
        {
            var discovered = await Task.Run(() => _scanner.ScanInstalledApps(ct), ct);
            if (ct.IsCancellationRequested || _disposed) return;

            _hasScannedOnce = true;
            _allItems.Clear();

            foreach (var app in discovered)
            {
                var vm = new InstalledAppItemViewModel(app);
                var existing = _catalog.FindByTargetOrOrigin(app.TargetPath, app.OriginPath);
                vm.SyncCatalogState(existing);
                _allItems.Add(vm);
            }

            TotalDiscoveredCount = _allItems.Count;
            ApplyFilter();
            ItemsUpdated?.Invoke();
            _log.Info("InstalledApps", $"Discovered {_allItems.Count} installed Windows app(s).");

            // Ekstrak ikon secara asinkron di latar belakang agar UI tetap responsif
            _ = LoadIconsInBackgroundAsync([.. _allItems], ct);
        }
        catch (OperationCanceledException)
        {
            // Scan dibatalkan karena rescan baru atau keluar aplikasi
        }
        catch (Exception ex)
        {
            _log.Warning("InstalledApps", $"Failed to scan installed Windows apps: {ex.Message}");
            SummaryText = "Could not complete Windows app scan.";
        }
        finally
        {
            IsScanning = false;
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    private async Task LoadIconsInBackgroundAsync(List<InstalledAppItemViewModel> snapshot, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            foreach (var item in snapshot)
            {
                if (ct.IsCancellationRequested || _disposed) return;
                if (item.IconBitmap is not null) continue;

                var bmp = _iconService.LoadIconFromSource(item.Model.IconPath, item.Model.TargetPath);
                if (bmp is not null)
                {
                    var targetItem = item;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!_disposed)
                        {
                            targetItem.IconBitmap = bmp;
                        }
                    }, DispatcherPriority.Background);
                }
            }
        }, ct);
    }

    [RelayCommand]
    private void SetFilter(string filter)
    {
        ActiveFilter = string.IsNullOrWhiteSpace(filter) ? "All" : filter;
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterDesktop));
        OnPropertyChanged(nameof(IsFilterStore));
        OnPropertyChanged(nameof(IsFilterNotAdded));
        ApplyFilter();
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    [RelayCommand]
    private void OpenDockSettings() => _openDockSettings();

    [RelayCommand]
    private void AddToAppDock(InstalledAppItemViewModel? item)
    {
        if (item is null) return;
        AddOrPinInternal(item, pinToDock: false);
    }

    [RelayCommand]
    private void AddAndPinToDock(InstalledAppItemViewModel? item)
    {
        if (item is null) return;
        AddOrPinInternal(item, pinToDock: true);
    }

    [RelayCommand]
    private void TogglePinForAddedApp(InstalledAppItemViewModel? item)
    {
        if (item is null) return;
        var existing = _catalog.FindByTargetOrOrigin(item.Model.TargetPath, item.Model.OriginPath);
        if (existing is null)
        {
            AddOrPinInternal(item, pinToDock: true);
            return;
        }

        existing.IsPinned = !existing.IsPinned;
        _catalog.SaveAll();
        item.SyncCatalogState(existing);
        _notifyCatalogChanged();

        var msg = existing.IsPinned
            ? $"'{existing.Name}' pinned to AppDock & Desktop Dock."
            : $"'{existing.Name}' unpinned from Dock.";
        _showToast(existing.IsPinned ? "Pinned to Dock" : "Unpinned", msg, AppLogLevel.Info);
    }

    [RelayCommand]
    private void RemoveFromAppDock(InstalledAppItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.CatalogAppId)) return;
        _catalog.RemoveApp(item.CatalogAppId);
        item.SyncCatalogState(null);
        _notifyCatalogChanged();
        _showToast("Removed", $"'{item.Name}' removed from AppDock.", AppLogLevel.Info);
    }

    private void AddOrPinInternal(InstalledAppItemViewModel item, bool pinToDock)
    {
        var m = item.Model;
        var entry = _catalog.AddOrPinInstalledApp(
            m.Name,
            m.TargetPath,
            m.OriginPath,
            m.Arguments,
            m.WorkingDirectory,
            m.Category,
            m.TargetKind,
            m.IconPath,
            pinToDock,
            out var wasAdded);

        if (entry is null) return;

        item.SyncCatalogState(entry);
        _notifyCatalogChanged();

        var title = pinToDock ? "Pinned to Dock" : (wasAdded ? "Added to AppDock" : "Updated");
        var message = pinToDock
            ? $"'{entry.Name}' added and pinned to Desktop Dock & Launchpad."
            : $"'{entry.Name}' added to AppDock.";
        _log.Success("InstalledApps", message);
        _showToast(title, message, AppLogLevel.Success);
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            _searchDebounceTimer.Stop();
            ApplyFilter();
            return;
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void ApplyFilter()
    {
        IEnumerable<InstalledAppItemViewModel> query = _allItems;

        query = ActiveFilter switch
        {
            "Desktop" => query.Where(static i => !i.IsStoreApp),
            "Store" => query.Where(static i => i.IsStoreApp),
            "NotAdded" => query.Where(static i => !i.IsAdded),
            _ => query
        };

        List<InstalledAppItemViewModel> nextList;
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var q = SearchQuery.Trim();
            nextList = query
                .Select(i => (Item: i, Score: AppSearchMatcher.ScoreApp(i.Name, i.Model.TargetPath, i.Category, tags: null, query: q, includeCategory: false)))
                .Where(static x => x.Score > 0)
                .OrderByDescending(static x => x.Score)
                .ThenBy(static x => x.Item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(static x => x.Item)
                .ToList();
        }
        else
        {
            nextList = query.ToList();
        }

        FilteredApps = nextList;

        OnPropertyChanged(nameof(HasFilteredApps));
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateSummaryText();
    }

    private void UpdateSummaryText()
    {
        var addedCount = _allItems.Count(static i => i.IsAdded);
        SummaryText = $"{FilteredApps.Count} shown / {_allItems.Count} installed · {addedCount} in AppDock";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _searchDebounceTimer.Stop();
        _scanCts?.Cancel();
        _scanCts?.Dispose();
    }
}
