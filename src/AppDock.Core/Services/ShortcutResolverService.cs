using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

public sealed class ResolvedShortcutInfo
{
    public string DisplayName { get; set; } = string.Empty;
    public string OriginPath { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string IconLocation { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public LaunchTargetKind TargetKind { get; set; } = LaunchTargetKind.Executable;
}

// Menyelesaikan target dari .lnk (Windows Shell Link COM), .url (INI), .exe, .bat, .cmd, dan .ps1
public sealed class ShortcutResolverService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".bat", ".cmd", ".ps1", ".url"
    };

    public static bool IsSupportedFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var ext = Path.GetExtension(filePath);
        return SupportedExtensions.Contains(ext);
    }

    public static LaunchTargetKind ClassifyExtension(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".exe" => LaunchTargetKind.Executable,
            ".lnk" => LaunchTargetKind.Shortcut,
            ".bat" or ".cmd" => LaunchTargetKind.BatchScript,
            ".ps1" => LaunchTargetKind.PowerShellScript,
            ".url" => LaunchTargetKind.InternetShortcut,
            _ => LaunchTargetKind.Other
        };
    }

    public ResolvedShortcutInfo Resolve(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        var cleanName = CleanDisplayName(Path.GetFileNameWithoutExtension(fullPath));

        return ext switch
        {
            ".lnk" => ResolveLnk(fullPath, cleanName),
            ".url" => ResolveUrlFile(fullPath, cleanName),
            _ => new ResolvedShortcutInfo
            {
                DisplayName = cleanName,
                OriginPath = fullPath,
                TargetPath = fullPath,
                WorkingDirectory = Path.GetDirectoryName(fullPath) ?? string.Empty,
                IconLocation = fullPath,
                TargetKind = ClassifyExtension(fullPath)
            }
        };
    }

    public static ResolvedShortcutInfo ResolveUrlFile(string urlFilePath, string? fallbackName = null)
    {
        var displayName = string.IsNullOrWhiteSpace(fallbackName)
            ? CleanDisplayName(Path.GetFileNameWithoutExtension(urlFilePath))
            : fallbackName;

        var info = new ResolvedShortcutInfo
        {
            DisplayName = displayName,
            OriginPath = urlFilePath,
            TargetPath = urlFilePath,
            WorkingDirectory = Path.GetDirectoryName(urlFilePath) ?? string.Empty,
            IconLocation = urlFilePath,
            TargetKind = LaunchTargetKind.InternetShortcut
        };

        try
        {
            var lines = File.ReadAllLines(urlFilePath, Encoding.UTF8);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                {
                    var url = line[4..].Trim();
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        info.TargetPath = url;
                    }
                }
                else if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                {
                    var icon = line[9..].Trim();
                    if (!string.IsNullOrWhiteSpace(icon))
                    {
                        info.IconLocation = icon;
                    }
                }
            }
        }
        catch
        {
            // Gunakan path file .url asli sebagai fallback
        }

        return info;
    }

    private static ResolvedShortcutInfo ResolveLnk(string lnkPath, string fallbackName)
    {
        var result = new ResolvedShortcutInfo
        {
            DisplayName = fallbackName,
            OriginPath = lnkPath,
            TargetPath = lnkPath,
            WorkingDirectory = Path.GetDirectoryName(lnkPath) ?? string.Empty,
            IconLocation = lnkPath,
            TargetKind = LaunchTargetKind.Shortcut
        };

        try
        {
            var shellLink = (IShellLinkW)new ShellLinkCoClass();
            try
            {
                var persistFile = (IPersistFile)shellLink;
                persistFile.Load(lnkPath, 0);

                var targetBuf = new StringBuilder(1024);
                shellLink.GetPath(targetBuf, targetBuf.Capacity, IntPtr.Zero, 0);
                var resolvedTarget = targetBuf.ToString().Trim();

                var argsBuf = new StringBuilder(1024);
                shellLink.GetArguments(argsBuf, argsBuf.Capacity);

                var workDirBuf = new StringBuilder(1024);
                shellLink.GetWorkingDirectory(workDirBuf, workDirBuf.Capacity);

                var descBuf = new StringBuilder(1024);
                shellLink.GetDescription(descBuf, descBuf.Capacity);

                var iconBuf = new StringBuilder(1024);
                shellLink.GetIconLocation(iconBuf, iconBuf.Capacity, out _);

                if (!string.IsNullOrWhiteSpace(resolvedTarget))
                {
                    result.TargetPath = resolvedTarget;
                    var resolvedKind = ClassifyExtension(resolvedTarget);
                    result.TargetKind = resolvedKind == LaunchTargetKind.Other
                        ? LaunchTargetKind.Shortcut
                        : resolvedKind;
                }

                result.Arguments = argsBuf.ToString().Trim();
                var workDir = workDirBuf.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(workDir))
                {
                    result.WorkingDirectory = workDir;
                }
                else if (!string.IsNullOrWhiteSpace(resolvedTarget) && !PortableStorageService.IsWebOrUri(resolvedTarget))
                {
                    result.WorkingDirectory = Path.GetDirectoryName(resolvedTarget) ?? result.WorkingDirectory;
                }

                result.Description = descBuf.ToString().Trim();
                var iconPath = iconBuf.ToString().Trim();
                result.IconLocation = !string.IsNullOrWhiteSpace(iconPath)
                    ? Environment.ExpandEnvironmentVariables(iconPath)
                    : (!string.IsNullOrWhiteSpace(resolvedTarget) ? resolvedTarget : lnkPath);
            }
            finally
            {
                Marshal.FinalReleaseComObject(shellLink);
            }
        }
        catch
        {
            // Jika COM gagal membaca .lnk (mis. MSI advertised shortcut), tetap luncurkan .lnk langsung
        }

        return result;
    }

    public static string CleanDisplayName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return "Untitled App";
        }

        var cleaned = rawName.Replace('_', ' ').Trim();
        if (cleaned.EndsWith(" - Shortcut", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[..^" - Shortcut".Length].Trim();
        }

        return string.IsNullOrWhiteSpace(cleaned) ? rawName.Trim() : cleaned;
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
