namespace AppDock.Core.Models;

public sealed class WindowStateData
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; } = 1220;
    public double Height { get; set; } = 780;
    public bool IsMaximized { get; set; }
    public bool HasSavedPosition { get; set; }
}

public enum AppLogLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed class LogEntry
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public AppLogLevel Level { get; init; } = AppLogLevel.Info;
    public string Category { get; init; } = "App";
    public string Message { get; init; } = string.Empty;

    public string LocalTimeText => TimestampUtc.ToLocalTime().ToString("HH:mm:ss");
    public string LevelTag => Level switch
    {
        AppLogLevel.Success => "OK",
        AppLogLevel.Warning => "WARN",
        AppLogLevel.Error => "ERR",
        _ => "INFO"
    };
}
