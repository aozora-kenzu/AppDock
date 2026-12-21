using System.Runtime.InteropServices;
using AppDock.Core.Models;
using AppDock.Core.Services;

namespace AppDock.App.Services;

public sealed class InstalledWindowsApp
{
    public string Name { get; init; } = string.Empty;
    public string TargetPath { get; init; } = string.Empty;
    public string OriginPath { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;
    public string WorkingDirectory { get; init; } = string.Empty;
    public string IconPath { get; init; } = string.Empty;
    public string Category { get; init; } = "Windows";
    public LaunchTargetKind TargetKind { get; init; } = LaunchTargetKind.Executable;
    public bool IsStoreApp { get; init; }
    public string SourceBadge => IsStoreApp ? "STORE" : "DESKTOP";
}

// Memindai daftar aplikasi Windows yang sudah terinstall secara READ-ONLY (Start Menu + shell:AppsFolder)
// Zero Registry write & Zero %AppData% write
public sealed class InstalledAppsScannerService
{
    private static readonly string[] NoiseNameTokens =
    [
        "uninstall", "remove ", "readme", "read me", "release notes", "changelog",
        "documentation", "manual", "license", "website", "homepage", "visit ",
        "help", "user guide", "check for updates", "update ", "updater",
        "command prompt here", "release note", "faq"
    ];

    private static readonly string[] NoiseTargetTokens =
    [
        "unins000", "uninst", "uninstall", "msiexec.exe", "hh.exe", "winhlp32"
    ];

    private readonly ShortcutResolverService _resolver;

    public InstalledAppsScannerService(ShortcutResolverService resolver)
    {
        _resolver = resolver;
    }

    public IReadOnlyList<InstalledWindowsApp> ScanInstalledApps(CancellationToken cancellationToken = default)
    {
        var results = new List<InstalledWindowsApp>();
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Pindai shortcut Start Menu (All Users & Current User) — read-only
        var startMenuRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        foreach (var root in startMenuRoots)
        {
            if (cancellationToken.IsCancellationRequested) break;
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            ScanStartMenuFolder(root, root, results, seenTargets, seenNames, cancellationToken);
        }

        // 2. Pindai shell:AppsFolder (Microsoft Store / UWP / Windows built-in apps) via STA COM thread
        if (!cancellationToken.IsCancellationRequested)
        {
            foreach (var storeApp in EnumerateShellAppsFolderSafe())
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (string.IsNullOrWhiteSpace(storeApp.Name) || string.IsNullOrWhiteSpace(storeApp.TargetPath)) continue;
                if (IsNoiseName(storeApp.Name)) continue;

                // Jika sudah ada versi desktop dengan nama persis sama, utamakan versi desktop agar path & ikon native
                if (seenNames.Contains(storeApp.Name)) continue;
                if (!seenTargets.Add(storeApp.TargetPath)) continue;

                seenNames.Add(storeApp.Name);
                results.Add(storeApp);
            }
        }

        return results
            .OrderBy(static a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void ScanStartMenuFolder(
        string rootDir,
        string currentDir,
        List<InstalledWindowsApp> results,
        HashSet<string> seenTargets,
        HashSet<string> seenNames,
        CancellationToken cancellationToken)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(currentDir);
        }
        catch
        {
            return;
        }

        foreach (var file in files)
        {
            if (cancellationToken.IsCancellationRequested) return;
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                var resolved = _resolver.Resolve(file);
                var name = resolved.DisplayName.Trim();
                if (string.IsNullOrWhiteSpace(name) || IsNoiseName(name)) continue;

                var target = resolved.TargetPath?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(target)) continue;

                // Abaikan shortcut yang menunjuk ke uninstaller / file dokumentasi non-aplikasi
                if (IsNoiseTarget(target)) continue;

                var targetExt = Path.GetExtension(target);
                var isWeb = PortableStorageService.IsWebOrUri(target);
                if (!isWeb)
                {
                    if (!File.Exists(target)) continue;
                    if (!targetExt.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                        !targetExt.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                        !targetExt.Equals(".bat", StringComparison.OrdinalIgnoreCase) &&
                        !targetExt.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                else if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    // Lewati shortcut tautan website dokumentasi di Start Menu
                    continue;
                }

                var dedupKey = string.IsNullOrWhiteSpace(resolved.Arguments)
                    ? target
                    : $"{target}|{resolved.Arguments}";
                if (!seenTargets.Add(dedupKey)) continue;

                var category = InferCategoryFromStartMenu(rootDir, currentDir);
                var iconPath = !string.IsNullOrWhiteSpace(resolved.IconLocation) && File.Exists(resolved.IconLocation)
                    ? resolved.IconLocation
                    : target;

                seenNames.Add(name);
                results.Add(new InstalledWindowsApp
                {
                    Name = name,
                    TargetPath = target,
                    OriginPath = file,
                    Arguments = resolved.Arguments,
                    WorkingDirectory = resolved.WorkingDirectory,
                    IconPath = iconPath,
                    Category = category,
                    TargetKind = resolved.TargetKind,
                    IsStoreApp = false
                });
            }
            catch
            {
                // Lewati shortcut rusak/tidak terbaca
            }
        }

        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(currentDir);
        }
        catch
        {
            return;
        }

        foreach (var sub in subDirs)
        {
            if (cancellationToken.IsCancellationRequested) return;
            var dirName = Path.GetFileName(sub);
            if (dirName.Equals("Startup", StringComparison.OrdinalIgnoreCase)) continue;
            ScanStartMenuFolder(rootDir, sub, results, seenTargets, seenNames, cancellationToken);
        }
    }

    private static string InferCategoryFromStartMenu(string rootDir, string currentDir)
    {
        try
        {
            var rel = Path.GetRelativePath(rootDir, currentDir);
            if (string.IsNullOrWhiteSpace(rel) || rel == ".")
            {
                return "Windows";
            }

            var firstSegment = rel.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            return string.IsNullOrWhiteSpace(firstSegment) ? "Windows" : firstSegment;
        }
        catch
        {
            return "Windows";
        }
    }

    private static bool IsNoiseName(string name)
    {
        foreach (var token in NoiseNameTokens)
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsNoiseTarget(string target)
    {
        var fileName = Path.GetFileName(target);
        foreach (var token in NoiseTargetTokens)
        {
            if (fileName.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    // ==================== SHELL:APPSFOLDER COM ENUMERATION (STA THREAD) ====================

    private static List<InstalledWindowsApp> EnumerateShellAppsFolderSafe()
    {
        var list = new List<InstalledWindowsApp>();
        var sync = new object();
        using var cts = new CancellationTokenSource();
        var token = cts.Token;

        var thread = new Thread(() =>
        {
            try
            {
                EnumerateShellAppsFolderCore(list, sync, token);
            }
            catch
            {
                // Fallback senyap jika Shell COM tidak tersedia
            }
        });

        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (!thread.Join(TimeSpan.FromSeconds(5)))
        {
            cts.Cancel();
            thread.Join(TimeSpan.FromMilliseconds(250));
        }

        // Kembalikan salinan snapshot terisolasi agar tidak pernah race dengan thread STA
        lock (sync)
        {
            return new List<InstalledWindowsApp>(list);
        }
    }

    private static void EnumerateShellAppsFolderCore(
        List<InstalledWindowsApp> output,
        object sync,
        CancellationToken cancellationToken)
    {
        var folderIdApps = new Guid("1E87508D-89C2-42F0-8A7E-645A0F50CA58");
        var iidShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        var bhidEnumItems = new Guid("94F60519-2850-4924-AA5A-D15E84868039");
        var iidEnumShellItems = new Guid("70629033-E363-4A28-A567-0DB78006E6D7");
        var pkeyAppUserModelId = new PROPERTYKEY
        {
            fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
            pid = 5
        };

        var hr = SHGetKnownFolderItem(ref folderIdApps, 0, IntPtr.Zero, ref iidShellItem, out var folderObj);
        if (hr != 0 || folderObj is not IShellItem folderItem)
        {
            return;
        }

        IEnumShellItems? enumerator = null;
        try
        {
            hr = folderItem.BindToHandler(IntPtr.Zero, ref bhidEnumItems, ref iidEnumShellItems, out var enumObj);
            if (hr != 0 || enumObj is not IEnumShellItems enumItems)
            {
                return;
            }

            enumerator = enumItems;
            var fetched = 0u;
            var batch = new IShellItem[1];

            while (!cancellationToken.IsCancellationRequested && enumerator.Next(1, batch, out fetched) == 0 && fetched == 1)
            {
                var item = batch[0];
                try
                {
                    if (item is not IShellItem2 item2) continue;

                    var namePtr = IntPtr.Zero;
                    var aumidPtr = IntPtr.Zero;
                    try
                    {
                        if (item2.GetDisplayName(0 /* SIGDN_NORMALDISPLAY */, out namePtr) != 0 || namePtr == IntPtr.Zero)
                        {
                            continue;
                        }

                        var displayName = Marshal.PtrToStringUni(namePtr)?.Trim() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(displayName)) continue;

                        if (item2.GetString(ref pkeyAppUserModelId, out aumidPtr) != 0 || aumidPtr == IntPtr.Zero)
                        {
                            continue;
                        }

                        var aumid = Marshal.PtrToStringUni(aumidPtr)?.Trim() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(aumid)) continue;

                        // Fokuskan shell:AppsFolder untuk aplikasi Store / UWP / Windows (AUMID umumnya mengandung '!' atau format paket)
                        // serta aplikasi sistem yang tidak ada di folder Start Menu biasa
                        var isPackaged = aumid.Contains('!');
                        var appItem = new InstalledWindowsApp
                        {
                            Name = displayName,
                            TargetPath = $"shell:AppsFolder\\{aumid}",
                            OriginPath = $"shell:AppsFolder\\{aumid}",
                            Arguments = string.Empty,
                            WorkingDirectory = string.Empty,
                            IconPath = $"shell:AppsFolder\\{aumid}",
                            Category = isPackaged ? "Windows Apps" : "Windows",
                            TargetKind = LaunchTargetKind.Shortcut,
                            IsStoreApp = isPackaged
                        };

                        lock (sync)
                        {
                            if (!cancellationToken.IsCancellationRequested)
                            {
                                output.Add(appItem);
                            }
                        }
                    }
                    finally
                    {
                        if (namePtr != IntPtr.Zero) Marshal.FreeCoTaskMem(namePtr);
                        if (aumidPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(aumidPtr);
                    }
                }
                finally
                {
                    if (item is not null)
                    {
                        try { Marshal.ReleaseComObject(item); } catch { }
                    }
                }
            }
        }
        finally
        {
            if (enumerator is not null) { try { Marshal.ReleaseComObject(enumerator); } catch { } }
            try { Marshal.ReleaseComObject(folderItem); } catch { }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        int GetParent(out IShellItem ppsi);
        int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport]
    [Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        int GetParent(out IShellItem ppsi);
        int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        int Compare(IShellItem psi, uint hint, out int piOrder);
        int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        int GetPropertyStoreWithCreateObject(int flags, [MarshalAs(UnmanagedType.IUnknown)] object punkCreateObject, ref Guid riid, out IntPtr ppv);
        int GetPropertyStoreForKeys(IntPtr rgKeys, uint cKeys, int flags, ref Guid riid, out IntPtr ppv);
        int GetPropertyDescriptionList(ref PROPERTYKEY keyType, ref Guid riid, out IntPtr ppv);
        int Update(IntPtr pbc);
        int GetProperty(ref PROPERTYKEY key, out IntPtr ppropvar);
        int GetCLSID(ref PROPERTYKEY key, out Guid pclsid);
        int GetFileTime(ref PROPERTYKEY key, out long pft);
        int GetInt32(ref PROPERTYKEY key, out int pi);
        int GetString(ref PROPERTYKEY key, out IntPtr ppsz);
    }

    [ComImport]
    [Guid("70629033-E363-4A28-A567-0DB78006E6D7")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint celt, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IShellItem[] rgelt, out uint pceltFetched);
        int Skip(uint celt);
        int Reset();
        int Clone(out IEnumShellItems ppenum);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderItem(
        ref Guid rfid,
        uint flags,
        IntPtr hToken,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
}
