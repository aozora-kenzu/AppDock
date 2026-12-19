using System.Reflection;

namespace AppDock.Core.Models;

// Informasi versi dan metadata standar AppDock
public static class AppVersionInfo
{
    public const string AppName = "AppDock";
    public const string Tagline = "Universal Portable Windows Application Launcher";
    public const string StackSummary = ".NET 10 + Avalonia UI 12 + CommunityToolkit.Mvvm (Portable Single-File)";
    public const string RepoOwner = "aozora-kenzu";
    public const string RepoName = "AppDock";
    public const string Developer = "Aozora Kenzu";
    public const string Organization = "AKZ Team";
    public const string Email = "aozora@botsec.dev";
    public const string Website = "https://botsec.dev";
    public const string TelegramHandle = "@AozoraKZ";
    public const string TelegramUrl = "https://t.me/AozoraKZ";
    public const string GitHubUrl = "https://github.com/aozora-kenzu";
    public static string RepoUrl => $"{GitHubUrl}/{RepoName}";
    public const string LicenseText = "MIT License (Copyright \u00A9 2026 Aozora Kenzu / AKZ Team)";

    public static string CurrentVersion
    {
        get
        {
            var entry = Assembly.GetEntryAssembly() ?? typeof(AppVersionInfo).Assembly;
            var info = entry.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var clean = info.Split('+')[0].Trim();
                if (!string.IsNullOrWhiteSpace(clean))
                {
                    return clean;
                }
            }

            var ver = entry.GetName().Version;
            return ver is null ? "1.0.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
        }
    }

    public static string DisplayVersion => $"v{CurrentVersion}";
}
