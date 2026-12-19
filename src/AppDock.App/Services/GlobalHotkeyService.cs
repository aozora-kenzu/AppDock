using System.Runtime.InteropServices;
using Avalonia.Controls;
using AppDock.Core.Services;

namespace AppDock.App.Services;

// Mengelola Global Hotkey Windows menggunakan Win32 RegisterHotKey langsung di WndProc Avalonia (Zero WinForms/WPF)
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x4144; // "AD"

    private Window? _attachedWindow;
    private IntPtr _hwnd;
    private Win32Properties.CustomWndProcHookCallback? _hookCallback;
    private bool _isRegistered;
    private bool _disposed;
    private long _lastTriggerTick;

    public event Action? HotkeyPressed;
    public string ActiveGesture { get; private set; } = string.Empty;

    public void Attach(Window window)
    {
        Detach();
        _attachedWindow = window;
        var handle = window.TryGetPlatformHandle();
        _hwnd = handle?.Handle ?? IntPtr.Zero;

        _hookCallback = WndProcHook;
        Win32Properties.AddWndProcHookCallback(window, _hookCallback);
    }

    public (bool Success, string Message) Apply(bool enabled, string? gesture)
    {
        UnregisterCurrent();

        if (!enabled)
        {
            ActiveGesture = string.Empty;
            return (true, "Global hotkey disabled.");
        }

        if (_hwnd == IntPtr.Zero && _attachedWindow is not null)
        {
            _hwnd = _attachedWindow.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        }

        if (_hwnd == IntPtr.Zero)
        {
            return (false, "Window handle is not ready for global hotkey registration.");
        }

        if (!HotkeyParser.TryParse(gesture, out var parsed, out var parseError))
        {
            return (false, parseError);
        }

        var ok = RegisterHotKey(_hwnd, HotkeyId, parsed.Modifiers, parsed.VirtualKey);
        if (!ok)
        {
            var errCode = Marshal.GetLastWin32Error();
            return (false, $"Could not register '{parsed.NormalizedGesture}' (Win32 error {errCode} — already in use by another app). Try Ctrl+Alt+Space or Alt+Q.");
        }

        _isRegistered = true;
        ActiveGesture = parsed.NormalizedGesture;
        return (true, $"Global hotkey active: {ActiveGesture}");
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;

            // Debounce singkat agar pantulan/repeat hotkey tidak membuka lalu langsung menutup popup
            var now = Environment.TickCount64;
            if (now - _lastTriggerTick < 220)
            {
                return IntPtr.Zero;
            }
            _lastTriggerTick = now;

            // Pertahankan izin foreground Win32 sebelum event diproses di UI thread
            try { AllowSetForegroundWindow((uint)Environment.ProcessId); } catch { }

            HotkeyPressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    private void UnregisterCurrent()
    {
        if (_isRegistered && _hwnd != IntPtr.Zero)
        {
            try { UnregisterHotKey(_hwnd, HotkeyId); } catch { }
            _isRegistered = false;
        }
    }

    private void Detach()
    {
        UnregisterCurrent();
        if (_attachedWindow is not null && _hookCallback is not null)
        {
            try { Win32Properties.RemoveWndProcHookCallback(_attachedWindow, _hookCallback); } catch { }
        }
        _hookCallback = null;
        _attachedWindow = null;
        _hwnd = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);
}
