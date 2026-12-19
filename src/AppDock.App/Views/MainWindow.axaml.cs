using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using AppDock.App.Services;
using AppDock.App.ViewModels;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.Views;

public partial class MainWindow : Window
{
    private const string CardReorderFormat = "AppDock.CardId";

    private readonly PortableStorageService? _storage;
    private readonly GlobalHotkeyService _hotkeyService = new();
    private bool _allowRealClose;
    private PixelPoint _lastNormalPos;
    private Size _lastNormalSize = new(1240, 780);
    private string? _draggingCardId;

    public event Action? GlobalHotkeyTriggered;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel, PortableStorageService storage) : this()
    {
        _storage = storage;
        DataContext = viewModel;

        viewModel.FocusSearchRequested += FocusSearchBox;
        viewModel.HideToTrayRequested += HideToTray;
        viewModel.ShowWindowRequested += RestoreFromTray;
        viewModel.HotkeyConfigChanged += ApplyGlobalHotkey;
        viewModel.AnimationStateChanged += ApplyAnimationClasses;

        AddHandler(DragDrop.DragOverEvent, OnWindowDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnWindowDragLeave);
        AddHandler(DragDrop.DropEvent, OnWindowDrop);

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        PositionChanged += OnWindowPositionChanged;
        PropertyChanged += OnWindowPropertyChanged;
        KeyDown += OnWindowKeyDown;

        RestoreWindowState();
    }

    public void ForceCloseApplication()
    {
        _allowRealClose = true;
        SaveWindowState();
        _hotkeyService.Dispose();
        Close();
    }

    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        Topmost = true;
        Topmost = false;
        FocusSearchBox();
    }

    public void ToggleVisibilityFromHotkey()
    {
        if (IsVisible && WindowState != WindowState.Minimized && IsActive)
        {
            HideToTray();
        }
        else
        {
            RestoreFromTray();
        }
    }

    public void HideToTray()
    {
        SaveWindowState();
        Hide();
    }

    private void FocusSearchBox()
    {
        SearchBox?.Focus();
        SearchBox?.SelectAll();
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        _hotkeyService.Attach(this);
        _hotkeyService.HotkeyPressed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (GlobalHotkeyTriggered is not null)
            {
                GlobalHotkeyTriggered.Invoke();
            }
            else
            {
                ToggleVisibilityFromHotkey();
            }
        });
        ApplyGlobalHotkey(vm.GlobalHotkeyEnabled, vm.GlobalHotkeyGesture);
        vm.ApplyEffectiveAnimationState();
        vm.InitializeAsyncWorkflows();

        if (vm.StartMinimized)
        {
            HideToTray();
        }
    }

    private void ApplyGlobalHotkey(bool enabled, string gesture)
    {
        var (success, message) = _hotkeyService.Apply(enabled, gesture);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ReportHotkeyRegistrationStatus(success, message);
        }
    }

    private void ApplyAnimationClasses(bool enableAnimations)
    {
        Classes.Set("reduced-motion", !enableAnimations);
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        SaveWindowState();

        if (!_allowRealClose && DataContext is MainWindowViewModel vm && vm.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            vm.ShowToast("Running in Tray", "AppDock minimized to System Tray. Use hotkey or tray icon to reopen.", AppLogLevel.Info);
            return;
        }

        _hotkeyService.Dispose();
    }

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _lastNormalPos = Position;
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ClientSizeProperty && WindowState == WindowState.Normal && ClientSize.Width >= MinWidth && ClientSize.Height >= MinHeight)
        {
            _lastNormalSize = ClientSize;
        }
        else if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized)
        {
            if (DataContext is MainWindowViewModel vm && vm.MinimizeToTray)
            {
                Hide();
            }
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.K)
        {
            FocusSearchBox();
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.B)
        {
            vm.ToggleSidebarCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (vm.IsConfirmModalOpen) vm.CancelConfirmModalCommand.Execute(null);
            else if (vm.IsDropFolderModalOpen) vm.CloseDropFolderModalCommand.Execute(null);
            else if (vm.IsQuickPickerModalOpen) vm.CloseQuickPickerCommand.Execute(null);
            else if (vm.IsEditAppModalOpen) vm.CloseEditAppModalCommand.Execute(null);
            else if (vm.IsSourceModalOpen) vm.CloseSourceModalCommand.Execute(null);
            else if (vm.IsSettingsModalOpen) vm.CloseSettingsModalCommand.Execute(null);
            else if (vm.IsAboutModalOpen) vm.CloseAboutModalCommand.Execute(null);
            else if (!string.IsNullOrEmpty(vm.SearchQuery)) vm.SearchQuery = string.Empty;
            e.Handled = true;
        }
    }

    // ==================== TITLEBAR & WINDOW CONTROLS ====================

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        ToggleMaximize();
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.MinimizeToTray)
        {
            HideToTray();
            return;
        }
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    // ==================== DRAG & DROP UNIVERSAL + CARD REORDER ====================

    private void OnWindowDragOver(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (_draggingCardId is not null)
        {
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
            return;
        }

        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            vm.IsDragOver = true;
            e.Handled = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
    }

    private void OnWindowDragLeave(object? sender, DragEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.IsDragOver = false;
        }
    }

    private void OnWindowDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        vm.IsDragOver = false;

        if (_draggingCardId is not null)
        {
            var dragged = _draggingCardId;
            _draggingCardId = null;

            if (e.Source is Control ctrl)
            {
                var targetCard = FindAncestorCard(ctrl);
                if (targetCard is not null && !string.Equals(targetCard.Id, dragged, StringComparison.OrdinalIgnoreCase))
                {
                    vm.ReorderAppCards(dragged, targetCard.Id);
                    e.Handled = true;
                    return;
                }
            }
            return;
        }

        var files = e.DataTransfer.TryGetFiles();
        if (files is null) return;

        var localPaths = new List<string>();
        foreach (var item in files)
        {
            var local = item.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(local))
            {
                localPaths.Add(local);
            }
        }

        if (localPaths.Count > 0)
        {
            vm.HandleDroppedPaths(localPaths);
            e.Handled = true;
        }
    }

    private void OnAppCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: AppCardViewModel card } && DataContext is MainWindowViewModel vm)
        {
            vm.LaunchAppCommand.Execute(card);
            e.Handled = true;
        }
    }

    private async void OnAppCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Shift) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is not Control { DataContext: AppCardViewModel card }) return;

        _draggingCardId = card.Id;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DataFormat.Text, $"{CardReorderFormat}:{card.Id}"));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            _draggingCardId = null;
        }
    }

    private static AppCardViewModel? FindAncestorCard(Control? ctrl)
    {
        while (ctrl is not null)
        {
            if (ctrl.DataContext is AppCardViewModel card)
            {
                return card;
            }
            ctrl = ctrl.Parent as Control;
        }
        return null;
    }

    // ==================== PERSISTENSI WINDOW STATE (VALIDASI MONITOR AKTIF) ====================

    private void RestoreWindowState()
    {
        if (_storage is null) return;
        var state = _storage.LoadWindowState();

        var width = Math.Clamp(state.Width, MinWidth, 3840);
        var height = Math.Clamp(state.Height, MinHeight, 2160);
        Width = width;
        Height = height;
        _lastNormalSize = new Size(width, height);

        if (state.HasSavedPosition && IsPositionVisibleOnAnyScreen(state.X, state.Y, (int)width, (int)height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(state.X, state.Y);
            _lastNormalPos = Position;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (state.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveWindowState()
    {
        if (_storage is null) return;

        var isMax = WindowState == WindowState.Maximized;
        var pos = WindowState == WindowState.Normal ? Position : _lastNormalPos;
        var size = WindowState == WindowState.Normal && ClientSize.Width >= MinWidth && ClientSize.Height >= MinHeight
            ? ClientSize
            : _lastNormalSize;

        _storage.SaveWindowState(new WindowStateData
        {
            X = pos.X,
            Y = pos.Y,
            Width = size.Width,
            Height = size.Height,
            IsMaximized = isMax,
            HasSavedPosition = true
        });
    }

    private bool IsPositionVisibleOnAnyScreen(int x, int y, int w, int h)
    {
        try
        {
            var screens = Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                return true;
            }

            var target = new PixelRect(x, y, Math.Max(200, w), Math.Max(150, h));
            foreach (var screen in screens)
            {
                if (screen.WorkingArea.Intersects(target))
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }
}
