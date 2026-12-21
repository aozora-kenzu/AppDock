using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

// Mengelola seluruh penyimpanan portable AppDock di folder data/ di sebelah AppDock.exe (Zero Registry & Zero %AppData%)
public sealed class PortableStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _ioGate = new();
    private readonly HashSet<string> _corruptFiles = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string, string, string>? CorruptFileDetected;

    public bool HasCorruptDataFiles
    {
        get
        {
            lock (_ioGate)
            {
                return _corruptFiles.Count > 0;
            }
        }
    }

    public string AppFolderPath { get; }
    public string DataFolderPath { get; }
    public string IconsCacheDir { get; }
    public string LogsDir { get; }
    public string UpdatesDir { get; }

    public string AppsFilePath => Path.Combine(DataFolderPath, "apps.json");
    public string SourcesFilePath => Path.Combine(DataFolderPath, "sources.json");
    public string SettingsFilePath => Path.Combine(DataFolderPath, "settings.json");
    public string WindowStateFilePath => Path.Combine(DataFolderPath, "window-state.json");

    public PortableStorageService(string? appFolderOverride = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(appFolderOverride)
            ? AppContext.BaseDirectory
            : appFolderOverride;

        AppFolderPath = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        DataFolderPath = Path.Combine(AppFolderPath, "data");
        IconsCacheDir = Path.Combine(DataFolderPath, "icons-cache");
        LogsDir = Path.Combine(DataFolderPath, "logs");
        UpdatesDir = Path.Combine(DataFolderPath, "updates");

        Directory.CreateDirectory(DataFolderPath);
        Directory.CreateDirectory(IconsCacheDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(UpdatesDir);
    }

    public List<AppEntry> LoadApps() => ReadJson<List<AppEntry>>(AppsFilePath) ?? [];

    public void SaveApps(IReadOnlyList<AppEntry> apps) => WriteJsonAtomic(AppsFilePath, apps);

    public List<ScanSource> LoadSources() => ReadJson<List<ScanSource>>(SourcesFilePath) ?? [];

    public void SaveSources(IReadOnlyList<ScanSource> sources) => WriteJsonAtomic(SourcesFilePath, sources);

    public AppSettings LoadSettings()
    {
        var settings = ReadJson<AppSettings>(SettingsFilePath) ?? new AppSettings();
        settings.Dock ??= new DockSettings();
        settings.Dock.ClampValues();
        settings.Launchpad ??= new LaunchpadSettings();
        settings.Launchpad.ClampValues();
        AnimationPolicyHelper.Normalize(settings);
        return settings;
    }

    public void SaveSettings(AppSettings settings)
    {
        settings.Dock ??= new DockSettings();
        settings.Dock.ClampValues();
        settings.Launchpad ??= new LaunchpadSettings();
        settings.Launchpad.ClampValues();
        AnimationPolicyHelper.Normalize(settings);
        WriteJsonAtomic(SettingsFilePath, settings);
    }

    public WindowStateData LoadWindowState() => ReadJson<WindowStateData>(WindowStateFilePath) ?? new WindowStateData();

    public void SaveWindowState(WindowStateData state) => WriteJsonAtomic(WindowStateFilePath, state);

    // Menyimpan path sebagai relative path bila berada di drive yang sama dan PreferRelativePaths aktif
    public string ToStorablePath(string rawPath, bool preferRelative)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return string.Empty;
        }

        var trimmed = rawPath.Trim();
        if (IsWebOrUri(trimmed))
        {
            return trimmed;
        }

        if (!preferRelative)
        {
            return TryGetFullPath(trimmed);
        }

        try
        {
            var fullTarget = ResolveRuntimePath(trimmed);
            var appRoot = Path.GetPathRoot(AppFolderPath);
            var targetRoot = Path.GetPathRoot(fullTarget);

            if (!string.IsNullOrWhiteSpace(appRoot) &&
                string.Equals(appRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetRelativePath(AppFolderPath, fullTarget);
            }

            return fullTarget;
        }
        catch
        {
            return trimmed;
        }
    }

    // Mengubah relative path (terhadap AppFolderPath) kembali menjadi absolute path saat runtime
    public string ResolveRuntimePath(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return string.Empty;
        }

        var trimmed = storedPath.Trim();
        if (IsWebOrUri(trimmed))
        {
            return trimmed;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(trimmed);
            if (Path.IsPathRooted(expanded))
            {
                return Path.GetFullPath(expanded);
            }

            return Path.GetFullPath(Path.Combine(AppFolderPath, expanded));
        }
        catch
        {
            return trimmed;
        }
    }

    public static bool IsWebOrUri(string path)
    {
        return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
    }

    private static string TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private T? ReadJson<T>(string filePath)
    {
        string? backupPath = null;
        string? errorMessage = null;

        lock (_ioGate)
        {
            if (!File.Exists(filePath))
            {
                return default;
            }

            try
            {
                var json = File.ReadAllText(filePath, Encoding.UTF8);
                var result = JsonSerializer.Deserialize<T>(json, JsonOptions);
                _corruptFiles.Remove(filePath);
                return result;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                _corruptFiles.Add(filePath);
                backupPath = TryCreateCorruptBackup(filePath);
            }
        }

        CorruptFileDetected?.Invoke(filePath, backupPath ?? string.Empty, errorMessage ?? "Corrupt JSON data.");
        return default;
    }

    private static string? TryCreateCorruptBackup(string filePath)
    {
        try
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
            var backupPath = $"{filePath}.corrupt.{stamp}.bak";
            File.Copy(filePath, backupPath, overwrite: true);
            return backupPath;
        }
        catch
        {
            return null;
        }
    }

    private void WriteJsonAtomic<T>(string filePath, T value)
    {
        lock (_ioGate)
        {
            // Hindari menimpa file JSON korup dengan koleksi kosong secara otomatis sebelum user menyimpan data baru
            if (_corruptFiles.Contains(filePath) && value is System.Collections.ICollection { Count: 0 })
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var tempPath = $"{filePath}.tmp";
            var json = JsonSerializer.Serialize(value, JsonOptions);
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));
            File.Move(tempPath, filePath, overwrite: true);
            _corruptFiles.Remove(filePath);
        }
    }
}
