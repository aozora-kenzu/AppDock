Security, thread-safety, storage protection & watcher reliability fixes

### Security
- **Mandatory SHA-256 Checksum for Self-Update**: `CanSelfUpdate` and `DownloadAndVerifyUpdateAsync` now require a valid `.sha256` release asset and abort self-update if the checksum asset is missing or fails verification.

### Fixed
- **Thread-Safe Catalog Synchronization**: Added lock synchronization (`_syncRoot`) in `AppCatalogService`, separated pure disk scanning (`ScanSourceCandidates`) from catalog mutations (`ApplyRescanCandidates`), and serialized all rescan and `SourceWatcherService` updates onto the UI thread to prevent race conditions.
- **Shortcut `.lnk` Deduplication on Target Changes**: Prioritized `OriginPath` for `.lnk` shortcuts in `BuildDedupKey` so retargeted shortcuts update their existing catalog entry instead of creating duplicate entries.
- **Icon Cache Invalidation**: Keyed `_entryIconCache` with a source signature (`CustomIconPath|TargetPath|OriginPath`), invalidated entry icons when `TargetPath` changes in Edit App, and cleared the fast-path cache after rescans so updated executable icons refresh automatically.
- **In-Place File Change Detection in `SourceWatcherService`**: Subscribed to `FileSystemWatcher.Changed` alongside `Created`, `Deleted`, and `Renamed` so in-place shortcut or script edits trigger debounced rescans.
- **Safe Snapshot on `Shell:AppsFolder` STA Enumeration**: Added cancellation and synchronized snapshot copying in `InstalledAppsScannerService` so a 5-second timeout cannot race with the background STA COM enumeration thread.
- **Single-Instance Mutex Release Order on Update**: Validated updater process startup before calling `Program.ReleaseInstanceGuard()` so failed updater launches do not drop the single-instance guard.
- **Corrupt JSON Backup & Overwrite Protection**: `PortableStorageService` now backs up unreadable JSON files to `.corrupt.<timestamp>.bak`, logs and notifies via toast, and blocks empty autosave overwrites until valid data is saved.
