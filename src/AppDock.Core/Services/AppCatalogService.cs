using AppDock.Core.Models;

namespace AppDock.Core.Services;

public sealed class SourceScanSummary
{
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int MissingMarked { get; set; }
    public int TotalDiscovered { get; set; }
}

// Mengelola katalog aplikasi, sumber scan Batch/Single, deduplikasi, perlindungan editan user, reorder, dan pencarian fuzzy
public sealed class AppCatalogService
{
    private readonly PortableStorageService _storage;
    private readonly ShortcutResolverService _resolver;
    private readonly FolderScannerService _scanner;
    private readonly LogService _log;
    private readonly object _syncRoot = new();

    public List<AppEntry> Apps { get; private set; } = [];
    public List<ScanSource> Sources { get; private set; } = [];
    public AppSettings Settings { get; private set; } = new();

    public AppCatalogService(
        PortableStorageService storage,
        ShortcutResolverService resolver,
        FolderScannerService scanner,
        LogService log)
    {
        _storage = storage;
        _resolver = resolver;
        _scanner = scanner;
        _log = log;
        _storage.CorruptFileDetected += OnCorruptStorageFileDetected;
    }

    private void OnCorruptStorageFileDetected(string filePath, string backupPath, string errorMessage)
    {
        var fileName = Path.GetFileName(filePath);
        var backupInfo = string.IsNullOrWhiteSpace(backupPath)
            ? "backup creation failed"
            : $"backup saved to '{Path.GetFileName(backupPath)}'";
        _log.Error("Storage", $"Corrupt JSON detected in '{fileName}' ({errorMessage}); {backupInfo}. Autosave overwrite is blocked until valid data is saved.");
    }

    public void LoadAll()
    {
        lock (_syncRoot)
        {
            Settings = _storage.LoadSettings();
            Apps = _storage.LoadApps();
            Sources = _storage.LoadSources();
            NormalizeSortOrders();
            RefreshMissingFlags();
            _log.Info("Catalog", $"Loaded {Apps.Count} app(s) and {Sources.Count} scan source(s).");
        }
    }

    public void SaveAll()
    {
        lock (_syncRoot)
        {
            _storage.SaveSettings(Settings);
            _storage.SaveApps(Apps);
            _storage.SaveSources(Sources);
        }
    }

    public void SaveSettings()
    {
        lock (_syncRoot)
        {
            _storage.SaveSettings(Settings);
        }
    }

    public AppEntry? AddOrUpdateFromFile(string filePath, string? categoryOverride = null, string? sourceId = null)
    {
        if (!File.Exists(filePath) || !ShortcutResolverService.IsSupportedFile(filePath))
        {
            return null;
        }

        var resolved = _resolver.Resolve(filePath);
        lock (_syncRoot)
        {
            return UpsertResolved(
                resolved.DisplayName,
                resolved.TargetPath,
                resolved.OriginPath,
                resolved.Arguments,
                resolved.WorkingDirectory,
                categoryOverride ?? "General",
                resolved.TargetKind,
                resolved.Description,
                sourceId,
                out _);
        }
    }

    public AppEntry? FindByTargetOrOrigin(string targetPath, string? originPath = null)
    {
        var key = BuildDedupKey(targetPath, originPath ?? string.Empty);
        var resolvedTarget = NormalizePathKey(_storage.ResolveRuntimePath(targetPath));
        var resolvedOrigin = NormalizePathKey(_storage.ResolveRuntimePath(originPath));
        if (string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(resolvedTarget) && string.IsNullOrWhiteSpace(resolvedOrigin))
        {
            return null;
        }

        lock (_syncRoot)
        {
            return Apps.FirstOrDefault(a =>
            {
                var entryTarget = NormalizePathKey(_storage.ResolveRuntimePath(a.TargetPath));
                var entryOrigin = NormalizePathKey(_storage.ResolveRuntimePath(a.OriginPath));

                if (!string.IsNullOrWhiteSpace(key) &&
                    string.Equals(BuildDedupKey(entryTarget, entryOrigin), key, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(resolvedOrigin) &&
                    !string.IsNullOrWhiteSpace(entryOrigin) &&
                    string.Equals(entryOrigin, resolvedOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return !string.IsNullOrWhiteSpace(resolvedTarget) &&
                       !string.IsNullOrWhiteSpace(entryTarget) &&
                       string.Equals(entryTarget, resolvedTarget, StringComparison.OrdinalIgnoreCase);
            });
        }
    }

    public AppEntry? AddOrPinInstalledApp(
        string displayName,
        string targetPath,
        string originPath,
        string arguments,
        string workingDirectory,
        string category,
        LaunchTargetKind targetKind,
        string customIconPath,
        bool pinToDock,
        out bool wasAdded)
    {
        lock (_syncRoot)
        {
            var entry = UpsertResolved(
                displayName,
                targetPath,
                originPath,
                arguments,
                workingDirectory,
                string.IsNullOrWhiteSpace(category) ? "Windows" : category.Trim(),
                targetKind,
                string.Empty,
                sourceId: null,
                out wasAdded);

            if (entry is null)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(customIconPath) && string.IsNullOrWhiteSpace(entry.CustomIconPath))
            {
                entry.CustomIconPath = _storage.ToStorablePath(customIconPath, Settings.PreferRelativePaths);
            }

            if (pinToDock)
            {
                entry.IsPinned = true;
            }

            NormalizeSortOrders();
            SaveAll();
            return entry;
        }
    }

    public SourceScanSummary ApplyCandidates(ScanSource source, IEnumerable<ScanCandidate> selectedCandidates, bool markUnseenMissing = true)
    {
        lock (_syncRoot)
        {
            var summary = new SourceScanSummary();
            var list = selectedCandidates.Where(static c => c.IsSelected).ToList();
            summary.TotalDiscovered = list.Count;

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var cand in list)
            {
                var entry = UpsertResolved(
                    cand.DisplayName,
                    cand.TargetPath,
                    cand.FullPath,
                    cand.Arguments,
                    cand.WorkingDirectory,
                    cand.SuggestedCategory,
                    cand.TargetKind,
                    string.Empty,
                    source.Id,
                    out var wasAdded);

                if (entry is not null)
                {
                    seenKeys.Add(BuildDedupKey(entry.TargetPath, entry.OriginPath));
                    if (wasAdded) summary.Added++;
                    else summary.Updated++;
                }
                else
                {
                    summary.Skipped++;
                }
            }

            if (markUnseenMissing)
            {
                foreach (var existing in Apps.Where(a => string.Equals(a.SourceId, source.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    var key = BuildDedupKey(existing.TargetPath, existing.OriginPath);
                    if (!seenKeys.Contains(key))
                    {
                        var resolvedPath = _storage.ResolveRuntimePath(existing.TargetPath);
                        if (!PortableStorageService.IsWebOrUri(resolvedPath) && !File.Exists(resolvedPath))
                        {
                            existing.IsMissing = true;
                            summary.MissingMarked++;
                        }
                    }
                }
            }

            source.LastScannedUtc = DateTimeOffset.UtcNow;
            source.DiscoveredCount = list.Count;
            NormalizeSortOrders();
            SaveAll();
            return summary;
        }
    }

    // Pemindaian disk murni (aman dijalankan di background thread tanpa memutasi katalog)
    public IReadOnlyList<ScanCandidate>? ScanSourceCandidates(ScanSource source, CancellationToken cancellationToken = default)
    {
        string resolvedFolder;
        ScanSource runtimeSource;
        List<string> ignorePatterns;

        lock (_syncRoot)
        {
            resolvedFolder = _storage.ResolveRuntimePath(source.FolderPath);
            ignorePatterns = Settings.CustomIgnorePatterns.ToList();
            runtimeSource = new ScanSource
            {
                Id = source.Id,
                Name = source.Name,
                FolderPath = resolvedFolder,
                Mode = source.Mode,
                MaxDepth = source.MaxDepth,
                IncludeExe = source.IncludeExe,
                IncludeLnk = source.IncludeLnk,
                IncludeBatCmd = source.IncludeBatCmd,
                IncludePs1 = source.IncludePs1,
                IncludeUrl = source.IncludeUrl,
                AutoWatch = source.AutoWatch,
                AutoCategoryFromSubfolder = source.AutoCategoryFromSubfolder,
                DefaultCategory = source.DefaultCategory,
                Enabled = source.Enabled
            };
        }

        if (!Directory.Exists(resolvedFolder))
        {
            _log.Warning("Scanner", $"Source folder not found: {resolvedFolder}");
            return null;
        }

        return _scanner.ScanFolder(runtimeSource, ignorePatterns, cancellationToken);
    }

    // Menerapkan hasil pemindaian ke katalog (dipanggil di UI thread atau di bawah _syncRoot)
    public SourceScanSummary ApplyRescanCandidates(ScanSource source, IReadOnlyList<ScanCandidate>? candidates)
    {
        if (candidates is null)
        {
            return new SourceScanSummary();
        }

        lock (_syncRoot)
        {
            // Saat rescan rutin pada sumber yang sudah terdaftar, ambil semua kandidat yang valid pada Batch, atau yang sudah ada / teratas pada Single
            if (source.Mode == ScanSourceMode.SingleFolder)
            {
                var existingKeys = Apps
                    .Where(a => string.Equals(a.SourceId, source.Id, StringComparison.OrdinalIgnoreCase))
                    .Select(a => BuildDedupKey(a.TargetPath, a.OriginPath))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var c in candidates)
                {
                    var key = BuildDedupKey(_storage.ToStorablePath(c.TargetPath, Settings.PreferRelativePaths), c.FullPath);
                    c.IsSelected = existingKeys.Count == 0
                        ? c.IsSelected
                        : existingKeys.Contains(key) || existingKeys.Contains(BuildDedupKey(c.TargetPath, c.FullPath));
                }
            }

            var summary = ApplyCandidates(source, candidates, markUnseenMissing: true);
            _log.Success("Scanner", $"Scanned '{source.Name}' ({source.Mode}): +{summary.Added} added, {summary.Updated} synced, {summary.MissingMarked} missing.");
            return summary;
        }
    }

    public SourceScanSummary RescanSource(ScanSource source, CancellationToken cancellationToken = default)
    {
        var candidates = ScanSourceCandidates(source, cancellationToken);
        return ApplyRescanCandidates(source, candidates);
    }

    public ScanSource AddOrUpdateSource(ScanSource source)
    {
        lock (_syncRoot)
        {
            source.FolderPath = _storage.ToStorablePath(source.FolderPath, Settings.PreferRelativePaths);
            var idx = Sources.FindIndex(s => string.Equals(s.Id, source.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                Sources[idx] = source;
            }
            else
            {
                Sources.Add(source);
            }

            SaveAll();
            return source;
        }
    }

    public void RemoveSource(string sourceId, bool alsoRemoveApps)
    {
        lock (_syncRoot)
        {
            Sources.RemoveAll(s => string.Equals(s.Id, sourceId, StringComparison.OrdinalIgnoreCase));
            if (alsoRemoveApps)
            {
                Apps.RemoveAll(a => string.Equals(a.SourceId, sourceId, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                foreach (var app in Apps.Where(a => string.Equals(a.SourceId, sourceId, StringComparison.OrdinalIgnoreCase)))
                {
                    app.SourceId = null;
                }
            }

            NormalizeSortOrders();
            SaveAll();
        }
    }

    public void RemoveApp(string appId)
    {
        lock (_syncRoot)
        {
            Apps.RemoveAll(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
            NormalizeSortOrders();
            SaveAll();
        }
    }

    public void UpdateApp(AppEntry updated)
    {
        lock (_syncRoot)
        {
            updated.TargetPath = _storage.ToStorablePath(updated.TargetPath, Settings.PreferRelativePaths);
            updated.WorkingDirectory = _storage.ToStorablePath(updated.WorkingDirectory, Settings.PreferRelativePaths);
            updated.CustomIconPath = _storage.ToStorablePath(updated.CustomIconPath, Settings.PreferRelativePaths);
            updated.UserEdited = true;
            updated.IsMissing = CheckIsMissing(updated);

            var idx = Apps.FindIndex(a => string.Equals(a.Id, updated.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                Apps[idx] = updated;
            }
            else
            {
                updated.SortOrder = Apps.Count;
                Apps.Add(updated);
            }

            SaveAll();
        }
    }

    public bool ReorderApp(string draggedId, string targetId)
        => ReorderApp(draggedId, targetId, insertAfter: false, syncPinnedWithTarget: false);

    public bool ReorderApp(string draggedId, string targetId, bool insertAfter, bool syncPinnedWithTarget = false)
    {
        if (string.Equals(draggedId, targetId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        lock (_syncRoot)
        {
            // Urutkan sesuai urutan tampilan (Pinned dulu, lalu SortOrder) agar posisi drop selalu presisi
            var ordered = Apps
                .OrderByDescending(static a => a.IsPinned)
                .ThenBy(static a => a.SortOrder)
                .ThenBy(static a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var fromIdx = ordered.FindIndex(a => string.Equals(a.Id, draggedId, StringComparison.OrdinalIgnoreCase));
            var toIdx = ordered.FindIndex(a => string.Equals(a.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (fromIdx < 0 || toIdx < 0)
            {
                return false;
            }

            var item = ordered[fromIdx];
            var target = ordered[toIdx];

            if (syncPinnedWithTarget)
            {
                item.IsPinned = target.IsPinned;
            }

            ordered.RemoveAt(fromIdx);

            // Hitung ulang indeks target setelah item dihapus
            var newTargetIdx = ordered.FindIndex(a => string.Equals(a.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (newTargetIdx < 0)
            {
                return false;
            }

            var insertIdx = insertAfter ? newTargetIdx + 1 : newTargetIdx;
            insertIdx = Math.Clamp(insertIdx, 0, ordered.Count);
            ordered.Insert(insertIdx, item);

            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].SortOrder = i;
            }

            Apps = ordered;
            SaveAll();
            return true;
        }
    }

    public bool MoveAppByOffset(string appId, int offset)
    {
        lock (_syncRoot)
        {
            var ordered = Apps.OrderBy(static a => a.SortOrder).ToList();
            var idx = ordered.FindIndex(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return false;
            }

            var newIdx = Math.Clamp(idx + offset, 0, ordered.Count - 1);
            if (newIdx == idx)
            {
                return false;
            }

            var item = ordered[idx];
            ordered.RemoveAt(idx);
            ordered.Insert(newIdx, item);
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].SortOrder = i;
            }

            Apps = ordered;
            SaveAll();
            return true;
        }
    }

    public void RefreshMissingFlags()
    {
        lock (_syncRoot)
        {
            foreach (var app in Apps)
            {
                app.IsMissing = CheckIsMissing(app);
            }
        }
    }

    public IReadOnlyList<AppEntry> QueryApps(string? searchQuery, string? navFilter, string? categoryFilter, string? sourceIdFilter)
    {
        List<AppEntry> snapshot;
        lock (_syncRoot)
        {
            snapshot = Apps.ToList();
        }

        IEnumerable<AppEntry> query = snapshot;

        if (!string.IsNullOrWhiteSpace(sourceIdFilter))
        {
            query = query.Where(a => string.Equals(a.SourceId, sourceIdFilter, StringComparison.OrdinalIgnoreCase));
        }
        else if (!string.IsNullOrWhiteSpace(categoryFilter))
        {
            query = query.Where(a => string.Equals(a.Category, categoryFilter, StringComparison.OrdinalIgnoreCase));
        }
        else if (string.Equals(navFilter, "Pinned", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(static a => a.IsPinned);
        }
        else if (string.Equals(navFilter, "Recent", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(static a => a.LastLaunchedUtc.HasValue)
                         .OrderByDescending(static a => a.LastLaunchedUtc);
        }
        else if (string.Equals(navFilter, "Missing", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(static a => a.IsMissing);
        }

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var needle = searchQuery.Trim();
            return query
                .Select(a => (Entry: a, Score: FuzzyMatchScore(a, needle)))
                .Where(static x => x.Score > 0)
                .OrderByDescending(static x => x.Score)
                .ThenByDescending(static x => x.Entry.IsPinned)
                .ThenBy(static x => x.Entry.SortOrder)
                .Select(static x => x.Entry)
                .ToList();
        }

        if (string.Equals(navFilter, "Recent", StringComparison.OrdinalIgnoreCase))
        {
            return query.ToList();
        }

        return query
            .OrderByDescending(static a => a.IsPinned)
            .ThenBy(static a => a.SortOrder)
            .ThenBy(static a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static int FuzzyMatchScore(AppEntry app, string query)
    {
        return AppSearchMatcher.ScoreApp(
            app.Name,
            app.TargetPath,
            app.Category,
            app.Tags,
            query,
            includeCategory: true);
    }

    private AppEntry? UpsertResolved(
        string displayName,
        string targetPath,
        string originPath,
        string arguments,
        string workingDir,
        string category,
        LaunchTargetKind kind,
        string description,
        string? sourceId,
        out bool wasAdded)
    {
        wasAdded = false;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return null;
        }

        var storedTarget = _storage.ToStorablePath(targetPath, Settings.PreferRelativePaths);
        var storedOrigin = _storage.ToStorablePath(originPath, Settings.PreferRelativePaths);
        var storedWorkDir = _storage.ToStorablePath(workingDir, Settings.PreferRelativePaths);
        var dedupKey = BuildDedupKey(targetPath, originPath);

        var existing = Apps.FirstOrDefault(a =>
            string.Equals(BuildDedupKey(_storage.ResolveRuntimePath(a.TargetPath), _storage.ResolveRuntimePath(a.OriginPath)),
                          dedupKey,
                          StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.IsMissing = false;
            if (!existing.UserEdited)
            {
                existing.Name = displayName;
                existing.TargetPath = storedTarget;
                existing.OriginPath = storedOrigin;
                existing.TargetKind = kind;
                existing.Category = string.IsNullOrWhiteSpace(category) ? existing.Category : category;
                existing.Arguments = arguments;
                existing.WorkingDirectory = storedWorkDir;
            }

            if (string.IsNullOrWhiteSpace(existing.SourceId) && !string.IsNullOrWhiteSpace(sourceId))
            {
                existing.SourceId = sourceId;
            }

            return existing;
        }

        var entry = new AppEntry
        {
            Name = displayName,
            TargetPath = storedTarget,
            OriginPath = storedOrigin,
            Arguments = arguments,
            WorkingDirectory = storedWorkDir,
            Category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(),
            TargetKind = kind,
            Description = description,
            SourceId = sourceId,
            SortOrder = Apps.Count,
            IsMissing = false
        };

        Apps.Add(entry);
        wasAdded = true;
        return entry;
    }

    private bool CheckIsMissing(AppEntry entry)
    {
        var resolved = _storage.ResolveRuntimePath(entry.TargetPath);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            return true;
        }

        if (PortableStorageService.IsWebOrUri(resolved))
        {
            return false;
        }

        return !File.Exists(resolved) && !Directory.Exists(resolved);
    }

    private string BuildDedupKey(string targetPath, string originPath)
    {
        var resolvedOrigin = NormalizePathKey(_storage.ResolveRuntimePath(originPath));
        // Untuk shortcut .lnk, gunakan OriginPath (.lnk) sebagai identitas utama agar perubahan target tidak membuat entri duplikat
        if (!string.IsNullOrWhiteSpace(resolvedOrigin) &&
            resolvedOrigin.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return resolvedOrigin;
        }

        var resolvedTarget = NormalizePathKey(_storage.ResolveRuntimePath(targetPath));
        if (!string.IsNullOrWhiteSpace(resolvedTarget))
        {
            return resolvedTarget;
        }

        return resolvedOrigin;
    }

    private static string NormalizePathKey(string? path)
        => string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim().ToLowerInvariant();

    private void NormalizeSortOrders()
    {
        var ordered = Apps.OrderBy(static a => a.SortOrder).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].SortOrder = i;
        }
        Apps = ordered;
    }
}
