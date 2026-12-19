using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using AppDock.App.ViewModels;
using AppDock.Core.Models;

namespace AppDock.App.Views;

// Jendela Launchpad bergaya grid ikon 3-Tab (Start Menu Windows, Pinned Apps, All Applications)
// Mendukung 2 mode: Compact Popup & Fullscreen (gaya macOS Launchpad) dengan live-apply pengaturan
public partial class MiniDockWindow : Window
{
    private static readonly IntPtr HwndTopmost = new(-1);
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int SwShow = 5;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;

    private readonly LaunchpadViewModel _vm;
    private readonly DockViewModel? _dockVm;
    private bool _allowRealClose;
    private bool _isShowing;
    private bool _reassertAttempted;
    private long _lastToggleTick;
    private long _suppressDeactivateUntilTick;

    public MiniDockWindow()
    {
        InitializeComponent();
        _vm = null!;
    }

    public MiniDockWindow(MainWindowViewModel mainViewModel) : this()
    {
        _vm = mainViewModel.Launchpad;
        _dockVm = mainViewModel.Dock;
        DataContext = _vm;

        mainViewModel.AnimationStateChanged += ApplyAnimationClasses;
        _vm.LayoutOrStyleChanged += OnLaunchpadLayoutChanged;
        _dockVm.DockVisibilityOrLayoutChanged += OnLaunchpadLayoutChanged;

        Opened += (_, _) => ApplyToolWindowStyle();
        Deactivated += OnWindowDeactivated;
        Closing += OnWindowClosing;
        KeyDown += OnWindowKeyDown;
    }

    public void ApplyAnimationClasses(bool enableAnimations)
    {
        Classes.Set("reduced-motion", !enableAnimations);
    }

    public void TogglePopup()
    {
        var now = Environment.TickCount64;
        if (now - _lastToggleTick < 220)
        {
            return;
        }
        _lastToggleTick = now;

        if (IsVisible)
        {
            HidePopup();
        }
        else
        {
            ShowPopup();
        }
    }

    public void ShowPopup()
    {
        _isShowing = true;
        _reassertAttempted = false;
        _suppressDeactivateUntilTick = Environment.TickCount64 + 420;

        try
        {
            _vm.PrepareForShow();
            ApplyWindowGeometry();

            Show();
            ApplyToolWindowStyle();

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Topmost = true;
            ForceForegroundWindow();
            Activate();

            Dispatcher.UIThread.Post(() =>
            {
                if (!IsVisible) return;
                ApplyWindowGeometry();
                ForceForegroundWindow();
                MiniSearchBox?.Focus();
                MiniSearchBox?.SelectAll();
            }, DispatcherPriority.Input);
        }
        finally
        {
            _isShowing = false;
        }
    }

    public void HidePopup()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        _vm.LayoutOrStyleChanged -= OnLaunchpadLayoutChanged;
        if (_dockVm is not null)
        {
            _dockVm.DockVisibilityOrLayoutChanged -= OnLaunchpadLayoutChanged;
        }
        Close();
    }

    private void OnLaunchpadLayoutChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible)
            {
                ApplyWindowGeometry();
            }
        });
    }

    private void ApplyWindowGeometry()
    {
        try
        {
            var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
            if (screen is null)
            {
                Width = _vm.PopupWidth;
                Height = _vm.PopupHeight;
                if (LaunchpadContentRoot is not null)
                {
                    LaunchpadContentRoot.MaxWidth = double.PositiveInfinity;
                    LaunchpadContentRoot.HorizontalAlignment = HorizontalAlignment.Stretch;
                }
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                return;
            }

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;

            if (_vm.IsFullscreenMode)
            {
                // Mode Fullscreen ala macOS Launchpad: sisakan ruang tepat di bawah Top Status Bar / AppBar atas
                // agar kolom search dan header tidak pernah tertutupi oleh status bar
                var fullBounds = screen.Bounds;
                var workAreaInsetTopPx = Math.Max(0, screen.WorkingArea.Y - fullBounds.Y);
                var expectedTopBarPx = 0;
                if (_dockVm is not null && _dockVm.ShowTopScreenStatusBar && screen.IsPrimary)
                {
                    expectedTopBarPx = (int)Math.Round(Math.Clamp(_dockVm.StatusBarHeight, 22, 40) * scaling);
                }

                var topInsetPx = Math.Max(workAreaInsetTopPx, expectedTopBarPx);
                var topY = fullBounds.Y + topInsetPx;
                var targetPixelH = Math.Max(300, fullBounds.Bottom - topY);

                var logicalW = fullBounds.Width / scaling;
                var logicalH = targetPixelH / scaling;

                Width = logicalW;
                Height = logicalH;
                Position = new PixelPoint(fullBounds.X, topY);

                if (LaunchpadContentRoot is not null)
                {
                    var contentWidth = Math.Max(560, logicalW * (_vm.FullscreenContentWidthPercent / 100.0));
                    LaunchpadContentRoot.MaxWidth = contentWidth;
                    LaunchpadContentRoot.HorizontalAlignment = HorizontalAlignment.Center;
                    LaunchpadContentRoot.Width = contentWidth;
                    LaunchpadContentRoot.Margin = new Thickness(0, 10, 0, 0);
                }
            }
            else
            {
                // Mode Compact Popup ringkas di tengah WorkingArea
                var area = screen.WorkingArea;
                var maxLogicalW = Math.Max(480, (area.Width / scaling) - 32);
                var maxLogicalH = Math.Max(360, (area.Height / scaling) - 32);

                var targetW = Math.Min(_vm.PopupWidth, maxLogicalW);
                var targetH = Math.Min(_vm.PopupHeight, maxLogicalH);

                Width = targetW;
                Height = targetH;

                if (LaunchpadContentRoot is not null)
                {
                    LaunchpadContentRoot.Width = double.NaN;
                    LaunchpadContentRoot.MaxWidth = double.PositiveInfinity;
                    LaunchpadContentRoot.HorizontalAlignment = HorizontalAlignment.Stretch;
                    LaunchpadContentRoot.Margin = new Thickness(0);
                }

                var pixelWidth = (int)Math.Round(targetW * scaling);
                var pixelHeight = (int)Math.Round(targetH * scaling);
                var x = area.X + Math.Max(0, (area.Width - pixelWidth) / 2);
                var y = area.Y + Math.Max(0, (area.Height - pixelHeight) / 2);
                Position = new PixelPoint(x, y);
            }
        }
        catch
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_isShowing || !IsVisible)
        {
            return;
        }

        if (Environment.TickCount64 < _suppressDeactivateUntilTick)
        {
            if (!_reassertAttempted)
            {
                _reassertAttempted = true;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsVisible) return;
                    ForceForegroundWindow();
                    Activate();
                    MiniSearchBox?.Focus();
                }, DispatcherPriority.Input);
            }
            return;
        }

        _ = VerifyAndHideIfDeactivatedAsync();
    }

    private async Task VerifyAndHideIfDeactivatedAsync()
    {
        await Task.Delay(35);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_isShowing || !IsVisible || Environment.TickCount64 < _suppressDeactivateUntilTick)
            {
                return;
            }

            var myHwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            var fgHwnd = GetForegroundWindow();
            if (myHwnd != IntPtr.Zero && fgHwnd == myHwnd)
            {
                return;
            }

            HidePopup();
        });
    }

    private void ForceForegroundWindow()
    {
        var myHwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (myHwnd == IntPtr.Zero) return;

        var fgHwnd = GetForegroundWindow();
        if (fgHwnd == myHwnd)
        {
            SetFocus(myHwnd);
            return;
        }

        var fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;
        var curThread = GetCurrentThreadId();
        var attached = false;

        try
        {
            if (fgThread != 0 && fgThread != curThread)
            {
                attached = AttachThreadInput(fgThread, curThread, true);
            }

            ShowWindow(myHwnd, SwShow);
            SetWindowPos(myHwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            BringWindowToTop(myHwnd);
            SetForegroundWindow(myHwnd);
            SetFocus(myHwnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(fgThread, curThread, false);
            }
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            HidePopup();
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(_vm.SearchQuery))
            {
                _vm.SearchQuery = string.Empty;
            }
            else
            {
                HidePopup();
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            _vm.LaunchFirstItemCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Pintasan Ctrl+1 / Ctrl+2 / Ctrl+3 untuk berpindah antar tab Launchpad
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Key is Key.D1 or Key.NumPad1)
            {
                _vm.SelectTabEnum(LaunchpadTab.StartMenu);
                e.Handled = true;
            }
            else if (e.Key is Key.D2 or Key.NumPad2)
            {
                _vm.SelectTabEnum(LaunchpadTab.PinnedApps);
                e.Handled = true;
            }
            else if (e.Key is Key.D3 or Key.NumPad3)
            {
                _vm.SelectTabEnum(LaunchpadTab.AllApplications);
                e.Handled = true;
            }
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Hanya bisa drag di mode Compact Popup
        if (_vm.IsCompactMode && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Border)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Di mode Fullscreen, klik di luar area konten menutup Launchpad ala macOS
        if (_vm.IsFullscreenMode && _vm.CloseOnBackdropClick &&
            e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            ReferenceEquals(e.Source, LaunchpadBackdropBorder))
        {
            HidePopup();
            e.Handled = true;
        }
    }

    private void OnScrollAreaPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Klik ruang kosong di antara grid ikon pada mode Fullscreen juga menutup Launchpad
        if (_vm.IsFullscreenMode && _vm.CloseOnBackdropClick &&
            e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            (e.Source is ScrollViewer or Grid or WrapPanel))
        {
            HidePopup();
            e.Handled = true;
        }
    }

    private void OnHideClick(object? sender, RoutedEventArgs e) => HidePopup();

    private void ApplyToolWindowStyle()
    {
        try
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) return;

            var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            if ((exStyle & WsExToolWindow) == 0)
            {
                SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle | WsExToolWindow));
            }
        }
        catch { }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);
}
