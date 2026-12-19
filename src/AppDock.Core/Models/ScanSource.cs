namespace AppDock.Core.Models;

public enum ScanSourceMode
{
    BatchFolder,
    SingleFolder
}

// Konfigurasi sumber folder scan (Batch Auto-Scan atau Single App Folder)
public sealed class ScanSource
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public ScanSourceMode Mode { get; set; } = ScanSourceMode.BatchFolder;
    public int MaxDepth { get; set; } = 3;
    public bool IncludeExe { get; set; } = true;
    public bool IncludeLnk { get; set; } = true;
    public bool IncludeBatCmd { get; set; } = true;
    public bool IncludePs1 { get; set; } = true;
    public bool IncludeUrl { get; set; } = true;
    public bool AutoWatch { get; set; } = true;
    public bool AutoCategoryFromSubfolder { get; set; } = true;
    public string DefaultCategory { get; set; } = "Portable";
    public DateTimeOffset? LastScannedUtc { get; set; }
    public int DiscoveredCount { get; set; }
    public bool Enabled { get; set; } = true;
}

// Kandidat aplikasi yang ditemukan saat memindai folder (dipakai untuk pratinjau/quick-picker)
public sealed class ScanCandidate
{
    public string DisplayName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string SuggestedCategory { get; set; } = "General";
    public LaunchTargetKind TargetKind { get; set; } = LaunchTargetKind.Executable;
    public string IconSourcePath { get; set; } = string.Empty;
    public int PriorityScore { get; set; }
    public bool IsSelected { get; set; } = true;
    public string RelativeDisplayPath { get; set; } = string.Empty;
}
