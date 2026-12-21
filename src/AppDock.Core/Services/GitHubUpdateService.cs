using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppDock.Core.Models;

namespace AppDock.Core.Services;

public sealed class AppUpdateCheckResult
{
    public bool Success { get; set; }
    public bool UpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string ExeDownloadUrl { get; set; } = string.Empty;
    public string ChecksumDownloadUrl { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    public bool CanSelfUpdate =>
        UpdateAvailable &&
        !string.IsNullOrWhiteSpace(ExeDownloadUrl) &&
        !string.IsNullOrWhiteSpace(ChecksumDownloadUrl);
}

// Memeriksa versi rilis terbaru AppDock di GitHub Releases, verifikasi SHA-256, dan self-replace Update & Restart tanpa menyentuh data/
public sealed partial class GitHubUpdateService
{
    private readonly HttpClient _httpClient;

    public GitHubUpdateService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var apiUrl = $"https://api.github.com/repos/{AppVersionInfo.RepoOwner}/{AppVersionInfo.RepoName}/releases/latest";
            using var response = await _httpClient.GetAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new AppUpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    Message = $"Release check returned HTTP {(int)response.StatusCode}."
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? string.Empty : string.Empty;
            var latestClean = tag.TrimStart('v', 'V');

            var exeUrl = string.Empty;
            var shaUrl = string.Empty;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dl))
                    {
                        continue;
                    }

                    if (string.Equals(name, "AppDock.exe", StringComparison.OrdinalIgnoreCase) ||
                        (string.IsNullOrWhiteSpace(exeUrl) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                    {
                        exeUrl = dl;
                    }
                    else if (string.Equals(name, "AppDock.exe.sha256", StringComparison.OrdinalIgnoreCase) ||
                             (string.IsNullOrWhiteSpace(shaUrl) && name.EndsWith(".exe.sha256", StringComparison.OrdinalIgnoreCase)))
                    {
                        shaUrl = dl;
                    }
                }
            }

            var isNewer = IsNewerVersion(currentVersion, latestClean);

            return new AppUpdateCheckResult
            {
                Success = true,
                UpdateAvailable = isNewer,
                CurrentVersion = currentVersion,
                LatestVersion = latestClean,
                ReleaseUrl = htmlUrl,
                ExeDownloadUrl = exeUrl,
                ChecksumDownloadUrl = shaUrl,
                Message = isNewer
                    ? $"New version v{latestClean} is available."
                    : $"AppDock v{currentVersion} is up to date."
            };
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult
            {
                Success = false,
                CurrentVersion = currentVersion,
                Message = $"Update check failed: {ex.Message}"
            };
        }
    }

    public async Task<string> DownloadAndVerifyUpdateAsync(
        AppUpdateCheckResult release,
        string updatesDir,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (string.IsNullOrWhiteSpace(release.ExeDownloadUrl))
        {
            throw new InvalidOperationException("Portable executable download URL was not found in the GitHub release.");
        }

        if (string.IsNullOrWhiteSpace(release.ChecksumDownloadUrl))
        {
            throw new InvalidOperationException("SHA-256 checksum asset (.sha256) was not found in the GitHub release. Self-update aborted for integrity protection.");
        }

        Directory.CreateDirectory(updatesDir);
        var safeVersion = Regex.Replace(
            string.IsNullOrWhiteSpace(release.LatestVersion) ? "latest" : release.LatestVersion,
            @"[^A-Za-z0-9._-]",
            "_");
        var stagedPath = Path.Combine(updatesDir, $"AppDock-v{safeVersion}.exe.new");

        try
        {
            progress?.Report($"Downloading AppDock v{release.LatestVersion}...");
            using (var response = await _httpClient.GetAsync(release.ExeDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var netStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var fileStream = File.Create(stagedPath);
                await netStream.CopyToAsync(fileStream, cancellationToken).ConfigureAwait(false);
            }

            progress?.Report("Verifying SHA-256 checksum...");
            var checksumRaw = await _httpClient.GetStringAsync(release.ChecksumDownloadUrl, cancellationToken).ConfigureAwait(false);
            var match = Sha256HexRegex().Match(checksumRaw);
            if (!match.Success)
            {
                throw new InvalidOperationException("Failed to parse expected SHA-256 checksum from release asset.");
            }

            var expectedHash = match.Groups[1].Value.ToLowerInvariant();
            await using var verifyStream = File.OpenRead(stagedPath);
            var actualBytes = await SHA256.HashDataAsync(verifyStream, cancellationToken).ConfigureAwait(false);
            var actualHash = Convert.ToHexStringLower(actualBytes);

            if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"SHA-256 verification failed (expected {expectedHash[..12]}..., got {actualHash[..12]}...).");
            }

            return stagedPath;
        }
        catch
        {
            if (File.Exists(stagedPath))
            {
                try { File.Delete(stagedPath); } catch { }
            }
            throw;
        }
    }

    public static string BuildSelfReplaceScript(int currentPid, string currentExePath, string stagedExePath)
    {
        var sb = new StringBuilder();
        sb.Append("@echo off\r\n");
        sb.Append("setlocal\r\n");
        sb.Append($"set \"TARGET_PID={currentPid}\"\r\n");
        sb.Append($"set \"CUR_EXE={currentExePath}\"\r\n");
        sb.Append($"set \"NEW_EXE={stagedExePath}\"\r\n");
        sb.Append("set \"BAK_EXE=%CUR_EXE%.bak\"\r\n");
        sb.Append("for /L %%i in (1,1,30) do (\r\n");
        sb.Append("  tasklist /FI \"PID eq %TARGET_PID%\" 2>nul | find \"%TARGET_PID%\" >nul\r\n");
        sb.Append("  if errorlevel 1 goto backup_exe\r\n");
        sb.Append("  ping -n 2 127.0.0.1 >nul\r\n");
        sb.Append(")\r\n");
        sb.Append(":backup_exe\r\n");
        sb.Append("if not exist \"%NEW_EXE%\" goto launch_existing\r\n");
        sb.Append("if exist \"%BAK_EXE%\" del /F /Q \"%BAK_EXE%\" >nul 2>nul\r\n");
        sb.Append("for /L %%b in (1,1,15) do (\r\n");
        sb.Append("  move /Y \"%CUR_EXE%\" \"%BAK_EXE%\" >nul 2>nul\r\n");
        sb.Append("  if not errorlevel 1 goto apply_new\r\n");
        sb.Append("  ping -n 2 127.0.0.1 >nul\r\n");
        sb.Append(")\r\n");
        sb.Append("goto launch_existing\r\n");
        sb.Append(":apply_new\r\n");
        sb.Append("for /L %%j in (1,1,15) do (\r\n");
        sb.Append("  move /Y \"%NEW_EXE%\" \"%CUR_EXE%\" >nul 2>nul\r\n");
        sb.Append("  if not errorlevel 1 goto cleanup_and_launch\r\n");
        sb.Append("  ping -n 2 127.0.0.1 >nul\r\n");
        sb.Append(")\r\n");
        sb.Append(":rollback\r\n");
        sb.Append("if exist \"%BAK_EXE%\" move /Y \"%BAK_EXE%\" \"%CUR_EXE%\" >nul 2>nul\r\n");
        sb.Append("goto launch_existing\r\n");
        sb.Append(":cleanup_and_launch\r\n");
        sb.Append("if exist \"%BAK_EXE%\" del /F /Q \"%BAK_EXE%\" >nul 2>nul\r\n");
        sb.Append("if exist \"%CUR_EXE%\" start \"\" \"%CUR_EXE%\" --post-update\r\n");
        sb.Append("goto end_script\r\n");
        sb.Append(":launch_existing\r\n");
        sb.Append("if exist \"%CUR_EXE%\" start \"\" \"%CUR_EXE%\"\r\n");
        sb.Append(":end_script\r\n");
        sb.Append("del \"%~f0\" >nul 2>nul\r\n");
        return sb.ToString();
    }

    public static void LaunchSelfReplaceUpdater(
        string updatesDir,
        int currentPid,
        string currentExePath,
        string stagedExePath)
    {
        Directory.CreateDirectory(updatesDir);
        var scriptPath = Path.Combine(updatesDir, "apply-update.cmd");
        var scriptContent = BuildSelfReplaceScript(currentPid, currentExePath, stagedExePath);
        File.WriteAllText(scriptPath, scriptContent, Encoding.ASCII);

        var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{scriptPath}\"",
            WorkingDirectory = updatesDir,
            UseShellExecute = false,
            CreateNoWindow = true
        });

        if (process is null)
        {
            throw new InvalidOperationException("Failed to launch the self-replace updater process.");
        }
    }

    internal static bool IsNewerVersion(string currentRaw, string latestRaw)
    {
        var currentClean = currentRaw.TrimStart('v', 'V').Split('-')[0];
        var latestClean = latestRaw.TrimStart('v', 'V').Split('-')[0];

        if (Version.TryParse(currentClean, out var currentVer) &&
            Version.TryParse(latestClean, out var latestVer))
        {
            return latestVer > currentVer;
        }

        return false;
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AppDock", AppVersionInfo.CurrentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    [GeneratedRegex(@"\b([0-9a-fA-F]{64})\b", RegexOptions.Compiled)]
    private static partial Regex Sha256HexRegex();
}
