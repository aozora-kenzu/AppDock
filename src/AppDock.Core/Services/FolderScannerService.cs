using System.Text.RegularExpressions;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

// Memindai folder Batch maupun Single dengan Smart Executable Filter agar aplikasi utama masuk bersih tanpa file helper/sampah
public sealed class FolderScannerService
{
    private static readonly HashSet<string> DefaultIgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules", ".git", ".vs", ".idea", "packages",
        "__pycache__", ".venv", "venv", "cache", "caches", "temp", "tmp",
        "logs", "locales", "resources", "swiftshader", "$recycle.bin",
        "system volume information", "icons-cache", "updates"
    };

    private static readonly string[] DefaultIgnoredFilePatterns =
    [
        "unins*.exe",
        "*uninstall*.exe",
        "*crashpad*.exe",
        "*crashreporter*.exe",
        "*crash_handler*.exe",
        "createdump.exe",
        "*updater*.exe",
        "*update-helper*.exe",
        "squirrel.exe",
        "elevate.exe",
        "notification_helper.exe",
        "chrome_pwa_launcher.exe",
        "nacl64.exe",
        "vc_redist*.exe",
        "dxsetup.exe",
        "vcredist*.exe",
        "dotnet-runtime*.exe",
        "*helper*.exe",
        "*webview2*.exe",
        "apply-update.cmd"
    ];

    private readonly ShortcutResolverService _resolver;

    public FolderScannerService(ShortcutResolverService? resolver = null)
    {
        _resolver = resolver ?? new ShortcutResolverService();
    }

    public IReadOnlyList<ScanCandidate> ScanFolder(
        ScanSource source,
        IEnumerable<string>? customIgnorePatterns = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (string.IsNullOrWhiteSpace(source.FolderPath) || !Directory.Exists(source.FolderPath))
        {
            return [];
        }

        var rootFull = Path.GetFullPath(source.FolderPath);
        var rootFolderName = Path.GetFileName(rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var maxDepth = Math.Clamp(source.MaxDepth, 1, 6);
        var ignoreRegexes = CompileIgnorePatterns(customIgnorePatterns);

        var candidates = new List<ScanCandidate>();
        var queue = new Queue<(string DirPath, int Depth)>();
        queue.Enqueue((rootFull, 0));

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (currentDir, depth) = queue.Dequeue();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(currentDir);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsAllowedExtension(file, source))
                {
                    continue;
                }

                var fileName = Path.GetFileName(file);
                if (MatchesIgnorePattern(fileName, ignoreRegexes))
                {
                    continue;
                }

                var resolved = _resolver.Resolve(file);
                if (resolved.TargetKind == LaunchTargetKind.Executable &&
                    !string.IsNullOrWhiteSpace(resolved.TargetPath) &&
                    MatchesIgnorePattern(Path.GetFileName(resolved.TargetPath), ignoreRegexes))
                {
                    continue;
                }

                var relPath = Path.GetRelativePath(rootFull, file);
                var suggestedCategory = ResolveCategory(source, rootFull, currentDir, rootFolderName);
                var score = ComputeCandidateScore(file, currentDir, rootFull, rootFolderName, depth, source.Mode);

                candidates.Add(new ScanCandidate
                {
                    DisplayName = resolved.DisplayName,
                    FullPath = file,
                    TargetPath = resolved.TargetPath,
                    Arguments = resolved.Arguments,
                    WorkingDirectory = resolved.WorkingDirectory,
                    SuggestedCategory = suggestedCategory,
                    TargetKind = resolved.TargetKind,
                    IconSourcePath = resolved.IconLocation,
                    PriorityScore = score,
                    RelativeDisplayPath = relPath,
                    IsSelected = true
                });
            }

            if (depth >= maxDepth)
            {
                continue;
            }

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                var dirName = Path.GetFileName(subDir);
                if (string.IsNullOrWhiteSpace(dirName) ||
                    dirName.StartsWith('.') ||
                    DefaultIgnoredDirectories.Contains(dirName))
                {
                    continue;
                }

                queue.Enqueue((subDir, depth + 1));
            }
        }

        // Urutkan kandidat terbaik di atas (terutama berguna untuk Single Folder quick-picker)
        var ordered = candidates
            .OrderByDescending(static c => c.PriorityScore)
            .ThenBy(static c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Pada mode Single Folder dengan banyak kandidat, otomatis centang kandidat utama teratas agar user mudah memilih
        if (source.Mode == ScanSourceMode.SingleFolder && ordered.Count > 1)
        {
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].IsSelected = i == 0;
            }
        }

        return ordered;
    }

    public static bool IsIgnoredExecutableName(string fileName, IEnumerable<string>? customIgnorePatterns = null)
    {
        var regexes = CompileIgnorePatterns(customIgnorePatterns);
        return MatchesIgnorePattern(fileName, regexes);
    }

    private static bool IsAllowedExtension(string filePath, ScanSource source)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".exe" => source.IncludeExe,
            ".lnk" => source.IncludeLnk,
            ".bat" or ".cmd" => source.IncludeBatCmd,
            ".ps1" => source.IncludePs1,
            ".url" => source.IncludeUrl,
            _ => false
        };
    }

    private static string ResolveCategory(ScanSource source, string rootFull, string currentDir, string rootFolderName)
    {
        if (source.Mode == ScanSourceMode.SingleFolder)
        {
            return string.IsNullOrWhiteSpace(source.DefaultCategory)
                ? (string.IsNullOrWhiteSpace(rootFolderName) ? "Portable" : rootFolderName)
                : source.DefaultCategory.Trim();
        }

        if (source.AutoCategoryFromSubfolder)
        {
            var relDir = Path.GetRelativePath(rootFull, currentDir);
            if (!string.Equals(relDir, ".", StringComparison.Ordinal))
            {
                var topSegment = relDir.Split(
                    [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(topSegment))
                {
                    return topSegment.Trim();
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(source.DefaultCategory))
        {
            return source.DefaultCategory.Trim();
        }

        return string.IsNullOrWhiteSpace(rootFolderName) ? "Portable" : rootFolderName;
    }

    private static int ComputeCandidateScore(
        string filePath,
        string currentDir,
        string rootFull,
        string rootFolderName,
        int depth,
        ScanSourceMode mode)
    {
        var score = 100 - (depth * 20);
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var fileStem = Path.GetFileNameWithoutExtension(filePath);
        var parentDirName = Path.GetFileName(currentDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (ext == ".exe") score += 30;
        else if (ext == ".lnk") score += 25;
        else if (ext is ".bat" or ".cmd" or ".ps1") score += 10;
        else if (ext == ".url") score += 5;

        if (string.Equals(currentDir, rootFull, StringComparison.OrdinalIgnoreCase))
        {
            score += 25;
        }

        // Bonus besar bila nama executable cocok dengan nama folder induknya
        if (!string.IsNullOrWhiteSpace(rootFolderName) &&
            (string.Equals(fileStem, rootFolderName, StringComparison.OrdinalIgnoreCase) ||
             fileStem.Contains(rootFolderName, StringComparison.OrdinalIgnoreCase) ||
             rootFolderName.Contains(fileStem, StringComparison.OrdinalIgnoreCase)))
        {
            score += mode == ScanSourceMode.SingleFolder ? 55 : 30;
        }

        if (!string.IsNullOrWhiteSpace(parentDirName) &&
            string.Equals(fileStem, parentDirName, StringComparison.OrdinalIgnoreCase))
        {
            score += 35;
        }

        // Penalti ringan untuk executable CLI/console pendukung bila ada GUI utama
        if (fileStem.EndsWith("-cli", StringComparison.OrdinalIgnoreCase) ||
            fileStem.EndsWith("_cli", StringComparison.OrdinalIgnoreCase) ||
            fileStem.EndsWith("cmd", StringComparison.OrdinalIgnoreCase) ||
            fileStem.EndsWith("console", StringComparison.OrdinalIgnoreCase))
        {
            score -= 15;
        }

        return score;
    }

    private static List<Regex> CompileIgnorePatterns(IEnumerable<string>? customIgnorePatterns)
    {
        var patterns = new List<string>(DefaultIgnoredFilePatterns);
        if (customIgnorePatterns is not null)
        {
            foreach (var raw in customIgnorePatterns)
            {
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    patterns.Add(raw.Trim());
                }
            }
        }

        var list = new List<Regex>(patterns.Count);
        foreach (var pat in patterns)
        {
            var regexText = "^" + Regex.Escape(pat).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
            list.Add(new Regex(regexText, RegexOptions.IgnoreCase | RegexOptions.Compiled));
        }

        return list;
    }

    private static bool MatchesIgnorePattern(string fileName, List<Regex> regexes)
    {
        foreach (var rx in regexes)
        {
            if (rx.IsMatch(fileName))
            {
                return true;
            }
        }

        return false;
    }
}
