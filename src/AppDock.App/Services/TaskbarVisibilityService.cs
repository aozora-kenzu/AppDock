using System.Runtime.InteropServices;

namespace AppDock.App.Services;

// Mengelola sembunyi/tampil Windows Taskbar secara native menggunakan protokol Windows Shell AppBar:
// - Mengubah state Taskbar ke ABS_AUTOHIDE via SHAppBarMessage(ABM_SETSTATE) agar Windows Explorer sendiri
//   melepas reservasi Work Area bawah (sehingga semua aplikasi maximize & baru dibuka otomatis penuh sampai bawah layar)
// - Menyembunyikan Shell_TrayWnd & Shell_SecondaryTrayWnd (SW_HIDE) agar Taskbar tidak mengintip saat kursor di bawah
// - Memulihkan state Taskbar semula dan Work Area saat dimatikan, tombol Restore ditekan, atau aplikasi keluar.
public sealed class TaskbarVisibilityService : IDisposable
{
    private const int SwHide = 0;
    private const int SwShow = 5;

    private const uint AbmGetState = 0x00000004;
    private const uint AbmSetState = 0x0000000A;
    private const int AbsAutoHide = 0x00000001;

    private const uint MonitorDefaultToPrimary = 0x00000001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const int DwmwaExtendedFrameBounds = 9;

    private readonly object _gate = new();
    private Timer? _keepHiddenTimer;
    private Timer? _refreshDebounceTimer;
    private Timer? _trayRevealWatchTimer;
    private bool _hiddenByAppDock;
    private bool _temporaryTrayRevealActive;
    private long _temporaryTrayRevealStartedTick;
    private bool _hasSavedTaskbarState;
    private int _originalTaskbarState;
    private bool _disposed;

    public bool IsHiddenByAppDock
    {
        get
        {
            lock (_gate) return _hiddenByAppDock;
        }
    }

    public void ApplyDesiredState(bool shouldHide)
    {
        lock (_gate)
        {
            if (_disposed) return;

            if (shouldHide)
            {
                if (!_hasSavedTaskbarState)
                {
                    _originalTaskbarState = GetTaskbarState();
                    _hasSavedTaskbarState = true;
                }

                // 1. Set Taskbar ke ABS_AUTOHIDE agar Windows Explorer resmi melepas reservasi AppBar bawahnya
                SetTaskbarState(_originalTaskbarState | AbsAutoHide);

                // 2. Sembunyikan jendela Taskbar agar tidak muncul saat kursor menyentuh tepi bawah layar
                SetAllTaskbarsVisibility(show: false);
                _hiddenByAppDock = true;

                StartKeepHiddenGuard();
                ScheduleRefreshMaximizedWindowsInternal(220);
            }
            else if (_hiddenByAppDock)
            {
                RestoreTaskbarCore(forceAlwaysVisibleIfUnsaved: false);
            }
        }
    }

    public void ScheduleRefreshMaximizedWindows(int delayMs = 180)
    {
        lock (_gate)
        {
            if (_disposed) return;
            ScheduleRefreshMaximizedWindowsInternal(delayMs);
        }
    }

    public void RestoreIfHidden()
    {
        lock (_gate)
        {
            if (!_hiddenByAppDock && !_hasSavedTaskbarState) return;
            RestoreTaskbarCore(forceAlwaysVisibleIfUnsaved: false);
        }
    }

    // Pemulihan paksa (tombol darurat di halaman pengaturan Dock / System Tray)
    public void RestoreTaskbarForce()
    {
        lock (_gate)
        {
            RestoreTaskbarCore(forceAlwaysVisibleIfUnsaved: true);
        }
    }

    // Membuka sementara Shell_TrayWnd tanpa mengubah state ABS_AUTOHIDE agar Windows System Tray Overflow (^) bisa tampil
    // saat opsi Hide Windows Taskbar aktif, lalu otomatis disembunyikan kembali begitu popup overflow ditutup
    public void BeginTemporaryTrayReveal()
    {
        lock (_gate)
        {
            if (_disposed || !_hiddenByAppDock) return;

            _temporaryTrayRevealActive = true;
            _temporaryTrayRevealStartedTick = Environment.TickCount64;
            StopKeepHiddenGuard();

            try
            {
                var primary = FindWindow("Shell_TrayWnd", null);
                if (primary != IntPtr.Zero)
                {
                    ShowWindow(primary, SwShow);
                }
            }
            catch { }

            _trayRevealWatchTimer ??= new Timer(OnTrayRevealWatchTick, null, Timeout.Infinite, Timeout.Infinite);
            _trayRevealWatchTimer.Change(900, 260);
        }
    }

    public void EndTemporaryTrayReveal()
    {
        lock (_gate)
        {
            if (!_temporaryTrayRevealActive) return;
            _temporaryTrayRevealActive = false;
            _trayRevealWatchTimer?.Change(Timeout.Infinite, Timeout.Infinite);

            if (!_disposed && _hiddenByAppDock)
            {
                SetAllTaskbarsVisibility(show: false);
                StartKeepHiddenGuard();
            }
        }
    }

    private void OnTrayRevealWatchTick(object? state)
    {
        lock (_gate)
        {
            if (_disposed || !_hiddenByAppDock || !_temporaryTrayRevealActive)
            {
                _trayRevealWatchTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }

            var elapsed = Environment.TickCount64 - _temporaryTrayRevealStartedTick;
            var overflowOpen = IsTrayOverflowVisible();

            // Jaga tetap tampil selama popup overflow terbuka (maks. 30 detik sebagai pengaman)
            if (overflowOpen && elapsed < 30_000)
            {
                return;
            }

            // Cek apakah fokus masih di popup tray/context menu milik shell atau aplikasi tray
            if (elapsed < 1800)
            {
                return;
            }

            _temporaryTrayRevealActive = false;
            _trayRevealWatchTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            SetAllTaskbarsVisibility(show: false);
            StartKeepHiddenGuard();
        }
    }

    public static bool IsTrayOverflowVisible()
    {
        try
        {
            var win11 = FindWindow("TopLevelWindowForOverflowXamlIsland", null);
            if (win11 != IntPtr.Zero && IsWindowVisible(win11))
            {
                return true;
            }

            var win10 = FindWindow("NotifyIconOverflowWindow", null);
            if (win10 != IntPtr.Zero && IsWindowVisible(win10))
            {
                return true;
            }
        }
        catch { }

        return false;
    }

    private void RestoreTaskbarCore(bool forceAlwaysVisibleIfUnsaved)
    {
        _temporaryTrayRevealActive = false;
        _trayRevealWatchTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        StopKeepHiddenGuard();

        var targetState = _hasSavedTaskbarState
            ? _originalTaskbarState
            : (forceAlwaysVisibleIfUnsaved ? 0 : GetTaskbarState() & ~AbsAutoHide);

        SetTaskbarState(targetState);
        SetAllTaskbarsVisibility(show: true);

        _hiddenByAppDock = false;
        _hasSavedTaskbarState = false;

        if (!_disposed)
        {
            ScheduleRefreshMaximizedWindowsInternal(220);
        }
    }

    private void StartKeepHiddenGuard()
    {
        _keepHiddenTimer ??= new Timer(OnKeepHiddenTick, null, Timeout.Infinite, Timeout.Infinite);
        _keepHiddenTimer.Change(1200, 1500);
    }

    private void StopKeepHiddenGuard()
    {
        _keepHiddenTimer?.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void OnKeepHiddenTick(object? state)
    {
        lock (_gate)
        {
            if (_disposed || !_hiddenByAppDock || _temporaryTrayRevealActive) return;

            try
            {
                var primary = FindWindow("Shell_TrayWnd", null);
                if (primary != IntPtr.Zero && IsWindowVisible(primary))
                {
                    ShowWindow(primary, SwHide);
                }

                var secondary = IntPtr.Zero;
                for (var i = 0; i < 16; i++)
                {
                    secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null);
                    if (secondary == IntPtr.Zero) break;
                    if (IsWindowVisible(secondary))
                    {
                        ShowWindow(secondary, SwHide);
                    }
                }
            }
            catch { }
        }
    }

    private void ScheduleRefreshMaximizedWindowsInternal(int delayMs)
    {
        _refreshDebounceTimer ??= new Timer(_ => RefreshMaximizedWindowsToCurrentWorkArea(), null, Timeout.Infinite, Timeout.Infinite);
        _refreshDebounceTimer.Change(Math.Max(50, delayMs), Timeout.Infinite);
    }

    // Menyesuaikan jendela aplikasi lain (dan AppDock) yang sudah terlanjur Maximized agar langsung mengikuti rcWork terbaru
    public static void RefreshMaximizedWindowsToCurrentWorkArea()
    {
        try
        {
            var hMon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MonitorDefaultToPrimary);
            if (hMon == IntPtr.Zero) return;

            var monInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMon, ref monInfo)) return;

            var work = monInfo.rcWork;
            var workW = work.Right - work.Left;
            var workH = work.Bottom - work.Top;
            if (workW < 200 || workH < 200) return;

            EnumWindows((hwnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hwnd) || !IsZoomed(hwnd))
                    {
                        return true;
                    }

                    if (MonitorFromWindow(hwnd, MonitorDefaultToPrimary) != hMon)
                    {
                        return true;
                    }

                    var cls = new char[64];
                    var len = GetClassName(hwnd, cls, cls.Length);
                    if (len > 0)
                    {
                        var className = new string(cls, 0, len);
                        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                        {
                            return true;
                        }
                    }

                    if (!GetWindowRect(hwnd, out var winRect))
                    {
                        return true;
                    }

                    // Hitung invisible DWM border agar jendela standar Windows 10/11 tetap menempel presisi tanpa celah/terpotong
                    int padL = 0, padT = 0, padR = 0, padB = 0;
                    if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out RECT extRect, Marshal.SizeOf<RECT>()) == 0)
                    {
                        padL = Math.Clamp(extRect.Left - winRect.Left, 0, 16);
                        padT = Math.Clamp(extRect.Top - winRect.Top, 0, 16);
                        padR = Math.Clamp(winRect.Right - extRect.Right, 0, 16);
                        padB = Math.Clamp(winRect.Bottom - extRect.Bottom, 0, 16);
                    }

                    var targetLeft = work.Left - padL;
                    var targetTop = work.Top - padT;
                    var targetWidth = workW + padL + padR;
                    var targetHeight = workH + padT + padB;

                    var curW = winRect.Right - winRect.Left;
                    var curH = winRect.Bottom - winRect.Top;

                    if (Math.Abs(winRect.Left - targetLeft) <= 2 &&
                        Math.Abs(winRect.Top - targetTop) <= 2 &&
                        Math.Abs(curW - targetWidth) <= 2 &&
                        Math.Abs(curH - targetHeight) <= 2)
                    {
                        return true;
                    }

                    SetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        targetLeft,
                        targetTop,
                        targetWidth,
                        targetHeight,
                        SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Abaikan jika environment headless/CI
        }
    }

    private static int GetTaskbarState()
    {
        try
        {
            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = FindWindow("Shell_TrayWnd", null)
            };
            return (int)SHAppBarMessage(AbmGetState, ref abd);
        }
        catch
        {
            return 0;
        }
    }

    private static void SetTaskbarState(int state)
    {
        try
        {
            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = FindWindow("Shell_TrayWnd", null),
                lParam = new IntPtr(state)
            };
            SHAppBarMessage(AbmSetState, ref abd);
        }
        catch { }
    }

    private static void SetAllTaskbarsVisibility(bool show)
    {
        try
        {
            var cmd = show ? SwShow : SwHide;

            var primary = FindWindow("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero)
            {
                ShowWindow(primary, cmd);
            }

            // Multi-monitor secondary taskbars
            var secondary = IntPtr.Zero;
            for (var i = 0; i < 16; i++)
            {
                secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null);
                if (secondary == IntPtr.Zero) break;
                ShowWindow(secondary, cmd);
            }
        }
        catch
        {
            // Abaikan jika environment headless/CI tanpa Windows Explorer
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _keepHiddenTimer?.Dispose();
            _keepHiddenTimer = null;
            _refreshDebounceTimer?.Dispose();
            _refreshDebounceTimer = null;
            _trayRevealWatchTimer?.Dispose();
            _trayRevealWatchTimer = null;

            if (_hiddenByAppDock || _hasSavedTaskbarState)
            {
                RestoreTaskbarCore(forceAlwaysVisibleIfUnsaved: false);
            }
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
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
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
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
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
}
