using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using AppDock.App.Services;
using AppDock.App.ViewModels;
using AppDock.App.Views;
using AppDock.Core.Services;

namespace AppDock.App;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    private MiniDockWindow? _miniWindow;
    private DockWindow? _dockWindow;
    private TopStatusBarWindow? _topStatusBarWindow;
    private MainWindowViewModel? _viewModel;
    private TaskbarVisibilityService? _taskbarService;
    private TrayIcon? _trayIcon;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var storage = new PortableStorageService();
            var log = new LogService(storage.LogsDir);
            var resolver = new ShortcutResolverService();
            var scanner = new FolderScannerService(resolver);
            var catalog = new AppCatalogService(storage, resolver, scanner, log);
            var launcher = new ProcessLauncherService(storage);
            var iconService = new IconExtractionService(storage);
            var watcher = new SourceWatcherService(storage, log);
            var updateService = new GitHubUpdateService();
            var statusService = new SystemStatusService();
            _taskbarService = new TaskbarVisibilityService();
            var installedScanner = new InstalledAppsScannerService(resolver);

            // Safeguard: pastikan Top AppBar dilepas dan Windows Taskbar selalu dipulihkan jika proses keluar mendadak
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                _topStatusBarWindow?.UnregisterAppBarSafe();
                _taskbarService?.RestoreIfHidden();
            };

            _viewModel = new MainWindowViewModel(
                storage, resolver, scanner, catalog, launcher, iconService, watcher, updateService, statusService, _taskbarService, installedScanner, log);

            _mainWindow = new MainWindow(_viewModel, storage);
            _miniWindow = new MiniDockWindow(_viewModel);
            _dockWindow = new DockWindow(_viewModel.Dock);
            _topStatusBarWindow = new TopStatusBarWindow(_viewModel.Dock);
            desktop.MainWindow = _mainWindow;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _mainWindow.GlobalHotkeyTriggered += HandleGlobalHotkeyTriggered;
            _viewModel.AnimationStateChanged += enable =>
            {
                _dockWindow?.ApplyAnimationClasses(enable);
                _topStatusBarWindow?.ApplyAnimationClasses(enable);
            };
            _viewModel.ApplyEffectiveAnimationState();
            _viewModel.ToggleMiniLauncherRequested += () => _miniWindow?.TogglePopup();
            _viewModel.HideMiniLauncherRequested += () => _miniWindow?.HidePopup();
            _viewModel.OpenFullFromMiniRequested += () => _mainWindow?.RestoreFromTray();
            _viewModel.ExitAppRequested += () => ShutdownCleanly(desktop);
            _viewModel.RestartForUpdateRequested += () => ShutdownCleanly(desktop);
            _viewModel.TrayMenuRefreshRequested += RefreshTrayMenu;
            _viewModel.Dock.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DockViewModel.Enabled) or nameof(DockViewModel.StatusBarOnly) or nameof(DockViewModel.HideWindowsTaskbar))
                {
                    RefreshTrayMenu();
                }
            };

            InitializeTrayIcon(desktop);

            // Listener aktivasi instance kedua -> fokuskan jendela utama AppDock
            Program.InstanceGuard?.StartActivationListener(() =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _mainWindow?.RestoreFromTray();
                    _viewModel?.ShowToast("Already Running", "Focused existing AppDock instance.", Core.Models.AppLogLevel.Info);
                });
            });

            desktop.Exit += (_, _) =>
            {
                DisposeTrayIcon();
                _viewModel?.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            WindowIcon? icon = null;
            var uri = new Uri("avares://AppDock/Assets/icon.ico");
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                icon = new WindowIcon(stream);
            }

            _trayIcon = new TrayIcon
            {
                Icon = icon,
                ToolTipText = "AppDock — Universal Portable Launcher",
                IsVisible = true
            };

            _trayIcon.Clicked += (_, _) => _mainWindow?.ToggleVisibilityFromHotkey();

            var icons = new TrayIcons { _trayIcon };
            TrayIcon.SetIcons(this, icons);
            RefreshTrayMenu();
        }
        catch
        {
            // Tray icon opsional bila environment headless/CI
        }
    }

    private void RefreshTrayMenu()
    {
        if (_trayIcon is null || _viewModel is null) return;

        Dispatcher.UIThread.Post(() =>
        {
            var menu = new NativeMenu();

            var miniItem = new NativeMenuItem("Open Launchpad");
            miniItem.Click += (_, _) => _miniWindow?.TogglePopup();
            menu.Add(miniItem);

            var dockToggle = new NativeMenuItem(_viewModel.Dock.Enabled ? "Hide Desktop Dock" : "Show Desktop Dock");
            dockToggle.Click += (_, _) =>
            {
                _viewModel.Dock.ToggleDockEnabledCommand.Execute(null);
                RefreshTrayMenu();
            };
            menu.Add(dockToggle);

            var statusBarOnlyToggle = new NativeMenuItem(_viewModel.Dock.StatusBarOnly ? "Hide Top Status Bar Only" : "Show Top Status Bar Only");
            statusBarOnlyToggle.Click += (_, _) =>
            {
                _viewModel.Dock.ToggleStatusBarOnlyCommand.Execute(null);
                RefreshTrayMenu();
            };
            menu.Add(statusBarOnlyToggle);

            var showHide = new NativeMenuItem("Show / Hide Full AppDock");
            showHide.Click += (_, _) => _mainWindow?.ToggleVisibilityFromHotkey();
            menu.Add(showHide);

            menu.Add(new NativeMenuItemSeparator());

            var pinned = _viewModel.GetPinnedEntries();
            if (pinned.Count > 0)
            {
                var pinnedSub = new NativeMenu();
                foreach (var app in pinned.Take(12))
                {
                    var capturedId = app.Id;
                    var item = new NativeMenuItem(app.Name);
                    item.Click += (_, _) => _viewModel.LaunchEntryById(capturedId);
                    pinnedSub.Add(item);
                }

                menu.Add(new NativeMenuItem("Pinned Apps") { Menu = pinnedSub });
                menu.Add(new NativeMenuItemSeparator());
            }

            var rescan = new NativeMenuItem("Rescan All Sources");
            rescan.Click += (_, _) => _ = _viewModel.RescanAllSourcesAsync(silent: false);
            menu.Add(rescan);

            var dockSettings = new NativeMenuItem("Dock Settings...");
            dockSettings.Click += (_, _) =>
            {
                _mainWindow?.RestoreFromTray();
                _viewModel.SelectDockPageCommand.Execute(null);
            };
            menu.Add(dockSettings);

            var launchpadSettings = new NativeMenuItem("Launchpad Settings...");
            launchpadSettings.Click += (_, _) =>
            {
                _mainWindow?.RestoreFromTray();
                _viewModel.SelectLaunchpadPageCommand.Execute(null);
            };
            menu.Add(launchpadSettings);

            var installedApps = new NativeMenuItem("Windows Installed Apps...");
            installedApps.Click += (_, _) =>
            {
                _mainWindow?.RestoreFromTray();
                _viewModel.SelectInstalledAppsPageCommand.Execute(null);
            };
            menu.Add(installedApps);

            if (_taskbarService?.IsHiddenByAppDock == true)
            {
                var restoreTaskbar = new NativeMenuItem("Restore Windows Taskbar");
                restoreTaskbar.Click += (_, _) =>
                {
                    _viewModel.Dock.RestoreWindowsTaskbarCommand.Execute(null);
                    RefreshTrayMenu();
                };
                menu.Add(restoreTaskbar);
            }

            var settings = new NativeMenuItem("Settings...");
            settings.Click += (_, _) =>
            {
                _mainWindow?.RestoreFromTray();
                _viewModel.OpenSettingsModalCommand.Execute(null);
            };
            menu.Add(settings);

            menu.Add(new NativeMenuItemSeparator());

            var exit = new NativeMenuItem("Exit AppDock");
            exit.Click += (_, _) =>
            {
                if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
                {
                    ShutdownCleanly(d);
                }
            };
            menu.Add(exit);

            _trayIcon.Menu = menu;
        });
    }

    private void HandleGlobalHotkeyTriggered()
    {
        if (_viewModel is null) return;

        if (_viewModel.GlobalHotkeyTarget == Core.Models.HotkeyLaunchTarget.MiniLauncher)
        {
            _miniWindow?.TogglePopup();
        }
        else
        {
            _mainWindow?.ToggleVisibilityFromHotkey();
        }
    }

    private void ShutdownCleanly(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _taskbarService?.RestoreIfHidden();
        DisposeTrayIcon();
        _topStatusBarWindow?.ForceClose();
        _dockWindow?.ForceClose();
        _miniWindow?.ForceClose();
        _mainWindow?.ForceCloseApplication();
        desktop.Shutdown();
    }

    private void DisposeTrayIcon()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
