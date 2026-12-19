using System.Diagnostics;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

public sealed class LaunchResult
{
    public bool Success { get; init; }
    public int? ProcessId { get; init; }
    public string Message { get; init; } = string.Empty;
}

// Menjalankan aplikasi target (.exe, .lnk, .bat, .cmd, .ps1, .url) dengan kontrol argumen, working dir, Run as Admin, dan Window Mode
public sealed class ProcessLauncherService
{
    private readonly PortableStorageService _storage;

    public ProcessLauncherService(PortableStorageService storage)
    {
        _storage = storage;
    }

    public LaunchResult Launch(AppEntry entry, bool forceAdmin = false)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var resolvedTarget = _storage.ResolveRuntimePath(entry.TargetPath);
        if (string.IsNullOrWhiteSpace(resolvedTarget))
        {
            return new LaunchResult { Success = false, Message = "Target path is empty." };
        }

        var isWeb = PortableStorageService.IsWebOrUri(resolvedTarget);
        if (!isWeb && !File.Exists(resolvedTarget) && !Directory.Exists(resolvedTarget))
        {
            entry.IsMissing = true;
            return new LaunchResult
            {
                Success = false,
                Message = $"Target file not found: {resolvedTarget}"
            };
        }

        entry.IsMissing = false;
        var resolvedWorkDir = _storage.ResolveRuntimePath(entry.WorkingDirectory);
        if (string.IsNullOrWhiteSpace(resolvedWorkDir) && !isWeb)
        {
            resolvedWorkDir = Path.GetDirectoryName(resolvedTarget) ?? string.Empty;
        }

        var runAdmin = forceAdmin || entry.RunAsAdmin;
        var psi = BuildProcessStartInfo(entry, resolvedTarget, resolvedWorkDir, runAdmin);

        try
        {
            var proc = Process.Start(psi);
            entry.LaunchCount++;
            entry.LastLaunchedUtc = DateTimeOffset.UtcNow;

            var pid = proc?.Id;
            return new LaunchResult
            {
                Success = true,
                ProcessId = pid,
                Message = pid.HasValue
                    ? $"Launched '{entry.Name}' (PID {pid.Value})."
                    : $"Launched '{entry.Name}'."
            };
        }
        catch (Exception ex)
        {
            return new LaunchResult
            {
                Success = false,
                Message = $"Failed to launch '{entry.Name}': {ex.Message}"
            };
        }
    }

    // Meluncurkan target ad-hoc (misalnya aplikasi Start Menu Windows / Microsoft Store langsung dari Tab 1 Launchpad)
    public LaunchResult LaunchAdHoc(
        string name,
        string targetPath,
        string originPath,
        string arguments,
        string workingDirectory,
        LaunchTargetKind targetKind)
    {
        var ephemeral = new AppEntry
        {
            Name = name,
            TargetPath = targetPath,
            OriginPath = originPath,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            TargetKind = targetKind,
            WindowMode = LaunchWindowMode.Normal
        };

        return Launch(ephemeral, forceAdmin: false);
    }

    public void OpenContainingFolder(AppEntry entry)
    {
        var target = _storage.ResolveRuntimePath(entry.TargetPath);
        if (string.IsNullOrWhiteSpace(target) || PortableStorageService.IsWebOrUri(target))
        {
            var origin = _storage.ResolveRuntimePath(entry.OriginPath);
            if (!string.IsNullOrWhiteSpace(origin) && File.Exists(origin))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{origin}\"") { UseShellExecute = true });
            }
            return;
        }

        if (File.Exists(target))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
        }
        else if (Directory.Exists(target))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
        }
        else
        {
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"") { UseShellExecute = true });
            }
        }
    }

    public static void OpenExternalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    public static void OpenFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"") { UseShellExecute = true });
    }

    internal static ProcessStartInfo BuildProcessStartInfo(
        AppEntry entry,
        string resolvedTarget,
        string resolvedWorkDir,
        bool runAdmin)
    {
        var windowStyle = entry.WindowMode switch
        {
            LaunchWindowMode.Minimized => ProcessWindowStyle.Minimized,
            LaunchWindowMode.Hidden => ProcessWindowStyle.Hidden,
            _ => ProcessWindowStyle.Normal
        };

        // Aplikasi UWP / Microsoft Store (shell:AppsFolder\<AUMID>) diluncurkan bersih melalui explorer.exe
        if (resolvedTarget.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = resolvedTarget,
                UseShellExecute = true,
                WindowStyle = windowStyle
            };
        }

        var ext = Path.GetExtension(resolvedTarget).ToLowerInvariant();
        if (entry.TargetKind == LaunchTargetKind.PowerShellScript || ext == ".ps1")
        {
            var shellExe = ResolvePowerShellExecutable();
            var extraArgs = string.IsNullOrWhiteSpace(entry.Arguments) ? string.Empty : $" {entry.Arguments}";
            var psiPs = new ProcessStartInfo
            {
                FileName = shellExe,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{resolvedTarget}\"{extraArgs}",
                WorkingDirectory = Directory.Exists(resolvedWorkDir) ? resolvedWorkDir : string.Empty,
                UseShellExecute = runAdmin || entry.WindowMode != LaunchWindowMode.Hidden,
                CreateNoWindow = entry.WindowMode == LaunchWindowMode.Hidden,
                WindowStyle = windowStyle
            };
            if (runAdmin)
            {
                psiPs.Verb = "runas";
                psiPs.UseShellExecute = true;
            }
            return psiPs;
        }

        if (entry.TargetKind == LaunchTargetKind.BatchScript || ext is ".bat" or ".cmd")
        {
            var extraArgs = string.IsNullOrWhiteSpace(entry.Arguments) ? string.Empty : $" {entry.Arguments}";
            var psiBat = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{resolvedTarget}\"{extraArgs}\"",
                WorkingDirectory = Directory.Exists(resolvedWorkDir) ? resolvedWorkDir : string.Empty,
                UseShellExecute = runAdmin || entry.WindowMode != LaunchWindowMode.Hidden,
                CreateNoWindow = entry.WindowMode == LaunchWindowMode.Hidden,
                WindowStyle = windowStyle
            };
            if (runAdmin)
            {
                psiBat.Verb = "runas";
                psiBat.UseShellExecute = true;
            }
            return psiBat;
        }

        var psi = new ProcessStartInfo
        {
            FileName = resolvedTarget,
            Arguments = entry.Arguments ?? string.Empty,
            WorkingDirectory = Directory.Exists(resolvedWorkDir) ? resolvedWorkDir : string.Empty,
            UseShellExecute = true,
            WindowStyle = windowStyle
        };

        if (runAdmin)
        {
            psi.Verb = "runas";
        }

        return psi;
    }

    private static string ResolvePowerShellExecutable()
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var pwsh = Path.Combine(segment.Trim(), "pwsh.exe");
                if (File.Exists(pwsh))
                {
                    return pwsh;
                }
            }
            catch
            {
            }
        }

        return "powershell.exe";
    }
}
