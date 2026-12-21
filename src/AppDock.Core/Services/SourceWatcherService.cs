using System.Collections.Concurrent;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

// Memantau folder sumber (Batch/Single) yang mengaktifkan AutoWatch dengan debounce agar aplikasi baru otomatis masuk katalog
public sealed class SourceWatcherService : IDisposable
{
    private readonly PortableStorageService _storage;
    private readonly LogService _log;
    private readonly ConcurrentDictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Timer> _debounceTimers = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public event Action<string>? SourceChanged;

    public SourceWatcherService(PortableStorageService storage, LogService log)
    {
        _storage = storage;
        _log = log;
    }

    public void SyncWatchers(IEnumerable<ScanSource> sources)
    {
        if (_disposed)
        {
            return;
        }

        ClearWatchers();

        foreach (var source in sources)
        {
            if (!source.Enabled || !source.AutoWatch)
            {
                continue;
            }

            var resolvedDir = _storage.ResolveRuntimePath(source.FolderPath);
            if (string.IsNullOrWhiteSpace(resolvedDir) || !Directory.Exists(resolvedDir))
            {
                continue;
            }

            try
            {
                var watcher = new FileSystemWatcher(resolvedDir)
                {
                    IncludeSubdirectories = source.MaxDepth > 1,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true
                };

                var capturedId = source.Id;
                FileSystemEventHandler onFsEvent = (_, e) =>
                {
                    if (ShouldTriggerForPath(e.FullPath))
                    {
                        ScheduleDebounce(capturedId);
                    }
                };
                RenamedEventHandler onRenamed = (_, e) =>
                {
                    if (ShouldTriggerForPath(e.FullPath) || ShouldTriggerForPath(e.OldFullPath))
                    {
                        ScheduleDebounce(capturedId);
                    }
                };

                watcher.Created += onFsEvent;
                watcher.Changed += onFsEvent;
                watcher.Deleted += onFsEvent;
                watcher.Renamed += onRenamed;
                watcher.Error += (_, _) => ScheduleDebounce(capturedId);

                _watchers[capturedId] = watcher;
            }
            catch (Exception ex)
            {
                _log.Warning("Watcher", $"Cannot watch '{source.Name}': {ex.Message}");
            }
        }
    }

    private void ScheduleDebounce(string sourceId)
    {
        if (_disposed)
        {
            return;
        }

        _debounceTimers.AddOrUpdate(
            sourceId,
            id => new Timer(_ => OnDebounceElapsed(id), null, TimeSpan.FromMilliseconds(900), Timeout.InfiniteTimeSpan),
            (_, existing) =>
            {
                try { existing.Change(TimeSpan.FromMilliseconds(900), Timeout.InfiniteTimeSpan); } catch { }
                return existing;
            });
    }

    private void OnDebounceElapsed(string sourceId)
    {
        if (_disposed)
        {
            return;
        }

        SourceChanged?.Invoke(sourceId);
    }

    private static bool ShouldTriggerForPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var ext = Path.GetExtension(path);
        return string.IsNullOrEmpty(ext) || ShortcutResolverService.IsSupportedFile(path);
    }

    private void ClearWatchers()
    {
        foreach (var kv in _watchers)
        {
            try
            {
                kv.Value.EnableRaisingEvents = false;
                kv.Value.Dispose();
            }
            catch
            {
            }
        }
        _watchers.Clear();

        foreach (var kv in _debounceTimers)
        {
            try { kv.Value.Dispose(); } catch { }
        }
        _debounceTimers.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearWatchers();
    }
}
