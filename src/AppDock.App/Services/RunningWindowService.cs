using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AppDock.Core.Models;

namespace AppDock.App.Services;

public sealed class RunningAppWindowInfo
{
    public IntPtr Hwnd { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public uint ProcessId { get; init; }
    public bool IsMinimized { get; init; }
}

// Menemukan jendela aplikasi yang sedang berjalan (single & multi-window) serta menangkap live preview thumbnail
// langsung ke WriteableBitmap Avalonia menggunakan Win32 PrintWindow (PW_RENDERFULLCONTENT) tanpa menulis disk/Registry
public static class RunningWindowService
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;
    private const uint GwOwner = 4;
    private const int DwmwaCloaked = 14;

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint PwRenderFullContent = 0x00000002;
    private const int HalftoneStretchMode = 4;
    private const uint DibRgbColors = 0;
    private const uint Srccopy = 0x00CC0020;

    private const int SwRestore = 9;
    private const int SwShow = 5;
    private const uint WmClose = 0x0010;

    public static List<RunningAppWindowInfo> FindMatchingWindows(AppEntry entry)
    {
        var matches = new List<RunningAppWindowInfo>();
        if (entry is null) return matches;

        var expectedProcName = ExtractExpectedProcessName(entry);
        var expectedFullPath = !string.IsNullOrWhiteSpace(entry.TargetPath) &&
                               !entry.TargetPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) &&
                               !entry.TargetPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? entry.TargetPath
            : string.Empty;
        var isShellApp = entry.TargetPath.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase);
        var shellToken = isShellApp ? ExtractShellPackageHint(entry.TargetPath) : string.Empty;
        var normalizedEntryName = NormalizeToken(entry.Name);

        var currentPid = (uint)Environment.ProcessId;
        var allWindows = EnumerateTopLevelAppWindows();

        foreach (var win in allWindows)
        {
            // Hindari jendela overlay internal AppDock sendiri (Dock, TopBar, Preview, Launchpad)
            if (win.ProcessId == currentPid &&
                (win.Title.Equals("AppDock Bar", StringComparison.OrdinalIgnoreCase) ||
                 win.Title.Equals("AppDock Top Bar", StringComparison.OrdinalIgnoreCase) ||
                 win.Title.Equals("AppDock Preview", StringComparison.OrdinalIgnoreCase) ||
                 win.Title.Equals("AppDock Launchpad", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (IsWindowMatch(win, expectedProcName, expectedFullPath, isShellApp, shellToken, normalizedEntryName))
            {
                matches.Add(win);
            }
        }

        return matches;
    }

    public static HashSet<string> GetActiveWindowProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var win in EnumerateTopLevelAppWindows())
        {
            if (!string.IsNullOrWhiteSpace(win.ProcessName))
            {
                names.Add(win.ProcessName);
            }
        }
        return names;
    }

    public static List<RunningAppWindowInfo> EnumerateTopLevelAppWindows()
    {
        var list = new List<RunningAppWindowInfo>();
        var pidInfoCache = new Dictionary<uint, (string Name, string ExePath)>();

        try
        {
            EnumWindows((hwnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hwnd))
                    {
                        return true;
                    }

                    // Lewati jendela milik (owned) dan toolwindow non-app
                    if (GetWindow(hwnd, GwOwner) != IntPtr.Zero)
                    {
                        return true;
                    }

                    var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
                    if ((exStyle & WsExToolWindow) != 0 && (exStyle & WsExAppWindow) == 0)
                    {
                        return true;
                    }

                    // Lewati jendela UWP yang di-cloak (virtual desktop lain atau background suspended)
                    if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    {
                        return true;
                    }

                    var titleLen = GetWindowTextLength(hwnd);
                    if (titleLen <= 0)
                    {
                        return true;
                    }

                    var titleBuf = new char[titleLen + 1];
                    var actualLen = GetWindowText(hwnd, titleBuf, titleBuf.Length);
                    if (actualLen <= 0)
                    {
                        return true;
                    }

                    var title = new string(titleBuf, 0, actualLen).Trim();
                    if (string.IsNullOrEmpty(title))
                    {
                        return true;
                    }

                    var clsBuf = new char[64];
                    var clsLen = GetClassName(hwnd, clsBuf, clsBuf.Length);
                    var className = clsLen > 0 ? new string(clsBuf, 0, clsLen) : string.Empty;
                    if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
                    {
                        return true;
                    }

                    GetWindowThreadProcessId(hwnd, out var pid);
                    if (pid == 0) return true;

                    // Untuk jendela UWP yang dibungkus ApplicationFrameHost, cari PID proses CoreWindow di dalamnya
                    if (className.Equals("ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase))
                    {
                        var innerPid = FindUwpInnerProcessId(hwnd, pid);
                        if (innerPid != 0)
                        {
                            pid = innerPid;
                        }
                    }

                    if (!pidInfoCache.TryGetValue(pid, out var procInfo))
                    {
                        procInfo = QueryProcessNameAndPath(pid);
                        pidInfoCache[pid] = procInfo;
                    }

                    if (string.IsNullOrWhiteSpace(procInfo.Name))
                    {
                        return true;
                    }

                    list.Add(new RunningAppWindowInfo
                    {
                        Hwnd = hwnd,
                        Title = title,
                        ProcessName = procInfo.Name,
                        ExecutablePath = procInfo.ExePath,
                        ProcessId = pid,
                        IsMinimized = IsIconic(hwnd)
                    });
                }
                catch { }
                return true;
            }, IntPtr.Zero);
        }
        catch { }

        return list;
    }

    // Menangkap pratinjau live jendela ke WriteableBitmap BGRA32 (berfungsi untuk Edge, Chrome, Electron, UWP, Avalonia, Win32)
    public static WriteableBitmap? CaptureWindowThumbnail(IntPtr hwnd, int maxWidth, int maxHeight)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd))
        {
            return null;
        }

        if (!GetWindowRect(hwnd, out var rect))
        {
            return null;
        }

        var srcW = rect.Right - rect.Left;
        var srcH = rect.Bottom - rect.Top;
        if (srcW < 40 || srcH < 40)
        {
            return null;
        }

        // Hitung ukuran target proporsional menjaga aspect ratio jendela asli
        var scale = Math.Min((double)maxWidth / srcW, (double)maxHeight / srcH);
        if (scale > 1.0) scale = 1.0;
        var dstW = Math.Max(16, (int)Math.Round(srcW * scale));
        var dstH = Math.Max(16, (int)Math.Round(srcH * scale));

        IntPtr screenDc = IntPtr.Zero;
        IntPtr srcDc = IntPtr.Zero;
        IntPtr srcBmp = IntPtr.Zero;
        IntPtr oldSrcBmp = IntPtr.Zero;
        IntPtr dstDc = IntPtr.Zero;
        IntPtr dstDib = IntPtr.Zero;
        IntPtr oldDstBmp = IntPtr.Zero;

        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;

            srcDc = CreateCompatibleDC(screenDc);
            srcBmp = CreateCompatibleBitmap(screenDc, srcW, srcH);
            if (srcDc == IntPtr.Zero || srcBmp == IntPtr.Zero) return null;

            oldSrcBmp = SelectObject(srcDc, srcBmp);

            // PW_RENDERFULLCONTENT (0x2) menangkap jendela hardware-accelerated (Edge/Chromium/D3D/Avalonia/UWP)
            var captured = PrintWindow(hwnd, srcDc, PwRenderFullContent);
            if (!captured)
            {
                captured = PrintWindow(hwnd, srcDc, 0);
            }
            if (!captured)
            {
                return null;
            }

            // Siapkan DIB 32-bit top-down untuk downscaling tajam (HALFTONE) dan penyalinan langsung ke WriteableBitmap
            dstDc = CreateCompatibleDC(screenDc);
            if (dstDc == IntPtr.Zero) return null;

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = dstW,
                    biHeight = -dstH, // negatif = top-down agar tidak terbalik
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            dstDib = CreateDIBSection(dstDc, ref bmi, DibRgbColors, out var dibBits, IntPtr.Zero, 0);
            if (dstDib == IntPtr.Zero || dibBits == IntPtr.Zero) return null;

            oldDstBmp = SelectObject(dstDc, dstDib);
            SetStretchBltMode(dstDc, HalftoneStretchMode);
            SetBrushOrgEx(dstDc, 0, 0, IntPtr.Zero);

            if (!StretchBlt(dstDc, 0, 0, dstW, dstH, srcDc, 0, 0, srcW, srcH, Srccopy))
            {
                return null;
            }

            // Salin buffer BGRA langsung ke WriteableBitmap sambil memastikan alpha = 0xFF (opaque)
            var byteCount = dstW * dstH * 4;
            var pixels = new byte[byteCount];
            Marshal.Copy(dibBits, pixels, 0, byteCount);

            var hasNonBlack = false;
            for (var i = 0; i < byteCount; i += 4)
            {
                if (!hasNonBlack && (pixels[i] != 0 || pixels[i + 1] != 0 || pixels[i + 2] != 0))
                {
                    hasNonBlack = true;
                }
                pixels[i + 3] = 0xFF;
            }

            if (!hasNonBlack)
            {
                return null;
            }

            var wb = new WriteableBitmap(
                new PixelSize(dstW, dstH),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);

            using (var fb = wb.Lock())
            {
                var rowBytes = dstW * 4;
                if (fb.RowBytes == rowBytes)
                {
                    Marshal.Copy(pixels, 0, fb.Address, byteCount);
                }
                else
                {
                    for (var y = 0; y < dstH; y++)
                    {
                        Marshal.Copy(pixels, y * rowBytes, fb.Address + (y * fb.RowBytes), rowBytes);
                    }
                }
            }

            return wb;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (dstDc != IntPtr.Zero && oldDstBmp != IntPtr.Zero) SelectObject(dstDc, oldDstBmp);
            if (dstDib != IntPtr.Zero) DeleteObject(dstDib);
            if (dstDc != IntPtr.Zero) DeleteDC(dstDc);

            if (srcDc != IntPtr.Zero && oldSrcBmp != IntPtr.Zero) SelectObject(srcDc, oldSrcBmp);
            if (srcBmp != IntPtr.Zero) DeleteObject(srcBmp);
            if (srcDc != IntPtr.Zero) DeleteDC(srcDc);

            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static void ActivateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return;

        try
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SwRestore);
            }
            else
            {
                ShowWindow(hwnd, SwShow);
            }

            var fgHwnd = GetForegroundWindow();
            var fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;
            var targetThread = GetWindowThreadProcessId(hwnd, out _);
            var curThread = GetCurrentThreadId();

            var attachedFg = false;
            var attachedTarget = false;
            try
            {
                if (fgThread != 0 && fgThread != curThread)
                {
                    attachedFg = AttachThreadInput(fgThread, curThread, true);
                }
                if (targetThread != 0 && targetThread != curThread)
                {
                    attachedTarget = AttachThreadInput(targetThread, curThread, true);
                }

                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attachedTarget) AttachThreadInput(targetThread, curThread, false);
                if (attachedFg) AttachThreadInput(fgThread, curThread, false);
            }
        }
        catch { }
    }

    public static void CloseWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return;
        try
        {
            PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
    }

    private static bool IsWindowMatch(
        RunningAppWindowInfo win,
        string expectedProcName,
        string expectedFullPath,
        bool isShellApp,
        string shellToken,
        string normalizedEntryName)
    {
        // 1. Kecocokan langsung full path executable (paling akurat untuk portable app dengan nama sama)
        if (!string.IsNullOrEmpty(expectedFullPath) && !string.IsNullOrEmpty(win.ExecutablePath))
        {
            if (string.Equals(win.ExecutablePath, expectedFullPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // 2. Kecocokan nama proses executable (.exe / .lnk resolved)
        if (!string.IsNullOrEmpty(expectedProcName) &&
            string.Equals(win.ProcessName, expectedProcName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 3. Kecocokan aplikasi UWP / Microsoft Store (shell:AppsFolder\<PackageFamilyName>!<AppId>)
        if (isShellApp)
        {
            var normProc = NormalizeToken(win.ProcessName);
            var normTitle = NormalizeToken(win.Title);
            if (!string.IsNullOrEmpty(shellToken) &&
                (normProc.Contains(shellToken, StringComparison.OrdinalIgnoreCase) ||
                 shellToken.Contains(normProc, StringComparison.OrdinalIgnoreCase) ||
                 (!string.IsNullOrEmpty(win.ExecutablePath) &&
                  win.ExecutablePath.Contains(shellToken, StringComparison.OrdinalIgnoreCase))))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(normalizedEntryName) && normalizedEntryName.Length >= 3 &&
                (normTitle.Contains(normalizedEntryName, StringComparison.OrdinalIgnoreCase) ||
                 normProc.Equals(normalizedEntryName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractExpectedProcessName(AppEntry entry)
    {
        if (entry.TargetKind is not (LaunchTargetKind.Executable or LaunchTargetKind.Shortcut))
        {
            return string.Empty;
        }

        if (entry.TargetPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return Path.GetFileNameWithoutExtension(entry.TargetPath) ?? string.Empty;
    }

    private static string ExtractShellPackageHint(string targetPath)
    {
        // Contoh: shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App -> windowscalculator
        const string prefix = "shell:AppsFolder\\";
        if (!targetPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var body = targetPath[prefix.Length..];
        var bangIdx = body.IndexOf('!');
        if (bangIdx > 0) body = body[..bangIdx];
        var underIdx = body.IndexOf('_');
        if (underIdx > 0) body = body[..underIdx];
        var dotIdx = body.LastIndexOf('.');
        if (dotIdx >= 0 && dotIdx < body.Length - 1)
        {
            body = body[(dotIdx + 1)..];
        }

        return NormalizeToken(body);
    }

    private static string NormalizeToken(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var chars = input.Where(char.IsLetterOrDigit).ToArray();
        return new string(chars).ToLowerInvariant();
    }

    private static uint FindUwpInnerProcessId(IntPtr frameHwnd, uint framePid)
    {
        uint foundPid = 0;
        EnumChildWindows(frameHwnd, (childHwnd, _) =>
        {
            GetWindowThreadProcessId(childHwnd, out var childPid);
            if (childPid != 0 && childPid != framePid)
            {
                foundPid = childPid;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return foundPid;
    }

    private static (string Name, string ExePath) QueryProcessNameAndPath(uint pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var buf = new char[1024];
                var size = (uint)buf.Length;
                if (QueryFullProcessImageName(handle, 0, buf, ref size) && size > 0)
                {
                    var exePath = new string(buf, 0, (int)size);
                    var procName = Path.GetFileNameWithoutExtension(exePath);
                    return (procName, exePath);
                }
            }
            catch { }
            finally
            {
                CloseHandle(handle);
            }
        }

        try
        {
            using var p = Process.GetProcessById((int)pid);
            return (p.ProcessName, string.Empty);
        }
        catch
        {
            return (string.Empty, string.Empty);
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, [Out] char[] lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, [In] ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int iStretchMode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetBrushOrgEx(IntPtr hdc, int nXOrg, int nYOrg, IntPtr lppt);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(
        IntPtr hdcDest, int nXOriginDest, int nYOriginDest, int nWidthDest, int nHeightDest,
        IntPtr hdcSrc, int nXOriginSrc, int nYOriginSrc, int nWidthSrc, int nHeightSrc, uint dwRop);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, [Out] char[] lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
