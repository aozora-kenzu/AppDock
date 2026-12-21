using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.Services;

// Mengekstrak ikon resolusi tinggi dari .exe/.lnk/.ico/gambar lalu menyimpannya sebagai PNG cache di data/icons-cache/
public sealed class IconExtractionService
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    private sealed record EntryIconCacheItem(string SourceSignature, Avalonia.Media.Imaging.Bitmap? Bitmap);

    private readonly PortableStorageService _storage;
    private readonly ConcurrentDictionary<string, Avalonia.Media.Imaging.Bitmap?> _memoryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, EntryIconCacheItem> _entryIconCache = new(StringComparer.OrdinalIgnoreCase);

    public IconExtractionService(PortableStorageService storage)
    {
        _storage = storage;
    }

    public Avalonia.Media.Imaging.Bitmap? LoadAppIcon(AppEntry entry)
    {
        var sourceSignature = BuildEntrySourceSignature(entry);

        // Fast-path O(1) di RAM: hindari File.Exists / GetLastWriteTimeUtc / SHA-256 pada setiap ketikan pencarian,
        // tetapi otomatis invalidasi bila CustomIconPath, TargetPath, atau OriginPath berubah
        if (!string.IsNullOrWhiteSpace(entry.Id) &&
            _entryIconCache.TryGetValue(entry.Id, out var fastEntry) &&
            string.Equals(fastEntry.SourceSignature, sourceSignature, StringComparison.OrdinalIgnoreCase))
        {
            return fastEntry.Bitmap;
        }

        var iconSource = ResolveIconSourcePath(entry);
        if (string.IsNullOrWhiteSpace(iconSource))
        {
            if (!string.IsNullOrWhiteSpace(entry.Id)) _entryIconCache[entry.Id] = new EntryIconCacheItem(sourceSignature, null);
            return null;
        }

        var cacheKey = ComputeCacheFileName(iconSource);
        if (_memoryCache.TryGetValue(cacheKey, out var cachedBitmap))
        {
            if (!string.IsNullOrWhiteSpace(entry.Id)) _entryIconCache[entry.Id] = new EntryIconCacheItem(sourceSignature, cachedBitmap);
            return cachedBitmap;
        }

        var cachePath = Path.Combine(_storage.IconsCacheDir, cacheKey);
        if (!File.Exists(cachePath))
        {
            TryExtractToPng(iconSource, cachePath);
        }

        if (File.Exists(cachePath))
        {
            entry.CachedIconFile = cacheKey;
            var bmp = LoadBitmapSafe(cachePath);
            _memoryCache[cacheKey] = bmp;
            if (!string.IsNullOrWhiteSpace(entry.Id)) _entryIconCache[entry.Id] = new EntryIconCacheItem(sourceSignature, bmp);
            return bmp;
        }

        if (!string.IsNullOrWhiteSpace(entry.Id)) _entryIconCache[entry.Id] = new EntryIconCacheItem(sourceSignature, null);
        return null;
    }

    // Kosongkan fast-path per entri (mis. setelah rescan/watcher) agar perubahan timestamp exe/ikon terdeteksi ulang lewat ComputeCacheFileName
    public void ClearEntryFastCache()
    {
        _entryIconCache.Clear();
    }

    private static string BuildEntrySourceSignature(AppEntry entry)
    {
        return $"{entry.CustomIconPath?.Trim()}|{entry.TargetPath?.Trim()}|{entry.OriginPath?.Trim()}";
    }

    // Memuat ikon preview untuk daftar Windows Installed Apps (termasuk shell:AppsFolder\...) menggunakan cache bersama
    public Avalonia.Media.Imaging.Bitmap? LoadIconFromSource(string? primaryPath, string? fallbackPath = null)
    {
        var source = ResolveDirectIconSource(primaryPath) ?? ResolveDirectIconSource(fallbackPath);
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        var cacheKey = ComputeCacheFileName(source);
        if (_memoryCache.TryGetValue(cacheKey, out var cachedBitmap))
        {
            return cachedBitmap;
        }

        var cachePath = Path.Combine(_storage.IconsCacheDir, cacheKey);
        if (!File.Exists(cachePath))
        {
            TryExtractToPng(source, cachePath);
        }

        if (File.Exists(cachePath))
        {
            var bmp = LoadBitmapSafe(cachePath);
            _memoryCache[cacheKey] = bmp;
            return bmp;
        }

        return null;
    }

    private string? ResolveDirectIconSource(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;
        var trimmed = rawPath.Trim();
        if (trimmed.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var resolved = _storage.ResolveRuntimePath(trimmed);
        return !string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved) ? resolved : null;
    }

    public void InvalidateEntryIcon(AppEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Id))
        {
            _entryIconCache.TryRemove(entry.Id, out _);
        }

        var iconSource = ResolveIconSourcePath(entry);
        if (!string.IsNullOrWhiteSpace(iconSource))
        {
            var cacheKey = ComputeCacheFileName(iconSource);
            _memoryCache.TryRemove(cacheKey, out _);
            var cachePath = Path.Combine(_storage.IconsCacheDir, cacheKey);
            try { if (File.Exists(cachePath)) File.Delete(cachePath); } catch { }
        }

        if (!string.IsNullOrWhiteSpace(entry.CachedIconFile))
        {
            _memoryCache.TryRemove(entry.CachedIconFile, out _);
            var oldPath = Path.Combine(_storage.IconsCacheDir, entry.CachedIconFile);
            try { if (File.Exists(oldPath)) File.Delete(oldPath); } catch { }
            entry.CachedIconFile = string.Empty;
        }
    }

    private string ResolveIconSourcePath(AppEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.CustomIconPath))
        {
            if (entry.CustomIconPath.Trim().StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                return entry.CustomIconPath.Trim();
            }
            var custom = _storage.ResolveRuntimePath(entry.CustomIconPath);
            if (File.Exists(custom))
            {
                return custom;
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.TargetPath) &&
            entry.TargetPath.Trim().StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return entry.TargetPath.Trim();
        }

        var target = _storage.ResolveRuntimePath(entry.TargetPath);
        if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
        {
            return target;
        }

        if (!string.IsNullOrWhiteSpace(entry.OriginPath) &&
            entry.OriginPath.Trim().StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return entry.OriginPath.Trim();
        }

        var origin = _storage.ResolveRuntimePath(entry.OriginPath);
        if (!string.IsNullOrWhiteSpace(origin) && File.Exists(origin))
        {
            return origin;
        }

        return string.Empty;
    }

    private static string ComputeCacheFileName(string sourcePath)
    {
        var normalized = sourcePath.Trim().ToLowerInvariant();
        var stamp = !normalized.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && File.Exists(sourcePath)
            ? File.GetLastWriteTimeUtc(sourcePath).Ticks.ToString()
            : "0";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{normalized}|{stamp}")))[..20];
        return $"icon_{hash}.png";
    }

    private static bool TryExtractToPng(string sourcePath, string outputPngPath)
    {
        try
        {
            if (sourcePath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                return TryExtractShellItemIconToPng(sourcePath, outputPngPath);
            }

            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
            {
                using var img = Image.FromFile(sourcePath);
                using var resized = new System.Drawing.Bitmap(48, 48, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(resized))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawImage(img, 0, 0, 48, 48);
                }
                resized.Save(outputPngPath, ImageFormat.Png);
                return true;
            }

            if (ext == ".ico")
            {
                using var ico = new Icon(sourcePath, 48, 48);
                using var bmp = ico.ToBitmap();
                bmp.Save(outputPngPath, ImageFormat.Png);
                return true;
            }

            // Coba ekstraksi via PrivateExtractIcons (resolusi tinggi 48x48 / 64x64) untuk .exe/.dll
            if (ext is ".exe" or ".dll")
            {
                var hIcons = new IntPtr[1];
                var ids = new uint[1];
                var extracted = PrivateExtractIcons(sourcePath, 0, 48, 48, hIcons, ids, 1, 0);
                if (extracted > 0 && hIcons[0] != IntPtr.Zero)
                {
                    try
                    {
                        using var icon = Icon.FromHandle(hIcons[0]);
                        using var bmp = icon.ToBitmap();
                        bmp.Save(outputPngPath, ImageFormat.Png);
                        return true;
                    }
                    finally
                    {
                        DestroyIcon(hIcons[0]);
                    }
                }
            }

            // Fallback: SHGetFileInfo untuk .lnk, .bat, .ps1, .url, dan executable tanpa ikon embedded
            var shinfo = new SHFILEINFO();
            var flags = SHGFI_ICON | SHGFI_LARGEICON;
            if (!File.Exists(sourcePath))
            {
                flags |= SHGFI_USEFILEATTRIBUTES;
            }

            var res = SHGetFileInfo(sourcePath, FILE_ATTRIBUTE_NORMAL, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
            if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
            {
                try
                {
                    using var icon = Icon.FromHandle(shinfo.hIcon);
                    using var bmp = icon.ToBitmap();
                    bmp.Save(outputPngPath, ImageFormat.Png);
                    return true;
                }
                finally
                {
                    DestroyIcon(shinfo.hIcon);
                }
            }

            using var assoc = Icon.ExtractAssociatedIcon(sourcePath);
            if (assoc is not null)
            {
                using var bmp = assoc.ToBitmap();
                bmp.Save(outputPngPath, ImageFormat.Png);
                return true;
            }
        }
        catch
        {
            // Fallback ke ikon vektor bawaan di UI
        }

        return false;
    }

    private static Avalonia.Media.Imaging.Bitmap? LoadBitmapSafe(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            return new Avalonia.Media.Imaging.Bitmap(fs);
        }
        catch
        {
            return null;
        }
    }

    // Ekstraksi ikon 32-bit transparan untuk aplikasi UWP / Microsoft Store (shell:AppsFolder\<AUMID>)
    private static bool TryExtractShellItemIconToPng(string parsingName, string outputPngPath)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return ExtractShellItemIconCore(parsingName, outputPngPath);
        }

        var ok = false;
        var thread = new Thread(() =>
        {
            try { ok = ExtractShellItemIconCore(parsingName, outputPngPath); } catch { }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(3));
        return ok;
    }

    private static bool ExtractShellItemIconCore(string parsingName, string outputPngPath)
    {
        var iidImageFactory = new Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B");
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iidImageFactory, out var factoryObj) != 0 ||
            factoryObj is not IShellItemImageFactory factory)
        {
            return false;
        }

        var hBitmap = IntPtr.Zero;
        try
        {
            var size = new SIZE { cx = 48, cy = 48 };
            // SIIGBF_BIGGERSIZEOK (0x01) | SIIGBF_ICONONLY (0x04)
            var hr = factory.GetImage(size, 0x05, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(size, 0x01, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    return false;
                }
            }

            return SaveHBitmapWithAlphaToPng(hBitmap, outputPngPath);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) { try { DeleteObject(hBitmap); } catch { } }
            try { Marshal.ReleaseComObject(factory); } catch { }
        }
    }

    private static bool SaveHBitmapWithAlphaToPng(IntPtr hBitmap, string outputPngPath)
    {
        var bmpInfo = new BITMAP();
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), ref bmpInfo) == 0 ||
            bmpInfo.bmWidth <= 0 || bmpInfo.bmHeight <= 0)
        {
            return false;
        }

        var width = bmpInfo.bmWidth;
        var height = bmpInfo.bmHeight;
        var bi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 // BI_RGB
        };

        var pixels = new byte[width * height * 4];
        var hdc = GetDC(IntPtr.Zero);
        try
        {
            var lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bi, 0);
            if (lines == 0) return false;
        }
        finally
        {
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
        }

        // Cek apakah ada alpha channel; bila semua 0 (bitmap non-alpha), set alpha = 255
        var hasAnyAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0) { hasAnyAlpha = true; break; }
        }
        if (!hasAnyAlpha)
        {
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        }

        using var managed = new System.Drawing.Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = managed.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            managed.UnlockBits(data);
        }

        managed.Save(outputPngPath, ImageFormat.Png);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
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

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbmp,
        uint uStartScan,
        uint cScanLines,
        [Out] byte[] lpvBits,
        ref BITMAPINFOHEADER lpbi,
        uint uUsage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(
        string szFileName,
        int nIconIndex,
        int cxIcon,
        int cyIcon,
        IntPtr[] phicon,
        uint[] piconid,
        uint nIcons,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
