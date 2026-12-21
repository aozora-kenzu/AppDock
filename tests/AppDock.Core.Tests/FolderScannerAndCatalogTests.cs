using AppDock.Core.Models;
using AppDock.Core.Services;
using Xunit;

namespace AppDock.Core.Tests;

public sealed class FolderScannerAndCatalogTests : IDisposable
{
    private readonly string _tempRoot;

    public FolderScannerAndCatalogTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"AppDockTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public void BatchScanner_DiscoversSupportedTypes_AndFiltersNoiseAndIgnoredFolders()
    {
        var suiteRoot = Path.Combine(_tempRoot, "PortableSuite");
        var appA = Path.Combine(suiteRoot, "WinFTP");
        var appB = Path.Combine(suiteRoot, "Scripts");
        var ignoredBin = Path.Combine(suiteRoot, "WinFTP", "bin");
        Directory.CreateDirectory(appA);
        Directory.CreateDirectory(appB);
        Directory.CreateDirectory(ignoredBin);

        File.WriteAllText(Path.Combine(appA, "WinFTP.exe"), "stub");
        File.WriteAllText(Path.Combine(appA, "unins000.exe"), "stub");
        File.WriteAllText(Path.Combine(appA, "crashpad_handler.exe"), "stub");
        File.WriteAllText(Path.Combine(ignoredBin, "HiddenBin.exe"), "stub");
        File.WriteAllText(Path.Combine(appB, "deploy.ps1"), "Write-Host ok");
        File.WriteAllText(Path.Combine(appB, "run.bat"), "@echo off");
        File.WriteAllText(Path.Combine(appB, "Docs.url"), "[InternetShortcut]\r\nURL=https://botsec.dev\r\n");

        var scanner = new FolderScannerService();
        var source = new ScanSource
        {
            Name = "PortableSuite",
            FolderPath = suiteRoot,
            Mode = ScanSourceMode.BatchFolder,
            MaxDepth = 3,
            AutoCategoryFromSubfolder = true
        };

        var results = scanner.ScanFolder(source);

        Assert.Equal(4, results.Count);
        Assert.Contains(results, c => c.DisplayName == "WinFTP" && c.SuggestedCategory == "WinFTP");
        Assert.Contains(results, c => c.DisplayName == "deploy" && c.TargetKind == LaunchTargetKind.PowerShellScript);
        Assert.Contains(results, c => c.DisplayName == "run" && c.TargetKind == LaunchTargetKind.BatchScript);
        Assert.Contains(results, c => c.DisplayName == "Docs" && c.TargetPath == "https://botsec.dev");
        Assert.DoesNotContain(results, c => c.DisplayName.Contains("unins", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(results, c => c.DisplayName.Contains("crashpad", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(results, c => c.DisplayName == "HiddenBin");
    }

    [Fact]
    public void SingleFolderScanner_RanksMatchingRootExeHighest_AndPreselectsOnlyTopWhenMultiple()
    {
        var appDir = Path.Combine(_tempRoot, "MyTool");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "MyTool.exe"), "stub");
        File.WriteAllText(Path.Combine(appDir, "MyTool-cli.exe"), "stub");
        File.WriteAllText(Path.Combine(appDir, "start.bat"), "@echo off");

        var scanner = new FolderScannerService();
        var source = new ScanSource
        {
            Name = "MyTool",
            FolderPath = appDir,
            Mode = ScanSourceMode.SingleFolder,
            MaxDepth = 2
        };

        var results = scanner.ScanFolder(source);

        Assert.Equal(3, results.Count);
        Assert.Equal("MyTool", results[0].DisplayName);
        Assert.True(results[0].IsSelected);
        Assert.False(results[1].IsSelected);
        Assert.False(results[2].IsSelected);
    }

    [Fact]
    public void CatalogRescan_PreservesUserEditedMetadata()
    {
        var appRoot = Path.Combine(_tempRoot, "Launcher");
        var toolsDir = Path.Combine(appRoot, "Tools");
        Directory.CreateDirectory(toolsDir);
        var exePath = Path.Combine(toolsDir, "QuickApp.exe");
        File.WriteAllText(exePath, "stub");

        var storage = new PortableStorageService(appRoot);
        var log = new LogService(storage.LogsDir);
        var resolver = new ShortcutResolverService();
        var scanner = new FolderScannerService(resolver);
        var catalog = new AppCatalogService(storage, resolver, scanner, log);
        catalog.LoadAll();

        var source = new ScanSource
        {
            Name = "Tools",
            FolderPath = toolsDir,
            Mode = ScanSourceMode.BatchFolder,
            MaxDepth = 2
        };
        catalog.AddOrUpdateSource(source);
        catalog.RescanSource(source);

        var entry = Assert.Single(catalog.Apps);
        entry.Name = "My Custom QuickApp";
        entry.Category = "Favorites";
        entry.Arguments = "--fast";
        catalog.UpdateApp(entry);

        // Rescan ulang tidak boleh menimpa nama/kategori/argumen yang sudah diedit user
        catalog.RescanSource(source);
        var after = Assert.Single(catalog.Apps);
        Assert.Equal("My Custom QuickApp", after.Name);
        Assert.Equal("Favorites", after.Category);
        Assert.Equal("--fast", after.Arguments);
    }

    [Fact]
    public void PortableStorage_ConvertsSameDrivePathsToRelative_AndResolvesBack()
    {
        var appRoot = Path.Combine(_tempRoot, "PortableApp");
        var targetFile = Path.Combine(appRoot, "Apps", "Demo.exe");
        var storage = new PortableStorageService(appRoot);

        var stored = storage.ToStorablePath(targetFile, preferRelative: true);
        Assert.False(Path.IsPathRooted(stored));
        Assert.Equal(Path.GetFullPath(targetFile), storage.ResolveRuntimePath(stored));
    }

    [Fact]
    public void HotkeyParser_ParsesValidGestures_AndRejectsMissingModifier()
    {
        Assert.True(HotkeyParser.TryParse("Alt+Space", out var parsed, out var err));
        Assert.Equal(string.Empty, err);
        Assert.Equal("Alt+Space", parsed.NormalizedGesture);
        Assert.Equal((uint)0x20, parsed.VirtualKey);
        Assert.True((parsed.Modifiers & HotkeyParser.ModAlt) != 0);

        Assert.False(HotkeyParser.TryParse("Space", out _, out var err2));
        Assert.NotEmpty(err2);
    }

    [Fact]
    public void AnimationPolicy_EnforcesMutualExclusivity_AndOverridesOsFlag()
    {
        var (force1, reduced1) = AnimationPolicyHelper.ApplyForceSmoothToggle(true, true);
        Assert.True(force1);
        Assert.False(reduced1);

        var (force2, reduced2) = AnimationPolicyHelper.ApplyReducedMotionToggle(true, true);
        Assert.False(force2);
        Assert.True(reduced2);

        Assert.True(AnimationPolicyHelper.ShouldEnableAnimations(forceSmoothAnimations: true, reducedMotion: false, osAnimationsEnabled: false));
        Assert.False(AnimationPolicyHelper.ShouldEnableAnimations(forceSmoothAnimations: false, reducedMotion: true, osAnimationsEnabled: true));
    }

    [Fact]
    public void SingleInstanceGuard_PreventsDuplicate_AndAllowsReacquireAfterRelease()
    {
        var folder = Path.Combine(_tempRoot, "InstanceFolder");
        Directory.CreateDirectory(folder);

        using var primary = SingleInstanceGuard.TryAcquire(folder);
        Assert.True(primary.IsPrimaryInstance);

        // Named Mutex pada Windows bersifat re-entrant di thread yang sama -> uji instance kedua dari thread terpisah
        var secondAcquired = true;
        var t = new Thread(() =>
        {
            using var second = SingleInstanceGuard.TryAcquire(folder);
            secondAcquired = second.IsPrimaryInstance;
        });
        t.Start();
        t.Join();
        Assert.False(secondAcquired);

        primary.ReleaseForRestart();

        using var restarted = SingleInstanceGuard.TryAcquire(folder, TimeSpan.FromSeconds(1));
        Assert.True(restarted.IsPrimaryInstance);
    }

    [Fact]
    public void UpdateService_DetectsNewerVersion_AndGeneratesSafeSelfReplaceScript()
    {
        Assert.True(GitHubUpdateService.IsNewerVersion("1.0.0", "1.0.1"));
        Assert.False(GitHubUpdateService.IsNewerVersion("1.0.0", "1.0.0"));

        var script = GitHubUpdateService.BuildSelfReplaceScript(1234, @"C:\Apps\AppDock.exe", @"C:\Apps\data\updates\AppDock-v1.0.1.exe.new");
        Assert.Contains("--post-update", script);
        Assert.Contains(":rollback", script);
        Assert.DoesNotContain("rmdir", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SecretMasker_RedactsSensitiveTokens()
    {
        var masked = SecretMasker.Redact("Authorization: Bearer supersecretvalue token=abc123 ghp_1234567890abcdef");
        Assert.DoesNotContain("supersecretvalue", masked);
        Assert.DoesNotContain("abc123", masked);
        Assert.DoesNotContain("ghp_1234567890abcdef", masked);
    }

    [Fact]
    public void Settings_DefaultsToMiniLauncherHotkeyTarget_AndPersistsRoundTrip()
    {
        var appRoot = Path.Combine(_tempRoot, "SettingsCheck");
        var storage = new PortableStorageService(appRoot);

        var initial = storage.LoadSettings();
        Assert.Equal(HotkeyLaunchTarget.MiniLauncher, initial.GlobalHotkeyTarget);

        initial.GlobalHotkeyTarget = HotkeyLaunchTarget.FullWindow;
        storage.SaveSettings(initial);

        var reloaded = storage.LoadSettings();
        Assert.Equal(HotkeyLaunchTarget.FullWindow, reloaded.GlobalHotkeyTarget);
    }

    [Fact]
    public void DockSettings_ClampsBounds_AndPersistsRoundTrip()
    {
        var appRoot = Path.Combine(_tempRoot, "DockSettingsCheck");
        var storage = new PortableStorageService(appRoot);

        var settings = storage.LoadSettings();
        Assert.False(settings.Dock.Enabled);
        Assert.False(settings.Dock.StatusBarOnly);
        Assert.False(settings.Dock.HideWindowsTaskbar);
        Assert.Equal(0, settings.Dock.AutoHideRevealDelayMs);
        Assert.True(settings.Dock.ShowWindowHoverPreview);
        Assert.Equal(240, settings.Dock.WindowPreviewWidth);
        Assert.True(settings.Dock.ShowStatusBar);
        Assert.True(settings.Dock.ShowSectionDividers);
        Assert.True(settings.Dock.ShowStorageMonitor);
        Assert.True(settings.Dock.ShowSystemTrayButton);
        Assert.True(settings.Dock.ShowMiniLauncherInDock);
        Assert.True(settings.Dock.ShowPowerActions);
        Assert.Equal(DockMiniLauncherPosition.Right, settings.Dock.MiniLauncherPosition);
        Assert.Equal(DockStatusBarPosition.AttachedToDock, settings.Dock.StatusBarPosition);

        settings.Dock.Enabled = true;
        settings.Dock.HideWindowsTaskbar = true;
        settings.Dock.AutoHideRevealDelayMs = 2500;
        settings.Dock.ShowWindowHoverPreview = false;
        settings.Dock.WindowPreviewWidth = 900;
        settings.Dock.IconSize = 999;
        settings.Dock.StatusBarFontSize = 2.0;
        settings.Dock.DockLabelFontSize = 40.0;
        settings.Dock.BackgroundOpacityPercent = 10;
        settings.Dock.ContentMode = DockContentMode.PinnedOnly;
        settings.Dock.ShowNetMonitor = false;
        settings.Dock.ShowStorageMonitor = false;
        settings.Dock.ShowSystemTrayButton = false;
        settings.Dock.ShowMiniLauncherInDock = false;
        settings.Dock.ShowPowerActions = false;
        settings.Dock.MiniLauncherPosition = DockMiniLauncherPosition.Left;
        settings.Dock.StatusBarPosition = DockStatusBarPosition.TopOfScreen;

        storage.SaveSettings(settings);
        var reloaded = storage.LoadSettings();

        Assert.True(reloaded.Dock.Enabled);
        Assert.True(reloaded.Dock.HideWindowsTaskbar);
        Assert.Equal(1000, reloaded.Dock.AutoHideRevealDelayMs);
        Assert.False(reloaded.Dock.ShowWindowHoverPreview);
        Assert.Equal(420, reloaded.Dock.WindowPreviewWidth);
        Assert.Equal(64, reloaded.Dock.IconSize);
        Assert.Equal(9.0, reloaded.Dock.StatusBarFontSize);
        Assert.Equal(14.0, reloaded.Dock.DockLabelFontSize);
        Assert.Equal(65, reloaded.Dock.BackgroundOpacityPercent);
        Assert.Equal(DockContentMode.PinnedOnly, reloaded.Dock.ContentMode);
        Assert.False(reloaded.Dock.ShowNetMonitor);
        Assert.False(reloaded.Dock.ShowStorageMonitor);
        Assert.False(reloaded.Dock.ShowSystemTrayButton);
        Assert.False(reloaded.Dock.ShowMiniLauncherInDock);
        Assert.False(reloaded.Dock.ShowPowerActions);
        Assert.Equal(DockMiniLauncherPosition.Left, reloaded.Dock.MiniLauncherPosition);
        Assert.Equal(DockStatusBarPosition.TopOfScreen, reloaded.Dock.StatusBarPosition);
    }

    [Fact]
    public void InstalledApps_ShellAppsFolderUri_AddsPinsAndBuildsExplorerLaunchInfo()
    {
        var appRoot = Path.Combine(_tempRoot, "InstalledAppsCheck");
        var storage = new PortableStorageService(appRoot);
        var log = new LogService(storage.LogsDir);
        var resolver = new ShortcutResolverService();
        var scanner = new FolderScannerService(resolver);
        var catalog = new AppCatalogService(storage, resolver, scanner, log);
        catalog.LoadAll();

        const string shellTarget = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";
        Assert.True(PortableStorageService.IsWebOrUri(shellTarget));
        Assert.Equal(shellTarget, storage.ToStorablePath(shellTarget, preferRelative: true));
        Assert.Equal(shellTarget, storage.ResolveRuntimePath(shellTarget));

        var added = catalog.AddOrPinInstalledApp(
            "Calculator",
            shellTarget,
            shellTarget,
            string.Empty,
            string.Empty,
            "Windows Apps",
            LaunchTargetKind.Shortcut,
            shellTarget,
            pinToDock: true,
            out var wasAdded);

        Assert.NotNull(added);
        Assert.True(wasAdded);
        Assert.True(added!.IsPinned);
        Assert.False(added.IsMissing);
        Assert.NotNull(catalog.FindByTargetOrOrigin(shellTarget));

        var psi = ProcessLauncherService.BuildProcessStartInfo(added, shellTarget, string.Empty, runAdmin: false);
        Assert.Equal("explorer.exe", psi.FileName);
        Assert.Equal(shellTarget, psi.Arguments);
    }

    [Fact]
    public void LaunchpadSettings_ClampsBounds_AndPersistsRoundTrip()
    {
        var appRoot = Path.Combine(_tempRoot, "LaunchpadSettingsCheck");
        var storage = new PortableStorageService(appRoot);

        var settings = storage.LoadSettings();
        Assert.Equal(LaunchpadDisplayMode.Compact, settings.Launchpad.DisplayMode);
        Assert.Equal(LaunchpadTab.StartMenu, settings.Launchpad.DefaultTab);
        Assert.True(settings.Launchpad.ShowAppLabels);
        Assert.True(settings.Launchpad.CloseOnLaunch);

        settings.Launchpad.DisplayMode = LaunchpadDisplayMode.Fullscreen;
        settings.Launchpad.DefaultTab = LaunchpadTab.PinnedApps;
        settings.Launchpad.IconSize = 200;
        settings.Launchpad.TileWidth = 40;
        settings.Launchpad.TileHeight = 999;
        settings.Launchpad.LabelFontSize = 30.0;
        settings.Launchpad.TileSpacing = 1;
        settings.Launchpad.PopupWidth = 100;
        settings.Launchpad.PopupHeight = 2000;
        settings.Launchpad.FullscreenContentWidthPercent = 99;
        settings.Launchpad.BackgroundOpacityPercent = 10;
        settings.Launchpad.ShowAppLabels = false;
        settings.Launchpad.ShowPinBadges = false;
        settings.Launchpad.CloseOnBackdropClick = false;

        storage.SaveSettings(settings);
        var reloaded = storage.LoadSettings();

        Assert.Equal(LaunchpadDisplayMode.Fullscreen, reloaded.Launchpad.DisplayMode);
        Assert.Equal(LaunchpadTab.PinnedApps, reloaded.Launchpad.DefaultTab);
        Assert.Equal(96, reloaded.Launchpad.IconSize);
        Assert.Equal(84, reloaded.Launchpad.TileWidth);
        Assert.Equal(172, reloaded.Launchpad.TileHeight);
        Assert.Equal(18.0, reloaded.Launchpad.LabelFontSize);
        Assert.Equal(4, reloaded.Launchpad.TileSpacing);
        Assert.Equal(520, reloaded.Launchpad.PopupWidth);
        Assert.Equal(860, reloaded.Launchpad.PopupHeight);
        Assert.Equal(96, reloaded.Launchpad.FullscreenContentWidthPercent);
        Assert.Equal(60, reloaded.Launchpad.BackgroundOpacityPercent);
        Assert.False(reloaded.Launchpad.ShowAppLabels);
        Assert.False(reloaded.Launchpad.ShowPinBadges);
        Assert.False(reloaded.Launchpad.CloseOnBackdropClick);
    }

    [Fact]
    public void AppSearchMatcher_RanksAccurateMatchesHighest_AndRejectsPathAndSubsequenceNoise()
    {
        var edge = new AppEntry
        {
            Name = "Microsoft Edge",
            TargetPath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            Category = "Windows Apps"
        };
        var appDock = new AppEntry
        {
            Name = "AppDock",
            TargetPath = @"C:\Apps\AppDock\AppDock.exe",
            Category = "General"
        };
        var vsCode = new AppEntry
        {
            Name = "Visual Studio Code",
            TargetPath = @"C:\Apps\Microsoft VS Code\Code.exe",
            Category = "Developer"
        };
        var calcUwp = new AppEntry
        {
            Name = "Calculator",
            TargetPath = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
            Category = "Windows Apps"
        };

        // 1. Folder path ("Application", "Program Files", "apps_build", "shell:AppsFolder") tidak boleh mencemari hasil
        Assert.Equal(0, AppCatalogService.FuzzyMatchScore(edge, "program"));
        Assert.Equal(0, AppCatalogService.FuzzyMatchScore(edge, "application"));
        Assert.Equal(0, AppCatalogService.FuzzyMatchScore(calcUwp, "appsfolder"));
        Assert.Equal(0, AppCatalogService.FuzzyMatchScore(calcUwp, "app"));
        Assert.True(AppCatalogService.FuzzyMatchScore(appDock, "app") >= 800);

        // 2. Subsequence huruf acak ("mc" -> "M...c..." pada "Microsoft Edge") tidak boleh cocok
        Assert.Equal(0, AppCatalogService.FuzzyMatchScore(edge, "mc"));

        // 3. Pencarian akurat berdasarkan kata, nama executable, multi-kata, dan akronim awal kata
        Assert.True(AppCatalogService.FuzzyMatchScore(edge, "edge") >= 700);
        Assert.True(AppCatalogService.FuzzyMatchScore(edge, "msedge") >= 400);
        Assert.True(AppCatalogService.FuzzyMatchScore(vsCode, "vs code") > 0);
        Assert.True(AppCatalogService.FuzzyMatchScore(vsCode, "vsc") >= 500);
        Assert.True(AppCatalogService.FuzzyMatchScore(appDock, "dock") >= 700); // CamelCase boundary
    }

    [Fact]
    public void CatalogReorder_SupportsInsertBeforeAfter_AndSyncPinnedWithTarget()
    {
        var appRoot = Path.Combine(_tempRoot, "ReorderCheck");
        var storage = new PortableStorageService(appRoot);
        var log = new LogService(storage.LogsDir);
        var resolver = new ShortcutResolverService();
        var scanner = new FolderScannerService(resolver);
        var catalog = new AppCatalogService(storage, resolver, scanner, log);
        catalog.LoadAll();

        var a = new AppEntry { Id = "a", Name = "Alpha", TargetPath = "https://example.com/a", IsPinned = true, SortOrder = 0 };
        var b = new AppEntry { Id = "b", Name = "Beta", TargetPath = "https://example.com/b", IsPinned = true, SortOrder = 1 };
        var c = new AppEntry { Id = "c", Name = "Gamma", TargetPath = "https://example.com/c", IsPinned = false, SortOrder = 2 };
        catalog.Apps.AddRange([a, b, c]);
        catalog.SaveAll();

        // Pindahkan Alpha ke kanan Beta (insertAfter: true) -> urutan menjadi Beta, Alpha, Gamma
        Assert.True(catalog.ReorderApp("a", "b", insertAfter: true, syncPinnedWithTarget: true));
        Assert.Equal(["b", "a", "c"], catalog.QueryApps(null, "All", null, null).Select(static x => x.Id).ToArray());

        // Pindahkan Gamma (tidak di-pin) ke kiri Beta (di-pin) dengan syncPinnedWithTarget: true -> Gamma ikut di-pin & berada di urutan pertama
        Assert.True(catalog.ReorderApp("c", "b", insertAfter: false, syncPinnedWithTarget: true));
        var ordered = catalog.QueryApps(null, "All", null, null);
        Assert.Equal(["c", "b", "a"], ordered.Select(static x => x.Id).ToArray());
        Assert.True(ordered[0].IsPinned);
    }

    [Fact]
    public void DockSettings_StatusBarOnly_ForcesTopOfScreen_AndDisablesDock()
    {
        var appRoot = Path.Combine(_tempRoot, "StatusBarOnlyCheck");
        var storage = new PortableStorageService(appRoot);

        var settings = storage.LoadSettings();
        settings.Dock.Enabled = true;
        settings.Dock.StatusBarOnly = true;
        settings.Dock.ShowStatusBar = false;
        settings.Dock.StatusBarPosition = DockStatusBarPosition.AttachedToDock;

        storage.SaveSettings(settings);
        var reloaded = storage.LoadSettings();

        Assert.True(reloaded.Dock.StatusBarOnly);
        Assert.False(reloaded.Dock.Enabled);
        Assert.True(reloaded.Dock.ShowStatusBar);
        Assert.Equal(DockStatusBarPosition.TopOfScreen, reloaded.Dock.StatusBarPosition);
    }

    [Fact]
    public async Task UpdateService_RequiresChecksumAsset_ForCanSelfUpdate_AndDownload()
    {
        var baseUrl = $"{Uri.UriSchemeHttps}://releases.invalid";
        var missingChecksum = new AppUpdateCheckResult
        {
            Success = true,
            UpdateAvailable = true,
            LatestVersion = "2.0.0",
            ExeDownloadUrl = $"{baseUrl}/AppDock.exe",
            ChecksumDownloadUrl = string.Empty
        };

        Assert.False(missingChecksum.CanSelfUpdate);

        var service = new GitHubUpdateService();
        var updatesDir = Path.Combine(_tempRoot, "UpdatesTest");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DownloadAndVerifyUpdateAsync(missingChecksum, updatesDir));

        missingChecksum.ChecksumDownloadUrl = $"{baseUrl}/AppDock.exe.sha256";
        Assert.True(missingChecksum.CanSelfUpdate);
    }

    [Fact]
    public void Catalog_LnkShortcutTargetChange_UpdatesExistingEntryWithoutDuplicate()
    {
        var appRoot = Path.Combine(_tempRoot, "LnkDedupTest");
        var toolsDir = Path.Combine(appRoot, "Shortcuts");
        Directory.CreateDirectory(toolsDir);
        var lnkPath = Path.Combine(toolsDir, "MyTool.lnk");
        var exeV1 = Path.Combine(appRoot, "v1", "MyTool.exe");
        var exeV2 = Path.Combine(appRoot, "v2", "MyTool.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exeV1)!);
        Directory.CreateDirectory(Path.GetDirectoryName(exeV2)!);
        File.WriteAllText(lnkPath, "lnk");
        File.WriteAllText(exeV1, "v1");
        File.WriteAllText(exeV2, "v2");

        var storage = new PortableStorageService(appRoot);
        var log = new LogService(storage.LogsDir);
        var resolver = new ShortcutResolverService();
        var scanner = new FolderScannerService(resolver);
        var catalog = new AppCatalogService(storage, resolver, scanner, log);
        catalog.LoadAll();

        var source = new ScanSource { Name = "Shortcuts", FolderPath = toolsDir, Mode = ScanSourceMode.BatchFolder };
        catalog.AddOrUpdateSource(source);

        var candV1 = new ScanCandidate
        {
            DisplayName = "MyTool",
            FullPath = lnkPath,
            TargetPath = exeV1,
            TargetKind = LaunchTargetKind.Shortcut,
            SuggestedCategory = "Tools",
            IsSelected = true
        };
        catalog.ApplyCandidates(source, [candV1], markUnseenMissing: true);
        var first = Assert.Single(catalog.Apps);
        var originalId = first.Id;

        var candV2 = new ScanCandidate
        {
            DisplayName = "MyTool",
            FullPath = lnkPath,
            TargetPath = exeV2,
            TargetKind = LaunchTargetKind.Shortcut,
            SuggestedCategory = "Tools",
            IsSelected = true
        };
        var summary = catalog.ApplyCandidates(source, [candV2], markUnseenMissing: true);

        Assert.Equal(0, summary.Added);
        Assert.Equal(1, summary.Updated);
        var updated = Assert.Single(catalog.Apps);
        Assert.Equal(originalId, updated.Id);
        Assert.Equal(Path.GetFullPath(exeV2), storage.ResolveRuntimePath(updated.TargetPath));
        Assert.False(updated.IsMissing);
    }

    [Fact]
    public void PortableStorage_CorruptJson_CreatesBackup_NotifiesAndBlocksEmptyOverwrite()
    {
        var appRoot = Path.Combine(_tempRoot, "CorruptJsonTest");
        var storage = new PortableStorageService(appRoot);
        const string corruptContent = "{ invalid json !!!";
        File.WriteAllText(storage.AppsFilePath, corruptContent);

        string? notifiedFile = null;
        string? notifiedBackup = null;
        storage.CorruptFileDetected += (file, backup, _) =>
        {
            notifiedFile = file;
            notifiedBackup = backup;
        };

        var loaded = storage.LoadApps();

        Assert.Empty(loaded);
        Assert.True(storage.HasCorruptDataFiles);
        Assert.Equal(storage.AppsFilePath, notifiedFile);
        Assert.False(string.IsNullOrWhiteSpace(notifiedBackup));
        Assert.True(File.Exists(notifiedBackup));
        Assert.Equal(corruptContent, File.ReadAllText(notifiedBackup!));

        // Autosave koleksi kosong tidak boleh menimpa file korup
        storage.SaveApps([]);
        Assert.Equal(corruptContent, File.ReadAllText(storage.AppsFilePath));

        // Menyimpan data valid baru diperbolehkan dan menghapus flag korup
        storage.SaveApps([new AppEntry { Name = "Valid", TargetPath = Path.Combine(appRoot, "Valid.exe") }]);
        Assert.False(storage.HasCorruptDataFiles);
        Assert.Single(storage.LoadApps());
    }

    [Fact]
    public void SourceWatcher_TriggersOnInPlaceFileChange()
    {
        var appRoot = Path.Combine(_tempRoot, "WatcherChangedTest");
        var watchDir = Path.Combine(appRoot, "Watched");
        Directory.CreateDirectory(watchDir);
        var batFile = Path.Combine(watchDir, "tool.bat");
        File.WriteAllText(batFile, "@echo v1");

        var storage = new PortableStorageService(appRoot);
        var log = new LogService(storage.LogsDir);
        using var watcher = new SourceWatcherService(storage, log);
        using var signaled = new ManualResetEventSlim(false);
        string? changedSourceId = null;

        watcher.SourceChanged += id =>
        {
            changedSourceId = id;
            signaled.Set();
        };

        var source = new ScanSource
        {
            Name = "Watched",
            FolderPath = watchDir,
            Mode = ScanSourceMode.BatchFolder,
            AutoWatch = true,
            Enabled = true
        };
        watcher.SyncWatchers([source]);

        // Ubah file in-place (memicu event Changed / LastWrite)
        File.WriteAllText(batFile, "@echo v2");

        Assert.True(signaled.Wait(TimeSpan.FromSeconds(4)));
        Assert.Equal(source.Id, changedSourceId);
    }
}
