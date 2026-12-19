using System.Text;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

// Layanan pencatatan log aplikasi ke memori (live logs UI) dan file harian di data/logs/
public sealed class LogService
{
    private const int MaxInMemoryEntries = 500;
    private readonly object _gate = new();
    private readonly List<LogEntry> _entries = [];
    private readonly string _logsDir;

    public event Action<LogEntry>? EntryAdded;

    public LogService(string logsDir)
    {
        _logsDir = logsDir;
        Directory.CreateDirectory(_logsDir);
    }

    public IReadOnlyList<LogEntry> GetSnapshot()
    {
        lock (_gate)
        {
            return _entries.ToArray();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    public void Info(string category, string message) => Write(AppLogLevel.Info, category, message);
    public void Success(string category, string message) => Write(AppLogLevel.Success, category, message);
    public void Warning(string category, string message) => Write(AppLogLevel.Warning, category, message);
    public void Error(string category, string message) => Write(AppLogLevel.Error, category, message);

    public void Write(AppLogLevel level, string category, string message)
    {
        var safeMessage = SecretMasker.Redact(message);
        var entry = new LogEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Level = level,
            Category = string.IsNullOrWhiteSpace(category) ? "App" : category.Trim(),
            Message = safeMessage
        };

        lock (_gate)
        {
            _entries.Add(entry);
            if (_entries.Count > MaxInMemoryEntries)
            {
                _entries.RemoveAt(0);
            }

            try
            {
                var logFile = Path.Combine(_logsDir, $"appdock-{DateTime.Now:yyyy-MM-dd}.log");
                var line = $"[{entry.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}] [{entry.LevelTag}] [{entry.Category}] {entry.Message}{Environment.NewLine}";
                File.AppendAllText(logFile, line, Encoding.UTF8);
            }
            catch
            {
                // Jangan sampai kegagalan tulis log menghentikan aplikasi
            }
        }

        EntryAdded?.Invoke(entry);
    }
}
