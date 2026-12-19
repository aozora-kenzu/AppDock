using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AppDock.App.ViewModels;

namespace AppDock.App.Views;

// Jendela Top Status Bar terpisah di bagian paling atas layar (gaya macOS / Ubuntu GNOME)
// Mendaftar sebagai Windows Native AppBar (SHAppBarMessage ABE_TOP) agar Windows Explorer & SEMUA aplikasi
// otomatis mendeteksi ruang atas yang dipesan tanpa menutupi header/titlebar jendela lain.
public partial class TopStatusBarWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;

    private const uint AbmNew = 0x00000000;
    private const uint AbmRemove = 0x00000001;
    private const uint AbmQueryPos = 0x00000002;
    private const uint AbmSetPos = 0x00000003;
    private const uint AbeTop = 1;

    private const int AbnPosChanged = 0x00000001;
    private const int AbnFullScreenApp = 0x00000002;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndNoTopmost = new(-2);

    private readonly DockViewModel _vm;
    private readonly uint _appBarCallbackMsg;
    private Win32Properties.CustomWndProcHookCallback? _wndProcCallback;
    private IntPtr _registeredHwnd;
    private bool _isAppBarRegistered;
    private bool _isUpdatingAppBarPos;
    private bool _isFullscreenActive;
    private bool _allowRealClose;

    public TopStatusBarWindow()
    {
        InitializeComponent();
        _vm = null!;
        _appBarCallbackMsg = 0;
    }

    public TopStatusBarWindow(DockViewModel viewModel) : this()
    {
        _vm = viewModel;
        DataContext = viewModel;
        _appBarCallbackMsg = RegisterWindowMessage("AppDock_TopStatusBar_AppBarCallback");

        _vm.DockVisibilityOrLayoutChanged += OnLayoutChanged;

        Opened += (_, _) =>
        {
            AttachWndProcHook();
            ApplyToolWindowStyle();
            if (_vm.ShowTopScreenStatusBar)
            {
                RegisterAndPositionAppBar();
            }
        };
        Closing += OnWindowClosing;

        ApplyTopBarState();
    }

    public void ApplyAnimationClasses(bool enableAnimations)
    {
        Classes.Set("reduced-motion", !enableAnimations);
    }

    public void ApplyTopBarState()
    {
        if (!_vm.ShowTopScreenStatusBar)
        {
            UnregisterAppBarSafe();
            if (IsVisible) Hide();
            _vm.NotifyWorkspaceChanged();
            return;
        }

        Topmost = _vm.AlwaysOnTop && !_isFullscreenActive;

        if (!IsVisible)
        {
            // Posisikan awal agar tidak berkedip sebelum AppBar terdaftar
            PositionFallbackVisual();
            Show();
            AttachWndProcHook();
            ApplyToolWindowStyle();
            Dispatcher.UIThread.Post(RegisterAndPositionAppBar, DispatcherPriority.Render);
        }
        else
        {
            RegisterAndPositionAppBar();
        }
    }

    public void UnregisterAppBarSafe()
    {
        if (!_isAppBarRegistered || _registeredHwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = _registeredHwnd
            };
            SHAppBarMessage(AbmRemove, ref abd);
        }
        catch { }
        finally
        {
            _isAppBarRegistered = false;
            _registeredHwnd = IntPtr.Zero;
        }
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        _vm.DockVisibilityOrLayoutChanged -= OnLayoutChanged;
        UnregisterAppBarSafe();
        DetachWndProcHook();
        Close();
    }

    private void OnLayoutChanged()
    {
        Dispatcher.UIThread.Post(ApplyTopBarState);
    }

    private void RegisterAndPositionAppBar()
    {
        if (!_vm.ShowTopScreenStatusBar || _isUpdatingAppBarPos)
        {
            return;
        }

        _isUpdatingAppBarPos = true;
        try
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
            {
                PositionFallbackVisual();
                return;
            }

            if (!_isAppBarRegistered || _registeredHwnd != hwnd)
            {
                UnregisterAppBarSafe();

                var reg = new APPBARDATA
                {
                    cbSize = Marshal.SizeOf<APPBARDATA>(),
                    hWnd = hwnd,
                    uCallbackMessage = _appBarCallbackMsg
                };

                if (SHAppBarMessage(AbmNew, ref reg) != UIntPtr.Zero)
                {
                    _isAppBarRegistered = true;
                    _registeredHwnd = hwnd;
                }
            }

            var screen = Screens?.Primary;
            if (screen is null) return;

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var barHeightDip = Math.Clamp(_vm.StatusBarHeight, 22, 40);
            var barHeightPx = Math.Max(22, (int)Math.Round(barHeightDip * scaling));

            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = hwnd,
                uEdge = AbeTop,
                rc = new RECT
                {
                    Left = screen.Bounds.X,
                    Top = screen.Bounds.Y,
                    Right = screen.Bounds.Right,
                    Bottom = screen.Bounds.Y + barHeightPx
                }
            };

            if (_isAppBarRegistered)
            {
                // 1. Tanya Windows Explorer posisi resmi yang tersedia di tepi atas
                SHAppBarMessage(AbmQueryPos, ref abd);

                // 2. Pastikan tinggi tepat sesuai barHeightPx
                abd.rc.Bottom = abd.rc.Top + barHeightPx;

                // 3. Kunci reservasi Work Area di Windows Explorer (otomatis broadcast WM_SETTINGCHANGE ke semua app)
                SHAppBarMessage(AbmSetPos, ref abd);
            }

            var finalW = Math.Max(200, abd.rc.Right - abd.rc.Left);
            var finalH = Math.Max(22, abd.rc.Bottom - abd.rc.Top);

            Width = finalW / scaling;
            Height = finalH / scaling;
            Position = new PixelPoint(abd.rc.Left, abd.rc.Top);

            var zInsertAfter = (_vm.AlwaysOnTop && !_isFullscreenActive) ? HwndTopmost : HwndNoTopmost;
            SetWindowPos(hwnd, zInsertAfter, abd.rc.Left, abd.rc.Top, finalW, finalH, SwpNoActivate | SwpShowWindow);

            // Segarkan jendela lain yang sudah terlanjur Maximized agar langsung turun tepat di bawah Top Status Bar
            _vm.NotifyWorkspaceChanged();
        }
        catch
        {
            PositionFallbackVisual();
        }
        finally
        {
            _isUpdatingAppBarPos = false;
        }
    }

    private void PositionFallbackVisual()
    {
        try
        {
            var screen = Screens?.Primary;
            if (screen is null) return;

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var barHeightDip = Math.Clamp(_vm.StatusBarHeight, 22, 40);
            Width = screen.Bounds.Width / scaling;
            Height = barHeightDip;
            Position = new PixelPoint(screen.Bounds.X, screen.Bounds.Y);
        }
        catch { }
    }

    private void AttachWndProcHook()
    {
        if (_wndProcCallback is not null) return;
        _wndProcCallback = WndProcHook;
        Win32Properties.AddWndProcHookCallback(this, _wndProcCallback);
    }

    private void DetachWndProcHook()
    {
        if (_wndProcCallback is null) return;
        try { Win32Properties.RemoveWndProcHookCallback(this, _wndProcCallback); } catch { }
        _wndProcCallback = null;
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_appBarCallbackMsg != 0 && msg == _appBarCallbackMsg)
        {
            var code = wParam.ToInt32();
            if (code == AbnPosChanged)
            {
                handled = true;
                Dispatcher.UIThread.Post(RegisterAndPositionAppBar);
            }
            else if (code == AbnFullScreenApp)
            {
                handled = true;
                var isFullscreen = lParam != IntPtr.Zero;
                Dispatcher.UIThread.Post(() =>
                {
                    _isFullscreenActive = isFullscreen;
                    Topmost = _vm.AlwaysOnTop && !_isFullscreenActive;
                });
            }
        }
        return IntPtr.Zero;
    }

    private void OnVolumePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var delta = e.Delta.Y >= 0 ? 4 : -4;
        _vm.StepVolume(delta);
        e.Handled = true;
    }

    private void OnCancelRestartFlyoutClick(object? sender, RoutedEventArgs e)
    {
        TopRestartButton?.Flyout?.Hide();
    }

    private void OnCancelShutdownFlyoutClick(object? sender, RoutedEventArgs e)
    {
        TopShutdownButton?.Flyout?.Hide();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            UnregisterAppBarSafe();
            Hide();
        }
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
