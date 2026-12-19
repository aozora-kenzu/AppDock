namespace AppDock.Core.Models;

public enum LaunchTargetKind
{
    Executable,
    Shortcut,
    BatchScript,
    PowerShellScript,
    InternetShortcut,
    Other
}

public enum LaunchWindowMode
{
    Normal,
    Minimized,
    Hidden
}

// Representasi satu entri aplikasi/shortcut yang tersimpan di katalog AppDock
public sealed class AppEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public List<string> Tags { get; set; } = [];
    public string? SourceId { get; set; }
    public string OriginPath { get; set; } = string.Empty;
    public LaunchTargetKind TargetKind { get; set; } = LaunchTargetKind.Executable;
    public bool RunAsAdmin { get; set; }
    public LaunchWindowMode WindowMode { get; set; } = LaunchWindowMode.Normal;
    public bool IsPinned { get; set; }
    public int SortOrder { get; set; }
    public string CustomIconPath { get; set; } = string.Empty;
    public string CachedIconFile { get; set; } = string.Empty;
    public int LaunchCount { get; set; }
    public DateTimeOffset? LastLaunchedUtc { get; set; }
    public DateTimeOffset AddedUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool UserEdited { get; set; }
    public bool IsMissing { get; set; }
    public string Description { get; set; } = string.Empty;
}
