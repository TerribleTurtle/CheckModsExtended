using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneOf;
using OneOf.Types;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModInstallerServiceTests : IDisposable
{
    private readonly string _testRoot;
    private readonly string _appDataDir;
    private readonly string _sptDir;
    private readonly IOptions<AppPaths> _appPathsOptions;
    private readonly IFileSystem _fileSystem;
    private readonly ArchiveLayoutAnalyzer _layoutAnalyzer;
    private readonly FakeProcessRunner _processRunner;

    public ModInstallerServiceTests()
    {
        _testRoot = Path.Combine(Path.GetTempPath(), "ModInstallerServiceTests_" + Guid.NewGuid().ToString("N"));
        _appDataDir = Path.Combine(_testRoot, "AppData");
        _sptDir = Path.Combine(_testRoot, "SPT");

        Directory.CreateDirectory(_appDataDir);
        Directory.CreateDirectory(_sptDir);

        _appPathsOptions = Options.Create(new AppPaths { AppDataDirectory = _appDataDir });
        _fileSystem = new FileSystem();
        _layoutAnalyzer = new ArchiveLayoutAnalyzer(NullLogger<ArchiveLayoutAnalyzer>.Instance, _fileSystem);
        _processRunner = new FakeProcessRunner();
    }

    public void Dispose()
    {
        if (Directory.Exists(_testRoot))
        {
            try
            {
                Directory.Delete(_testRoot, true);
            }
            catch { }
        }
    }

    private static Mod CreateTestMod(
        string name = "TestMod",
        string localVersion = "1.0.0",
        string? latestVersion = "1.1.0",
        string? downloadLink = "https://hub.sp-tarkov.com/files/download/test.zip"
    )
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "guid-" + name,
                FilePath = $"user\\mods\\{name}\\package.json",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = localVersion,
            },
            Api = new ForgeApiMetadata { ApiModId = 123, ApiName = name },
            Update = new ModUpdateState
            {
                LatestVersion = latestVersion,
                DownloadLink = downloadLink,
                UpdateStatus = UpdateStatus.UpdateAvailable,
            },
        };
    }

    private static string CreateZipArchive(string targetZipPath, IDictionary<string, string> entries)
    {
        var parent = Path.GetDirectoryName(targetZipPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        if (File.Exists(targetZipPath))
        {
            File.Delete(targetZipPath);
        }

        using var archive = ZipFile.Open(targetZipPath, ZipArchiveMode.Create);
        foreach (var (entryPath, content) in entries)
        {
            var entry = archive.CreateEntry(entryPath.Replace('\\', '/'), CompressionLevel.Fastest);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return targetZipPath;
    }

    [Fact]
    public async Task InstallModUpdateAsync_NoDownloadLink_ReturnsFailure()
    {
        var mod = CreateTestMod(downloadLink: null);
        var downloader = new FakeModArchiveDownloader();
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.False(result.Success);
        Assert.False(result.RolledBack);
        Assert.Equal("No download link available for mod update.", result.ErrorMessage);
    }

    [Fact]
    public async Task InstallModUpdateAsync_DryRun_ReturnsSuccessAndDiffNoticesWithoutModifyingDisk()
    {
        var mod = CreateTestMod();
        var modDir = Path.Combine(_sptDir, "user", "mods", "TestMod");
        Directory.CreateDirectory(modDir);
        var existingConfigPath = Path.Combine(modDir, "config.json");
        await File.WriteAllTextAsync(existingConfigPath, "{\"OldSetting\": 1}");

        var zipSource = Path.Combine(_testRoot, "source.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string>
            {
                ["package.json"] = "{\"name\":\"TestMod\",\"version\":\"1.1.0\"}",
                ["config.json"] = "{\"OldSetting\": 1, \"NewSetting\": 2}",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(DryRun: true));

        Assert.True(result.Success);
        Assert.False(result.RolledBack);
        Assert.Null(result.BackupPath);
        Assert.Single(result.ConfigNotices);

        var notice = result.ConfigNotices[0];
        Assert.Contains("config.json", notice.ConfigRelativePath);
        Assert.Contains("NewSetting", notice.AddedKeysOrSections);

        // Verify disk was NOT modified
        Assert.False(File.Exists(existingConfigPath + ".new"));
        Assert.Equal("{\"OldSetting\": 1}", await File.ReadAllTextAsync(existingConfigPath));
        Assert.Equal(0, backupService.CreateBackupCallCount);
    }

    [Fact]
    public async Task InstallModUpdateAsync_SuccessfulUpdate_CreatesBackupCleansDirectoryAndDeploysFiles()
    {
        var mod = CreateTestMod();
        var modDir = Path.Combine(_sptDir, "user", "mods", "TestMod");
        Directory.CreateDirectory(modDir);
        await File.WriteAllTextAsync(
            Path.Combine(modDir, "package.json"),
            "{\"name\":\"TestMod\",\"version\":\"1.0.0\"}"
        );
        await File.WriteAllTextAsync(Path.Combine(modDir, "old_file.js"), "console.log('old');");

        var zipSource = Path.Combine(_testRoot, "update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string>
            {
                ["package.json"] = "{\"name\":\"TestMod\",\"version\":\"1.1.0\"}",
                ["new_file.js"] = "console.log('new');",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        // Scanner returns the updated mod at version 1.1.0
        scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "1.1.0" } });

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.False(result.RolledBack);
        Assert.False(result.AuthorUnbumpedVersionWarning);
        Assert.Equal(1, backupService.CreateBackupCallCount);

        // Verify old file was deleted (KeepExtraFiles = false)
        Assert.False(File.Exists(Path.Combine(modDir, "old_file.js")));
        // Verify new file exists
        Assert.True(File.Exists(Path.Combine(modDir, "new_file.js")));
        // Verify package.json updated
        var packageText = await File.ReadAllTextAsync(Path.Combine(modDir, "package.json"));
        Assert.Contains("1.1.0", packageText);
    }

    [Fact]
    public async Task InstallModUpdateAsync_PreservesConfigAndWritesDotNew()
    {
        var mod = CreateTestMod();
        var modDir = Path.Combine(_sptDir, "user", "mods", "TestMod");
        Directory.CreateDirectory(modDir);
        var configPath = Path.Combine(modDir, "config.json");
        await File.WriteAllTextAsync(configPath, "{\"SettingA\": true}");

        var zipSource = Path.Combine(_testRoot, "config_update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string>
            {
                ["package.json"] = "{\"name\":\"TestMod\",\"version\":\"1.1.0\"}",
                ["config.json"] = "{\"SettingA\": true, \"SettingB\": 123}",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "1.1.0" } });

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.Single(result.ConfigNotices);
        Assert.Contains("SettingB", result.ConfigNotices[0].AddedKeysOrSections);

        // Existing config remains intact
        Assert.Equal("{\"SettingA\": true}", await File.ReadAllTextAsync(configPath));
        // .new file was created
        var dotNewPath = configPath + ".new";
        Assert.True(File.Exists(dotNewPath));
        Assert.Contains("SettingB", await File.ReadAllTextAsync(dotNewPath));
    }

    [Fact]
    public async Task InstallModUpdateAsync_PreservesIniConfigAndWritesDotNew()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "guid-client",
                FilePath = "BepInEx\\plugins\\ClientPlugin\\ClientPlugin.dll",
                IsServerMod = false,
                LocalName = "ClientPlugin",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiName = "ClientPlugin" },
            Update = new ModUpdateState
            {
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/client.zip",
                UpdateStatus = UpdateStatus.UpdateAvailable,
            },
        };

        var pluginDir = Path.Combine(_sptDir, "BepInEx", "plugins", "ClientPlugin");
        Directory.CreateDirectory(pluginDir);
        var iniPath = Path.Combine(pluginDir, "settings.ini");
        await File.WriteAllTextAsync(iniPath, "[General]\nEnabled = true\n");

        var zipSource = Path.Combine(_testRoot, "client_update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string>
            {
                ["ClientPlugin.dll"] = "NEWDLL",
                ["settings.ini"] = "[General]\nEnabled = true\nSpeed = 5\n[Extra]\nDebug = false\n",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "2.0.0" } });

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.Single(result.ConfigNotices);
        var notice = result.ConfigNotices[0];
        Assert.Contains("[General]/Speed", notice.AddedKeysOrSections);
        Assert.Contains("[Extra]/Debug", notice.AddedKeysOrSections);
        Assert.True(File.Exists(iniPath + ".new"));
    }

    [Fact]
    public async Task InstallModUpdateAsync_IdenticalConfig_SkipsDotNewAndDiffNotice()
    {
        var mod = CreateTestMod();
        var modDir = Path.Combine(_sptDir, "user", "mods", "TestMod");
        Directory.CreateDirectory(modDir);
        var configPath = Path.Combine(modDir, "config.json");
        await File.WriteAllTextAsync(configPath, "{\"Same\": 1}");

        var zipSource = Path.Combine(_testRoot, "identical_update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string>
            {
                ["package.json"] = "{\"name\":\"TestMod\",\"version\":\"1.1.0\"}",
                ["config.json"] = "{\"Same\": 1}",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "1.1.0" } });

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.Empty(result.ConfigNotices);
        Assert.False(File.Exists(configPath + ".new"));
    }

    [Fact]
    public async Task InstallModUpdateAsync_AuthorUnbumpedVersion_SetsWarningFlagTrue()
    {
        var mod = CreateTestMod(latestVersion: "1.2.0");
        var modDir = Path.Combine(_sptDir, "user", "mods", "TestMod");
        Directory.CreateDirectory(modDir);

        var zipSource = Path.Combine(_testRoot, "unbumped_update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string> { ["package.json"] = "{\"name\":\"TestMod\",\"version\":\"1.0.0\"}" }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        // Author forgot to bump version; scanner still detects 1.0.0
        scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "1.0.0" } });

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.False(result.RolledBack);
        Assert.True(result.AuthorUnbumpedVersionWarning);
    }

    [Fact]
    public async Task InstallModUpdateAsync_ModDisappearsAfterInstall_RestoresBackupAndReturnsRolledBackTrue()
    {
        var mod = CreateTestMod();
        var modDir = Path.Combine(_sptDir, "user", "mods", "TestMod");
        Directory.CreateDirectory(modDir);

        var zipSource = Path.Combine(_testRoot, "disappearing_update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string> { ["package.json"] = "{\"name\":\"TestMod\",\"version\":\"1.1.0\"}" }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        // Scanner returns empty list: mod disappeared!

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.False(result.Success);
        Assert.True(result.RolledBack);
        Assert.Equal(1, backupService.RestoreBackupCallCount);
        Assert.Contains("Mod was not detected by scanner", result.ErrorMessage);
    }

    [Fact]
    public void CollectRelativePathsToBackup_IncludesFilesFromBothFilePathAndPairedComponentPath()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "paired-backup-guid",
                FilePath = "user\\mods\\PairedServerMod\\package.json",
                PairedComponentPath = "BepInEx\\plugins\\PairedClientPlugin\\plugin.dll",
                IsServerMod = true,
                LocalName = "PairedServerMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiName = "PairedServerMod" },
        };

        var serverDir = Path.Combine(_sptDir, "user", "mods", "PairedServerMod");
        var clientDir = Path.Combine(_sptDir, "BepInEx", "plugins", "PairedClientPlugin");
        Directory.CreateDirectory(Path.Combine(serverDir, "src"));
        Directory.CreateDirectory(clientDir);

        File.WriteAllText(Path.Combine(serverDir, "package.json"), "{}");
        File.WriteAllText(Path.Combine(serverDir, "src", "mod.js"), "console.log('hi');");
        File.WriteAllText(Path.Combine(clientDir, "plugin.dll"), "binary");

        var plan = new ModUpdatePlan(mod, _sptDir, Actions: [], TargetDirectoriesToClean: []);
        var service = new ModInstallerService(
            new FakeModArchiveDownloader(string.Empty),
            new ArchiveLayoutAnalyzer(),
            new ModBackupService(
                Options.Create(new AppPaths { AppDataDirectory = _appDataDir }),
                new FileSystem(),
                NullLogger<ModBackupService>.Instance
            ),
            new FakeModScannerService(),
            new FakeProcessRunner(),
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir })
        );

        var relativePaths = service.CollectRelativePathsToBackup(mod, plan, _sptDir);

        var normalized = new HashSet<string>(
            relativePaths.Select(p => p.Replace('\\', '/')),
            StringComparer.OrdinalIgnoreCase
        );

        Assert.Contains("user/mods/PairedServerMod/package.json", normalized);
        Assert.Contains("user/mods/PairedServerMod/src/mod.js", normalized);
        Assert.Contains("BepInEx/plugins/PairedClientPlugin/plugin.dll", normalized);
    }

    [Fact]
    public async Task InstallModUpdateAsync_ClearsPluginScanCacheAndMatchesSemanticEquivalentVersion()
    {
        var zipPath = CreateZipArchive(
            Path.Combine(_testRoot, "sem-equiv.zip"),
            new Dictionary<string, string> { ["BepInEx/plugins/MyClientMod/MyClientMod.dll"] = "dll-v1.0.4.0" }
        );

        var downloader = new FakeModArchiveDownloader(zipPath);
        var backupService = new FakeModBackupService(_fileSystem);
        var scannerService = new FakeModScannerService();
        var pluginCache = new PluginScanCache();
        pluginCache.AddPlugins(Path.Combine(_sptDir, "BepInEx", "plugins", "MyClientMod"), []);

        var mod = CreateTestMod("MyClientMod", "1.0.3", "1.0.4");
        scannerService.ScannedMods.Add(CreateTestMod("MyClientMod", "1.0.4.0", "1.0.4"));

        var service = new ModInstallerService(
            downloader,
            new ArchiveLayoutAnalyzer(),
            backupService,
            scannerService,
            new FakeProcessRunner(),
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir }),
            pluginScanCache: pluginCache
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.False(result.AuthorUnbumpedVersionWarning);
        Assert.False(pluginCache.TryGetPlugins(Path.Combine(_sptDir, "BepInEx", "plugins", "MyClientMod"), out _));
    }

    [Fact]
    public void CollectRelativePathsToBackup_IncludesAllFilesInsideUserModsDirectory_WhenServerModIsDll()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "csharp-mod-guid",
                FilePath = "user\\mods\\CSharpMod\\CSharpMod.dll",
                IsServerMod = true,
                LocalName = "CSharpMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiName = "CSharpMod" },
        };

        var modDir = Path.Combine(_sptDir, "user", "mods", "CSharpMod");
        var subDir = Path.Combine(modDir, "sub");
        Directory.CreateDirectory(subDir);

        File.WriteAllText(Path.Combine(modDir, "CSharpMod.dll"), "dll");
        File.WriteAllText(Path.Combine(modDir, "config.json"), "cfg");
        File.WriteAllText(Path.Combine(subDir, "helper.dll"), "helper");

        var plan = new ModUpdatePlan(mod, _sptDir, Actions: [], TargetDirectoriesToClean: []);
        var service = new ModInstallerService(
            new FakeModArchiveDownloader(string.Empty),
            new ArchiveLayoutAnalyzer(),
            new ModBackupService(
                Options.Create(new AppPaths { AppDataDirectory = _appDataDir }),
                new FileSystem(),
                NullLogger<ModBackupService>.Instance
            ),
            new FakeModScannerService(),
            new FakeProcessRunner(),
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir })
        );

        var relativePaths = service.CollectRelativePathsToBackup(mod, plan, _sptDir);

        var normalized = new HashSet<string>(
            relativePaths.Select(p => p.Replace('\\', '/')),
            StringComparer.OrdinalIgnoreCase
        );

        Assert.Contains("user/mods/CSharpMod/CSharpMod.dll", normalized);
        Assert.Contains("user/mods/CSharpMod/config.json", normalized);
        Assert.Contains("user/mods/CSharpMod/sub/helper.dll", normalized);
    }

    [Fact]
    public async Task InstallModUpdateAsync_SetsRolledBackFalse_WhenRestoreBackupFails()
    {
        var mod = CreateTestMod("RollbackFailureMod", "1.0.0", "1.1.0");
        var modDir = Path.Combine(_sptDir, "user", "mods", "RollbackFailureMod");
        Directory.CreateDirectory(modDir);

        var zipSource = Path.Combine(_testRoot, "disappearing_fail_update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string>
            {
                ["package.json"] = "{\"name\":\"RollbackFailureMod\",\"version\":\"1.1.0\"}",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem)
        {
            RestoreBackupResult = new BackupRestoreError("RollbackFailureMod", "Backup archive not found at fake.zip"),
        };
        var scanner = new FakeModScannerService();
        // Scanner returns empty list: mod disappeared!

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.False(result.Success);
        Assert.False(result.RolledBack);
        Assert.Equal(1, backupService.RestoreBackupCallCount);
    }

    [Fact]
    public async Task InstallModUpdateAsync_MatchesSemVerEquivalentLeadingV_WithoutAuthorUnbumpedWarning()
    {
        var zipPath = CreateZipArchive(
            Path.Combine(_testRoot, "sem-equiv-v.zip"),
            new Dictionary<string, string>
            {
                ["user/mods/LeadingVMod/package.json"] = "{\"name\":\"LeadingVMod\",\"version\":\"v1.2.0\"}",
            }
        );

        var downloader = new FakeModArchiveDownloader(zipPath);
        var backupService = new FakeModBackupService(_fileSystem);
        var scannerService = new FakeModScannerService();

        var mod = CreateTestMod("LeadingVMod", "1.1.0", "1.2.0");
        scannerService.ScannedMods.Add(CreateTestMod("LeadingVMod", "v1.2.0", "1.2.0"));

        var service = new ModInstallerService(
            downloader,
            new ArchiveLayoutAnalyzer(),
            backupService,
            scannerService,
            new FakeProcessRunner(),
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir })
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions());

        Assert.True(result.Success);
        Assert.False(result.AuthorUnbumpedVersionWarning);
    }

    [Fact]
    public async Task InstallModUpdateAsync_Spt41RuntimeSplitLayout_DryRunAndFullMutationWithPatchersAndRollback_Succeeds()
    {
        var gameRoot = Path.Combine(_testRoot, "SPTnewer");
        var sptRuntime = Path.Combine(gameRoot, "SPT_Runtime");
        var serverModDir = Path.Combine(sptRuntime, "user", "mods", "HybridMod");
        var serverConfigDir = Path.Combine(serverModDir, "config");
        var pluginsDir = Path.Combine(gameRoot, "BepInEx", "plugins");
        var patchersDir = Path.Combine(gameRoot, "BepInEx", "patchers");
        var modPatcherDir = Path.Combine(patchersDir, "HybridMod");
        var clientConfigDir = Path.Combine(gameRoot, "BepInEx", "config");

        Directory.CreateDirectory(serverConfigDir);
        Directory.CreateDirectory(pluginsDir);
        Directory.CreateDirectory(modPatcherDir);
        Directory.CreateDirectory(clientConfigDir);

        await File.WriteAllTextAsync(Path.Combine(gameRoot, "EscapeFromTarkov.exe"), "eft");
        await File.WriteAllTextAsync(Path.Combine(sptRuntime, "SPT.Server.exe"), "spt-4.1.6");
        await File.WriteAllTextAsync(Path.Combine(patchersDir, "spt-prepatch.dll"), "core-prepatch");

        var serverDllPath = Path.Combine(serverModDir, "HybridMod.Server.dll");
        var oldServerDataPath = Path.Combine(serverModDir, "old_data.json");
        var serverConfigPath = Path.Combine(serverConfigDir, "config.json");
        var looseClientDllPath = Path.Combine(pluginsDir, "HybridMod.dll");
        var modPatcherDllPath = Path.Combine(modPatcherDir, "HybridMod.Prepatch.dll");
        var oldPatcherHelperPath = Path.Combine(modPatcherDir, "old_patcher_helper.dll");
        var clientCfgPath = Path.Combine(clientConfigDir, "com.author.hybridmod.cfg");

        await File.WriteAllTextAsync(serverDllPath, "server-v1.0.0");
        await File.WriteAllTextAsync(oldServerDataPath, "{\"legacy\":true}");
        await File.WriteAllTextAsync(serverConfigPath, "{\"ExistingKey\":1}");
        await File.WriteAllTextAsync(looseClientDllPath, "client-v1.0.0-loose");
        await File.WriteAllTextAsync(modPatcherDllPath, "patcher-v1.0.0");
        await File.WriteAllTextAsync(oldPatcherHelperPath, "old-helper-v1.0.0");
        await File.WriteAllTextAsync(clientCfgPath, "[General]\nEnabled = true\n");

        var zipPath = CreateZipArchive(
            Path.Combine(_testRoot, "HybridMod-v2.0.0.zip"),
            new Dictionary<string, string>
            {
                ["README.md"] = "Install instructions",
                ["HybridMod-v2.0.0/SPT_Runtime/user/mods/HybridMod/HybridMod.Server.dll"] = "server-v2.0.0",
                ["HybridMod-v2.0.0/SPT_Runtime/user/mods/HybridMod/config/config.json"] =
                    "{\"ExistingKey\":1,\"Enable41Mode\":true}",
                ["HybridMod-v2.0.0/BepInEx/plugins/HybridMod/HybridMod.dll"] = "client-v2.0.0-subfolder",
                ["HybridMod-v2.0.0/BepInEx/patchers/HybridMod/HybridMod.Prepatch.dll"] = "patcher-v2.0.0",
                ["HybridMod-v2.0.0/BepInEx/config/com.author.hybridmod.cfg"] =
                    "[General]\nEnabled = true\n[Spt41]\nNewToggle = false\n",
            }
        );

        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.hybridmod",
                FilePath = serverDllPath,
                PairedComponentPath = looseClientDllPath,
                IsServerMod = true,
                LocalName = "HybridMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 777, ApiName = "HybridMod" },
            Update = new ModUpdateState
            {
                LatestVersion = "2.0.0",
                DownloadLink = "https://hub.sp-tarkov.com/files/download/HybridMod.zip",
                UpdateStatus = UpdateStatus.UpdateAvailable,
            },
        };

        var downloader = new FakeModArchiveDownloader(zipPath);
        var realBackupService = new ModBackupService(
            _appPathsOptions,
            new FileSystem(),
            NullLogger<ModBackupService>.Instance
        );
        var scannerService = new FakeModScannerService();
        scannerService.ScannedMods.Add(
            mod with
            {
                Local = mod.Local with
                {
                    LocalVersion = "2.0.0.0",
                    PairedComponentPath = Path.Combine(pluginsDir, "HybridMod", "HybridMod.dll"),
                },
            }
        );

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            realBackupService,
            scannerService,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        // 1. Dry-run verification on SPT 4.1 (SPT_Runtime)
        var dryRunResult = await service.InstallModUpdateAsync(mod, sptRuntime, new ModInstallOptions(DryRun: true));
        Assert.True(dryRunResult.Success);
        Assert.Equal(2, dryRunResult.ConfigNotices.Count);
        Assert.True(File.Exists(oldServerDataPath));
        Assert.True(File.Exists(looseClientDllPath));
        Assert.False(File.Exists(serverConfigPath + ".new"));
        Assert.False(File.Exists(clientCfgPath + ".new"));

        // 2. Full mutation update on SPT 4.1 (SPT_Runtime)
        var installResult = await service.InstallModUpdateAsync(mod, sptRuntime, new ModInstallOptions(DryRun: false));
        Assert.True(installResult.Success);
        Assert.False(installResult.RolledBack);
        Assert.False(installResult.AuthorUnbumpedVersionWarning);
        Assert.NotNull(installResult.BackupPath);

        Assert.Equal("server-v2.0.0", await File.ReadAllTextAsync(serverDllPath));
        Assert.False(File.Exists(oldServerDataPath));
        Assert.Equal("{\"ExistingKey\":1}", await File.ReadAllTextAsync(serverConfigPath));
        Assert.True(File.Exists(serverConfigPath + ".new"));

        var migratedClientDllPath = Path.Combine(pluginsDir, "HybridMod", "HybridMod.dll");
        Assert.True(File.Exists(migratedClientDllPath));
        Assert.Equal("client-v2.0.0-subfolder", await File.ReadAllTextAsync(migratedClientDllPath));
        Assert.False(File.Exists(looseClientDllPath));

        Assert.Equal("patcher-v2.0.0", await File.ReadAllTextAsync(modPatcherDllPath));
        Assert.False(File.Exists(oldPatcherHelperPath));
        Assert.Equal("core-prepatch", await File.ReadAllTextAsync(Path.Combine(patchersDir, "spt-prepatch.dll")));

        Assert.Equal("[General]\nEnabled = true\n", await File.ReadAllTextAsync(clientCfgPath));
        Assert.True(File.Exists(clientCfgPath + ".new"));
        Assert.False(File.Exists(Path.Combine(sptRuntime, "README.md")));
        Assert.False(File.Exists(Path.Combine(gameRoot, "README.md")));

        // 3. Full rollback restore on SPT 4.1 (SPT_Runtime)
        var backups = await realBackupService.GetBackupsAsync("777");
        Assert.Single(backups);
        var restoreResult = await realBackupService.RestoreBackupAsync(backups[0], sptRuntime);
        Assert.True(restoreResult.IsT0);

        Assert.Equal("server-v1.0.0", await File.ReadAllTextAsync(serverDllPath));
        Assert.True(File.Exists(oldServerDataPath));
        Assert.True(File.Exists(looseClientDllPath));
        Assert.Equal("client-v1.0.0-loose", await File.ReadAllTextAsync(looseClientDllPath));
        Assert.False(Directory.Exists(Path.Combine(pluginsDir, "HybridMod")));
        Assert.Equal("patcher-v1.0.0", await File.ReadAllTextAsync(modPatcherDllPath));
        Assert.True(File.Exists(oldPatcherHelperPath));
    }

    [Fact]
    public async Task InstallModUpdateAsync_CancelsMidInstall_RestoresBackupWhenDiskMutated()
    {
        var zipPath = CreateZipArchive(
            Path.Combine(_testRoot, "cancel-mod.zip"),
            new Dictionary<string, string>
            {
                ["user/mods/CancelMod/package.json"] = "{\"name\":\"CancelMod\",\"version\":\"2.0.0\"}",
            }
        );

        var modDir = Path.Combine(_sptDir, "user", "mods", "CancelMod");
        Directory.CreateDirectory(modDir);
        var pkgPath = Path.Combine(modDir, "package.json");
        await File.WriteAllTextAsync(pkgPath, "{\"name\":\"CancelMod\",\"version\":\"1.0.0\"}");

        var mod = CreateTestMod("CancelMod", "1.0.0", "2.0.0");
        var downloader = new FakeModArchiveDownloader(zipPath);
        var backupService = new FakeModBackupService(_fileSystem);
        var scannerService = new FakeModScannerService();

        using var cts = new CancellationTokenSource();
        scannerService.OnScanAllMods = _ =>
        {
            cts.Cancel();
            cts.Token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };

        var service = new ModInstallerService(
            downloader,
            new ArchiveLayoutAnalyzer(),
            backupService,
            scannerService,
            new FakeProcessRunner(),
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir })
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions { CreateBackup = true }, cts.Token)
        );

        Assert.Equal(1, backupService.CreateBackupCallCount);
        Assert.Equal(1, backupService.RestoreBackupCallCount);
    }

    [Fact]
    public async Task InstallModUpdateAsync_SevenZipArchive_TriesFallbackExtractorsAndReportsClearErrorWhenUnavailable()
    {
        var sevenZipFile = Path.Combine(_testRoot, "mod.7z");
        await File.WriteAllBytesAsync(sevenZipFile, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);

        var mod = CreateTestMod("SevenZipMod", "1.0.0", "2.0.0");
        var downloader = new FakeSevenZipArchiveDownloader(sevenZipFile);
        var backupService = new FakeModBackupService(_fileSystem);
        var scannerService = new FakeModScannerService();
        var trackingRunner = new TrackingNullProcessRunner();

        var service = new ModInstallerService(
            downloader,
            new ArchiveLayoutAnalyzer(),
            backupService,
            scannerService,
            trackingRunner,
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir })
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(DryRun: true));

        Assert.False(result.Success);
        Assert.True(trackingRunner.AttemptedFileNames.Count >= 2);
        Assert.Contains("bsdtar", trackingRunner.AttemptedFileNames);
        Assert.Contains("7z", trackingRunner.AttemptedFileNames);
    }

    [Fact]
    public async Task InstallModUpdateAsync_ReturnsFailureWithoutMutatingDiskWhenComponentFilterMatchesZeroFiles()
    {
        var serverDir = Path.Combine(_sptDir, "user", "mods", "OnlyServerMod");
        Directory.CreateDirectory(serverDir);
        var oldPkg = Path.Combine(serverDir, "package.json");
        await File.WriteAllTextAsync(oldPkg, "{\"version\":\"1.0.0\"}");

        var zipPath = CreateZipArchive(
            Path.Combine(_testRoot, "server-only.zip"),
            new Dictionary<string, string> { ["user/mods/OnlyServerMod/package.json"] = "{\"version\":\"2.0.0\"}" }
        );

        var mod = CreateTestMod("OnlyServerMod", "1.0.0", "2.0.0");
        var downloader = new FakeModArchiveDownloader(zipPath);
        var backupService = new FakeModBackupService(_fileSystem);
        var scannerService = new FakeModScannerService();

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scannerService,
            _processRunner,
            _appPathsOptions
        );

        var result = await service.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(ComponentFilter: "client", DryRun: false, CreateBackup: true)
        );

        Assert.False(result.Success);
        Assert.Equal(0, backupService.CreateBackupCallCount);
        Assert.True(File.Exists(oldPkg));
        Assert.Equal("{\"version\":\"1.0.0\"}", await File.ReadAllTextAsync(oldPkg));
    }

    [Fact]
    public async Task InstallModUpdateAsync_NormalizesBackslashZipEntriesAndSucceeds()
    {
        var zipPath = CreateZipArchive(
            Path.Combine(_testRoot, "backslash-entries.zip"),
            new Dictionary<string, string>
            {
                [@"user\mods\BackslashMod\package.json"] = "{\"name\":\"BackslashMod\",\"version\":\"2.0.0\"}",
            }
        );

        var mod = CreateTestMod("BackslashMod", "1.0.0", "2.0.0");
        var downloader = new FakeModArchiveDownloader(zipPath);
        var backupService = new FakeModBackupService(_fileSystem);
        var scannerService = new FakeModScannerService();
        scannerService.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "2.0.0" } });

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scannerService,
            _processRunner,
            _appPathsOptions
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(CreateBackup: false));

        Assert.True(result.Success);
        var expectedFile = Path.Combine(_sptDir, "user", "mods", "BackslashMod", "package.json");
        Assert.True(File.Exists(expectedFile));
    }

    #region Hand-crafted Test Fakes

    private sealed class FakeModArchiveDownloader(string? sourceArchiveToCopy = null, IFileSystem? fileSystem = null)
        : IModArchiveDownloader
    {
        private readonly IFileSystem _fs = fileSystem ?? new FileSystem();

        public Task<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>> DownloadArchiveAsync(
            string downloadUrl,
            string destinationDirectory,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrEmpty(sourceArchiveToCopy) || !_fs.FileExists(sourceArchiveToCopy))
            {
                return Task.FromResult<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>>(
                    new ApiError("Download archive not found.")
                );
            }

            var destFile = Path.Combine(destinationDirectory, Path.GetFileName(sourceArchiveToCopy));
            using (var src = _fs.OpenRead(sourceArchiveToCopy))
            using (var dst = _fs.Open(destFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }

            var archive = new DownloadedArchive(destFile, ArchiveFormat.Zip, _fs.GetFileLength(destFile));
            return Task.FromResult<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>>(
                archive
            );
        }
    }

    private sealed class FakeModBackupService(IFileSystem fileSystem) : IModBackupService
    {
        public int CreateBackupCallCount { get; private set; }
        public int RestoreBackupCallCount { get; private set; }
        public bool ShouldFailCreate { get; set; }

        public Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
            Mod mod,
            string sptPath,
            IReadOnlyList<string> relativePathsToBackup,
            CancellationToken cancellationToken = default
        )
        {
            CreateBackupCallCount++;
            if (ShouldFailCreate)
            {
                return Task.FromResult<OneOf<ModBackupEntry, BackupRestoreError>>(
                    new BackupRestoreError(mod.DisplayName, "Simulated backup failure")
                );
            }
            var entry = new ModBackupEntry(
                BackupZipPath: Path.Combine(Path.GetTempPath(), "fake_backup.zip"),
                ApiModId: mod.Api.ApiModId,
                ModName: mod.DisplayName,
                Version: mod.Local.LocalVersion,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                BackedUpRelativePaths: relativePathsToBackup
            );
            return Task.FromResult<OneOf<ModBackupEntry, BackupRestoreError>>(entry);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName = null,
            CancellationToken cancellationToken = default
        )
        {
            return GetBackupsAsync(modIdOrName, null, cancellationToken);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName,
            string? sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<ModBackupEntry>>([]);
        }

        public OneOf<Success, BackupRestoreError> RestoreBackupResult { get; set; } = new Success();

        public Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
            ModBackupEntry backup,
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            RestoreBackupCallCount++;
            return Task.FromResult(RestoreBackupResult);
        }

        public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
        {
            return ModBackupService.CollectModRelativePathsCore(mod, sptPath, fileSystem);
        }
    }

    private sealed class FakeModScannerService : IModScannerService
    {
        public List<Mod> ScannedMods { get; } = [];
        public Func<CancellationToken, Task>? OnScanAllMods { get; set; }

        public Task<List<Mod>> ScanServerModsAsync(string sptPath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ScannedMods.FindAll(m => m.Local.IsServerMod));
        }

        public Task<List<Mod>> ScanClientModsAsync(string sptPath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ScannedMods.FindAll(m => !m.Local.IsServerMod));
        }

        public async Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAllModsAsync(
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            if (OnScanAllMods is not null)
            {
                await OnScanAllMods(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var server = ScannedMods.FindAll(m => m.Local.IsServerMod);
            var client = ScannedMods.FindAll(m => !m.Local.IsServerMod);
            return (server, client);
        }

        public string? GetSptVersion(string sptPath)
        {
            return "3.9.0";
        }

        public Task<MisplacedModReport> DetectMisplacedModsAsync(
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(new MisplacedModReport([], []));
        }
    }

    private sealed class FakeProcessRunner : IProcessRunner
    {
        public Process? Start(ProcessStartInfo startInfo)
        {
            return null;
        }
    }

    private sealed class TrackingNullProcessRunner : IProcessRunner
    {
        public List<string> AttemptedFileNames { get; } = [];

        public Process? Start(ProcessStartInfo startInfo)
        {
            AttemptedFileNames.Add(startInfo.FileName);
            return null;
        }
    }

    private sealed class FakeSevenZipArchiveDownloader(string sourceArchiveToCopy) : IModArchiveDownloader
    {
        public Task<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>> DownloadArchiveAsync(
            string downloadUrl,
            string destinationDirectory,
            CancellationToken cancellationToken = default
        )
        {
            var destFile = Path.Combine(destinationDirectory, Path.GetFileName(sourceArchiveToCopy));
            File.Copy(sourceArchiveToCopy, destFile, overwrite: true);
            var archive = new DownloadedArchive(destFile, ArchiveFormat.SevenZip, new FileInfo(destFile).Length);
            return Task.FromResult<OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>>(
                archive
            );
        }
    }

    #endregion

    [Fact]
    public async Task InstallModUpdateAsync_failed_rollback_reports_accurate_error_message()
    {
        var mod = CreateTestMod("BrokenRollbackMod");
        var modDir = Path.Combine(_sptDir, "user", "mods", "BrokenRollbackMod");
        Directory.CreateDirectory(modDir);
        await File.WriteAllTextAsync(Path.Combine(modDir, "package.json"), "{\"version\":\"1.0.0\"}");

        var zipSource = Path.Combine(_testRoot, "broken-rollback.zip");
        CreateZipArchive(zipSource, new Dictionary<string, string> { ["package.json"] = "{\"version\":\"1.1.0\"}" });

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem)
        {
            RestoreBackupResult = new BackupRestoreError("BrokenRollbackMod", "disk full"),
        };
        var scanner = new FakeModScannerService(); // Empty -> post-install verification fails

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(CreateBackup: true));

        Assert.False(result.Success);
        Assert.False(result.RolledBack);
        Assert.NotNull(result.ErrorMessage);
        Assert.DoesNotContain("and was rolled back", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("rollback failed", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstallModUpdateAsync_loose_patcher_does_not_false_match_unrelated_sibling_patcher()
    {
        var patcherPath = Path.Combine(_sptDir, "BepInEx", "patchers", "TargetPatcher.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(patcherPath)!);
        await File.WriteAllTextAsync(patcherPath, "old-patcher");

        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.test.targetpatcher",
                FilePath = patcherPath,
                IsServerMod = false,
                LocalName = "TargetPatcher",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 456, ApiName = "TargetPatcher" },
            Update = new ModUpdateState
            {
                LatestVersion = "1.1.0",
                DownloadLink = "https://hub.sp-tarkov.com/files/download/patcher.zip",
                UpdateStatus = UpdateStatus.UpdateAvailable,
            },
        };

        var zipSource = Path.Combine(_testRoot, "patcher-update.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string> { ["BepInEx/patchers/TargetPatcher.dll"] = "new-patcher" }
        );

        var downloader = new FakeModArchiveDownloader(zipSource);
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();
        // Scanner ONLY sees an unrelated sibling DLL in BepInEx/patchers/
        scanner.ScannedMods.Add(
            new Mod
            {
                Local = new LocalModIdentity
                {
                    Guid = "com.other.siblingpatcher",
                    FilePath = Path.Combine(_sptDir, "BepInEx", "patchers", "OtherPatcher.dll"),
                    IsServerMod = false,
                    LocalName = "OtherPatcher",
                    LocalAuthor = "Other",
                    LocalVersion = "1.1.0",
                },
            }
        );

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(CreateBackup: false));

        Assert.False(result.Success);
        Assert.Contains("not detected", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstallModUpdateAsync_DryRun_ExtractsJsonAndIniConfigDiffKeys_UsingFakeFileSystem()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var virtualSpt = Path.Combine(Path.GetTempPath(), "virtual-spt-" + Guid.NewGuid().ToString("N"));
        var virtualAppData = Path.Combine(Path.GetTempPath(), "virtual-appdata-" + Guid.NewGuid().ToString("N"));
        var virtualArchive = Path.Combine(virtualAppData, "update.zip");

        fakeFs.CreateDirectory(Path.Combine(virtualSpt, "user", "mods", "MyMod"));
        fakeFs.CreateDirectory(Path.Combine(virtualSpt, "BepInEx", "config"));
        await fakeFs.WriteAllTextAsync(
            Path.Combine(virtualSpt, "user", "mods", "MyMod", "config.json"),
            """{"existingKey": 1}"""
        );
        await fakeFs.WriteAllTextAsync(
            Path.Combine(virtualSpt, "BepInEx", "config", "com.author.mymod.cfg"),
            "[General]\nExisting = 1\n"
        );

        using (var zipMs = new MemoryStream())
        {
            using (var zip = new ZipArchive(zipMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                var jsonEntry = zip.CreateEntry("user/mods/MyMod/config.json");
                using (var writer = new StreamWriter(jsonEntry.Open()))
                {
                    writer.Write("""{"existingKey": 1, "newJsonKey": true}""");
                }

                var iniEntry = zip.CreateEntry("BepInEx/config/com.author.mymod.cfg");
                using (var writer = new StreamWriter(iniEntry.Open()))
                {
                    writer.Write("[General]\nExisting = 1\nNewIniKey = 2\n");
                }
            }

            fakeFs.Files[virtualArchive] = zipMs.ToArray();
        }

        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.mymod",
                FilePath = Path.Combine(virtualSpt, "user", "mods", "MyMod", "package.json"),
                IsServerMod = true,
                LocalName = "MyMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 77, ApiName = "MyMod" },
            Update = new ModUpdateState
            {
                LatestVersion = "1.1.0",
                DownloadLink = "https://sp-mod.com/mod/download/77/mymod/1.1.0",
                UpdateStatus = UpdateStatus.UpdateAvailable,
            },
        };

        var service = new ModInstallerService(
            new FakeModArchiveDownloader(virtualArchive, fakeFs),
            new ArchiveLayoutAnalyzer(fileSystem: fakeFs),
            new FakeModBackupService(fakeFs),
            new FakeModScannerService(),
            new FakeProcessRunner(),
            Options.Create(new AppPaths { AppDataDirectory = virtualAppData }),
            NullLogger<ModInstallerService>.Instance,
            fileSystem: fakeFs
        );

        var result = await service.InstallModUpdateAsync(mod, virtualSpt, new ModInstallOptions(DryRun: true));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, result.ConfigNotices.Count);
        Assert.Contains(result.ConfigNotices, n => n.AddedKeysOrSections.Contains("newJsonKey"));
        Assert.Contains(result.ConfigNotices, n => n.AddedKeysOrSections.Contains("[General]/NewIniKey"));
    }

    [Fact]
    public async Task InstallModUpdateAsync_SevenZipWithDirectoryReparsePoint_RejectsTopDownWithoutTraversingTarget()
    {
        var sevenZipFile = Path.Combine(_testRoot, "reparse-mod.7z");
        await File.WriteAllBytesAsync(sevenZipFile, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);

        var externalTargetDir = Path.Combine(_testRoot, "ExternalSecretDir");
        Directory.CreateDirectory(externalTargetDir);
        var canaryFile = Path.Combine(externalTargetDir, "canary.txt");
        await File.WriteAllTextAsync(canaryFile, "do-not-touch");
        CreateDirectoryReparsePoint(Path.Combine(externalTargetDir, "infinite_cycle"), externalTargetDir);

        var extractorRunner = new SimulatingExtractorProcessRunner(destDir =>
        {
            var subDir = Path.Combine(destDir, "user", "mods", "EvilMod");
            Directory.CreateDirectory(subDir);
            CreateDirectoryReparsePoint(Path.Combine(subDir, "escaped_link"), externalTargetDir);
        });

        var mod = CreateTestMod("EvilMod", "1.0.0", "2.0.0", "https://sp-mod.com/files/evil.7z");
        var service = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            extractorRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(DryRun: true));

        try
        {
            Assert.False(result.Success);
            Assert.NotNull(result.ErrorMessage);
            Assert.Contains("Archive contains unsupported symbolic link", result.ErrorMessage);
            Assert.Contains("escaped_link", result.ErrorMessage);
            Assert.True(File.Exists(canaryFile));
            Assert.Equal("do-not-touch", await File.ReadAllTextAsync(canaryFile));
        }
        finally
        {
            var cyclePath = Path.Combine(externalTargetDir, "infinite_cycle");
            if (Directory.Exists(cyclePath))
            {
                Directory.Delete(cyclePath, recursive: false);
            }
        }
    }

    private static void CreateDirectoryReparsePoint(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var mklink = Process.Start(
                new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            )!;
            mklink.WaitForExit();
            if (mklink.ExitCode != 0)
            {
                throw new IOException($"mklink /J failed with exit code {mklink.ExitCode}");
            }

            return;
        }

        Directory.CreateSymbolicLink(linkPath, targetPath);
    }

    [Fact]
    public async Task InstallModUpdateAsync_FailureReturns_UseCompatibleVersionStringOverLatestVersion()
    {
        var baseMod = CreateTestMod("CompatFailMod", localVersion: "1.0.0", latestVersion: "3.0.0") with
        {
            Update = new ModUpdateState
            {
                LatestVersion = "3.0.0",
                CompatibleVersionString = "2.1.0",
                DownloadLink = null,
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
            },
        };

        var downloader = new FakeModArchiveDownloader();
        var backupService = new FakeModBackupService(_fileSystem);
        var scanner = new FakeModScannerService();

        var service = new ModInstallerService(
            downloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        // 1. Missing download link failure
        var noLinkResult = await service.InstallModUpdateAsync(baseMod, _sptDir, new ModInstallOptions());
        Assert.False(noLinkResult.Success);
        Assert.Equal("2.1.0", noLinkResult.NewVersion);

        // 2. Download failure
        var modWithLink = baseMod with
        {
            Update = baseMod.Update with { DownloadLink = "https://hub.sp-tarkov.com/dl/compat.zip" },
        };
        var failingDownloader = new FakeModArchiveDownloader(sourceArchiveToCopy: null);
        var downloadFailService = new ModInstallerService(
            failingDownloader,
            _layoutAnalyzer,
            backupService,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );
        var downloadFailResult = await downloadFailService.InstallModUpdateAsync(
            modWithLink,
            _sptDir,
            new ModInstallOptions()
        );
        Assert.False(downloadFailResult.Success);
        Assert.Equal("2.1.0", downloadFailResult.NewVersion);

        // 3. Backup failure
        var zipSource = Path.Combine(_testRoot, "compat_fail.zip");
        CreateZipArchive(
            zipSource,
            new Dictionary<string, string> { ["package.json"] = "{\"name\":\"CompatFailMod\",\"version\":\"2.1.0\"}" }
        );
        var failingBackup = new FakeModBackupService(_fileSystem) { ShouldFailCreate = true };
        var backupFailService = new ModInstallerService(
            new FakeModArchiveDownloader(zipSource),
            _layoutAnalyzer,
            failingBackup,
            scanner,
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );
        var backupFailResult = await backupFailService.InstallModUpdateAsync(
            modWithLink,
            _sptDir,
            new ModInstallOptions(CreateBackup: true)
        );
        Assert.False(backupFailResult.Success);
        Assert.Equal("2.1.0", backupFailResult.NewVersion);

        // 4. Verification failure (scanner finds nothing)
        var verifyFailService = new ModInstallerService(
            new FakeModArchiveDownloader(zipSource),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );
        var verifyFailResult = await verifyFailService.InstallModUpdateAsync(
            modWithLink,
            _sptDir,
            new ModInstallOptions(CreateBackup: false)
        );
        Assert.False(verifyFailResult.Success);
        Assert.Equal("2.1.0", verifyFailResult.NewVersion);
    }

    private sealed class SimulatingExtractorProcessRunner(Action<string> populateDestination) : IProcessRunner
    {
        public Process? Start(ProcessStartInfo startInfo)
        {
            var isListing =
                startInfo.ArgumentList.Count > 0
                && (
                    string.Equals(startInfo.ArgumentList[0], "-t", StringComparison.Ordinal)
                    || string.Equals(startInfo.ArgumentList[0], "-tvf", StringComparison.Ordinal)
                    || string.Equals(startInfo.ArgumentList[0], "l", StringComparison.Ordinal)
                );

            if (isListing)
            {
                var isSevenZipList = string.Equals(startInfo.ArgumentList[0], "l", StringComparison.Ordinal);
                return StartSimulatedOutputProcess(isSevenZipList ? "----------" : string.Empty, exitCode: 0);
            }

            var destDir = ExtractDestinationArgument(startInfo);
            populateDestination(destDir);

            return StartSimulatedOutputProcess(string.Empty, exitCode: 0);
        }

        private static string ExtractDestinationArgument(ProcessStartInfo startInfo)
        {
            for (var i = 0; i < startInfo.ArgumentList.Count; i++)
            {
                var token = startInfo.ArgumentList[i];
                if (string.Equals(token, "-C", StringComparison.Ordinal) && i + 1 < startInfo.ArgumentList.Count)
                {
                    return startInfo.ArgumentList[i + 1];
                }

                if (token.StartsWith("-o", StringComparison.Ordinal) && token.Length > 2)
                {
                    return token[2..];
                }
            }

            var arguments = startInfo.Arguments;
            const string tarMarker = "-C \"";
            var tarIdx = arguments.IndexOf(tarMarker, StringComparison.Ordinal);
            if (tarIdx >= 0)
            {
                var start = tarIdx + tarMarker.Length;
                var end = arguments.IndexOf('"', start);
                return arguments.Substring(start, end - start);
            }

            const string sevenZipMarker = "-o\"";
            var szIdx = arguments.IndexOf(sevenZipMarker, StringComparison.Ordinal);
            if (szIdx >= 0)
            {
                var start = szIdx + sevenZipMarker.Length;
                var end = arguments.IndexOf('"', start);
                return arguments.Substring(start, end - start);
            }

            throw new InvalidOperationException($"Could not parse destination directory from: {arguments}");
        }
    }

    [Fact]
    public async Task InstallModUpdateAsync_ZipWithPathTraversalOrUnixSymlink_RejectsBeforeExtractingAnyEntry()
    {
        var zipSlipArchive = Path.Combine(_testRoot, "zipslip_mod.zip");
        using (var fs = File.Create(zipSlipArchive))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var safeEntry = archive.CreateEntry("user/mods/SlipMod/package.json");
            using (var w = new StreamWriter(safeEntry.Open()))
            {
                await w.WriteAsync("{\"name\":\"SlipMod\",\"version\":\"2.0.0\"}");
            }

            var traversalEntry = archive.CreateEntry("../../escaped_payload.dll");
            using (var w = new StreamWriter(traversalEntry.Open()))
            {
                await w.WriteAsync("evil");
            }
        }

        var symlinkArchive = Path.Combine(_testRoot, "symlink_mod.zip");
        using (var fs = File.Create(symlinkArchive))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var symlinkEntry = archive.CreateEntry("user/mods/SymMod/link.dll");
            symlinkEntry.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
            using (var w = new StreamWriter(symlinkEntry.Open()))
            {
                await w.WriteAsync("/etc/passwd");
            }
        }

        var mod = CreateTestMod("SlipMod", "1.0.0", "2.0.0");
        var slipService = new ModInstallerService(
            new FakeModArchiveDownloader(zipSlipArchive),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var slipResult = await slipService.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(DryRun: true));
        Assert.False(slipResult.Success);
        Assert.Contains("Zip-Slip", slipResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(_testRoot, "escaped_payload.dll")));

        var symService = new ModInstallerService(
            new FakeModArchiveDownloader(symlinkArchive),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var symResult = await symService.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(DryRun: true));
        Assert.False(symResult.Success);
        Assert.Contains("symbolic link", symResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstallModUpdateAsync_ZipCapsAndCancellation_EnforceEntryByteLimitsAndRethrowCancellation()
    {
        var manyEntriesZip = Path.Combine(_testRoot, "many_entries.zip");
        CreateZipArchive(
            manyEntriesZip,
            new Dictionary<string, string>
            {
                ["user/mods/CapMod/package.json"] = "{\"name\":\"CapMod\",\"version\":\"2.0.0\"}",
                ["user/mods/CapMod/a.txt"] = "a",
                ["user/mods/CapMod/b.txt"] = "b",
                ["user/mods/CapMod/c.txt"] = "c",
            }
        );

        var mod = CreateTestMod("CapMod", "1.0.0", "2.0.0");
        var entryCappedService = new ModInstallerService(
            new FakeModArchiveDownloader(manyEntriesZip),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        )
        {
            MaxArchiveEntries = 2,
        };

        var entryCapRes = await entryCappedService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(entryCapRes.Success);
        Assert.Contains("entry", entryCapRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var largePayloadZip = Path.Combine(_testRoot, "large_payload.zip");
        CreateZipArchive(
            largePayloadZip,
            new Dictionary<string, string> { ["user/mods/CapMod/package.json"] = new string('x', 1024) }
        );

        var byteCappedService = new ModInstallerService(
            new FakeModArchiveDownloader(largePayloadZip),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            _processRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        )
        {
            MaxExtractedBytes = 256,
        };

        var byteCapRes = await byteCappedService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(byteCapRes.Success);
        Assert.Contains("size", byteCapRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            byteCappedService.InstallModUpdateAsync(
                mod,
                _sptDir,
                new ModInstallOptions(DryRun: true),
                canceledCts.Token
            )
        );
    }

    [Fact]
    public async Task InstallModUpdateAsync_SevenZipUsesArgumentListAndFailsGracefullyWhenExtractorTimesOut()
    {
        var sevenZipFile = Path.Combine(_testRoot, "spaced dir", "timed mod.7z");
        Directory.CreateDirectory(Path.GetDirectoryName(sevenZipFile)!);
        await File.WriteAllBytesAsync(sevenZipFile, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);

        var hangingRunner = new HangingArgumentListInspectingProcessRunner();
        var mod = CreateTestMod("TimedMod", "1.0.0", "2.0.0", "https://sp-mod.com/files/timed.7z");
        var service = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            hangingRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        )
        {
            ExternalExtractionTimeout = TimeSpan.FromMilliseconds(200),
        };

        var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(DryRun: true));

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("timed out", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(hangingRunner.UsedArgumentListWithEmptyRawArguments);
    }

    [Fact]
    public async Task InstallModUpdateAsync_LockedExistingModFile_FailsPreFlightWithoutDeletingSiblingsOrLeavingDuplicateDlls()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var virtualSpt = Path.Combine(Path.GetTempPath(), "cme_lock_preflight_" + Guid.NewGuid().ToString("N"));
        var pluginDir = Path.Combine(virtualSpt, "BepInEx", "plugins", "LockedPlugin");
        var oldLockedDll = Path.Combine(pluginDir, "LockedPlugin_v1.dll");
        var siblingAsset = Path.Combine(pluginDir, "helper.bundle");
        var newRenamedDll = Path.Combine(pluginDir, "LockedPlugin_v2.dll");

        fakeFs.CreateDirectory(pluginDir);
        fakeFs.Files[oldLockedDll] = System.Text.Encoding.UTF8.GetBytes("v1-locked-dll");
        fakeFs.Files[siblingAsset] = System.Text.Encoding.UTF8.GetBytes("sibling-must-survive");

        var zipPath = Path.Combine(_testRoot, "renamed_plugin_v2.zip");
        CreateZipArchive(
            zipPath,
            new Dictionary<string, string> { ["BepInEx/plugins/LockedPlugin/LockedPlugin_v2.dll"] = "v2-new-dll" }
        );
        fakeFs.CreateDirectory(_testRoot);
        fakeFs.Files[zipPath] = await File.ReadAllBytesAsync(zipPath);

        var lockFs = newInstallerLockFileSystem(fakeFs, [oldLockedDll]);
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.lockedplugin",
                FilePath = Path.Combine("BepInEx", "plugins", "LockedPlugin", "LockedPlugin_v1.dll"),
                IsServerMod = false,
                LocalName = "LockedPlugin",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 555, ApiName = "LockedPlugin" },
            Update = new ModUpdateState
            {
                LatestVersion = "2.0.0",
                DownloadLink = "https://sp-mod.com/mod/download/555/lockedplugin/2.0.0",
                UpdateStatus = UpdateStatus.UpdateAvailable,
            },
        };

        var analyzer = new ArchiveLayoutAnalyzer(NullLogger<ArchiveLayoutAnalyzer>.Instance, lockFs);
        var backupSvc = new FakeModBackupService(lockFs);
        var scanner = new FakeModScannerService();
        scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "2.0.0" } });
        var service = new ModInstallerService(
            new FakeInMemoryZipDownloader(lockFs, zipPath),
            analyzer,
            backupSvc,
            scanner,
            _processRunner,
            Options.Create(new AppPaths { AppDataDirectory = Path.Combine(virtualSpt, "_appdata") }),
            NullLogger<ModInstallerService>.Instance,
            fileSystem: lockFs
        );

        var result = await service.InstallModUpdateAsync(mod, virtualSpt, new ModInstallOptions(CreateBackup: true));

        Assert.False(result.Success);
        Assert.True(fakeFs.FileExists(oldLockedDll));
        Assert.True(fakeFs.FileExists(siblingAsset));
        Assert.False(fakeFs.FileExists(newRenamedDll));

        // Mid-cleanup TOCTOU lock: Open succeeds during pre-flight, DeleteFile throws IOException during directory cleanup
        lockFs.LockedPaths.Clear();
        lockFs.DeleteOnlyLockedPaths.Add(Path.GetFullPath(oldLockedDll));
        var midCleanupResult = await service.InstallModUpdateAsync(
            mod,
            virtualSpt,
            new ModInstallOptions(CreateBackup: true)
        );
        Assert.False(midCleanupResult.Success);
        Assert.True(midCleanupResult.RolledBack);
        Assert.False(fakeFs.FileExists(newRenamedDll));
    }

    private static InstallerExclusiveLockFileSystem newInstallerLockFileSystem(
        CheckModsExtended.Tests.Fixtures.FakeFileSystem inner,
        IEnumerable<string> lockedPaths
    )
    {
        var wrapper = new InstallerExclusiveLockFileSystem(inner);
        foreach (var p in lockedPaths)
        {
            wrapper.LockedPaths.Add(Path.GetFullPath(p));
        }
        return wrapper;
    }

    private sealed class FakeInMemoryZipDownloader(IFileSystem fs, string sourceZip) : IModArchiveDownloader
    {
        public Task<OneOf.OneOf<
            DownloadedArchive,
            UnsupportedDownloadHost,
            CorruptArchive,
            ApiError
        >> DownloadArchiveAsync(
            string downloadUrl,
            string destinationDirectory,
            CancellationToken cancellationToken = default
        )
        {
            fs.CreateDirectory(destinationDirectory);
            var dest = Path.Combine(destinationDirectory, "staged.zip");
            using (var src = fs.OpenRead(sourceZip))
            using (var dst = fs.Open(dest, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }
            return Task.FromResult<OneOf.OneOf<DownloadedArchive, UnsupportedDownloadHost, CorruptArchive, ApiError>>(
                new DownloadedArchive(dest, ArchiveFormat.Zip, fs.GetFileLength(dest))
            );
        }
    }

    private sealed class InstallerExclusiveLockFileSystem(CheckModsExtended.Tests.Fixtures.FakeFileSystem inner)
        : IFileSystem
    {
        public HashSet<string> LockedPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> DeleteOnlyLockedPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool FileExists(string path)
        {
            return inner.FileExists(path);
        }

        public Stream OpenRead(string path)
        {
            return inner.OpenRead(path);
        }

        public Stream Open(string path, FileMode mode, FileAccess access, FileShare share)
        {
            if (share == FileShare.None && LockedPaths.Contains(Path.GetFullPath(path)))
            {
                throw new IOException($"File '{path}' is locked by another process.");
            }
            return inner.Open(path, mode, access, share);
        }

        public void DeleteFile(string path)
        {
            var full = Path.GetFullPath(path);
            if (LockedPaths.Contains(full) || DeleteOnlyLockedPaths.Contains(full))
            {
                throw new IOException($"File '{path}' is locked by another process.");
            }
            inner.DeleteFile(path);
        }

        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
        {
            return inner.ReadAllTextAsync(path, cancellationToken);
        }

        public Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default)
        {
            return inner.WriteAllTextAsync(path, contents, cancellationToken);
        }

        public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
        {
            inner.MoveFile(sourceFileName, destFileName, overwrite);
        }

        public void CreateDirectory(string path)
        {
            inner.CreateDirectory(path);
        }

        public bool DirectoryExists(string path)
        {
            return inner.DirectoryExists(path);
        }

        public void DeleteDirectory(string path, bool recursive)
        {
            inner.DeleteDirectory(path, recursive);
        }

        public string[] GetDirectories(string path)
        {
            return inner.GetDirectories(path);
        }

        public string[] GetFiles(string path, string searchPattern, SearchOption searchOption)
        {
            return inner.GetFiles(path, searchPattern, searchOption);
        }

        public string GetCurrentDirectory()
        {
            return inner.GetCurrentDirectory();
        }

        public string? GetFileVersion(string path)
        {
            return inner.GetFileVersion(path);
        }

        public long GetFileLength(string path)
        {
            return inner.GetFileLength(path);
        }

        public bool IsDirectoryReparsePoint(string path)
        {
            return inner.IsDirectoryReparsePoint(path);
        }
    }

    private sealed class HangingArgumentListInspectingProcessRunner : IProcessRunner
    {
        public bool UsedArgumentListWithEmptyRawArguments { get; private set; }

        public Process? Start(ProcessStartInfo startInfo)
        {
            UsedArgumentListWithEmptyRawArguments =
                string.IsNullOrEmpty(startInfo.Arguments) && startInfo.ArgumentList.Count >= 4;

            var sleepInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo
                {
                    FileName = "powershell",
                    Arguments = "-NoProfile -Command \"Start-Sleep -Seconds 2\"",
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
                : new ProcessStartInfo
                {
                    FileName = "sleep",
                    Arguments = "2",
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

            return Process.Start(sleepInfo);
        }
    }

    private static Process? StartSimulatedOutputProcess(string stdoutText, int exitCode, string stderrText = "")
    {
        var tempOutFile = Path.Combine(Path.GetTempPath(), "cme_proc_out_" + Guid.NewGuid().ToString("N") + ".txt");
        var tempErrFile = Path.Combine(Path.GetTempPath(), "cme_proc_err_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(tempOutFile, stdoutText);
        File.WriteAllText(tempErrFile, stderrText);

        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments =
                    $"/c type \"{tempOutFile}\" & type \"{tempErrFile}\" 1>&2 & del /q \"{tempOutFile}\" \"{tempErrFile}\" & exit /b {exitCode}",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }
            : new ProcessStartInfo
            {
                FileName = "/bin/sh",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

        if (!OperatingSystem.IsWindows())
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(
                $"cat \"{tempOutFile}\"; cat \"{tempErrFile}\" >&2; rm -f \"{tempOutFile}\" \"{tempErrFile}\"; exit {exitCode}"
            );
        }

        return Process.Start(psi);
    }

    [Fact]
    public async Task InstallModUpdateAsync_ModDirectoryWithSubdirectoryJunction_UnlinksJunctionWithoutDeletingExternalTargetFiles()
    {
        var mod = CreateTestMod("JunctionCleanupMod", "1.0.0", "1.1.0");
        var modDir = Path.Combine(_sptDir, "user", "mods", "JunctionCleanupMod");
        Directory.CreateDirectory(modDir);
        await File.WriteAllTextAsync(
            Path.Combine(modDir, "package.json"),
            "{\"name\":\"JunctionCleanupMod\",\"version\":\"1.0.0\"}"
        );
        var configPath = Path.Combine(modDir, "config.json");
        await File.WriteAllTextAsync(configPath, "{\"KeepConfig\":true}");

        var externalDir = Path.Combine(_testRoot, "ExternalProtectedFolder");
        Directory.CreateDirectory(externalDir);
        var externalCanary = Path.Combine(externalDir, "secret.txt");
        await File.WriteAllTextAsync(externalCanary, "do-not-delete");
        var cycleLink = Path.Combine(externalDir, "self_cycle");
        var modJunction = Path.Combine(modDir, "linked_external");

        CreateDirectoryReparsePoint(cycleLink, externalDir);
        CreateDirectoryReparsePoint(modJunction, externalDir);

        try
        {
            var zipSource = Path.Combine(_testRoot, "junction_mod_update.zip");
            CreateZipArchive(
                zipSource,
                new Dictionary<string, string>
                {
                    ["package.json"] = "{\"name\":\"JunctionCleanupMod\",\"version\":\"1.1.0\"}",
                    ["new_script.js"] = "console.log('updated');",
                }
            );

            var backupService = new FakeModBackupService(_fileSystem);
            var scanner = new FakeModScannerService();
            scanner.ScannedMods.Add(mod with { Local = mod.Local with { LocalVersion = "1.1.0" } });

            var service = new ModInstallerService(
                new FakeModArchiveDownloader(zipSource),
                _layoutAnalyzer,
                backupService,
                scanner,
                _processRunner,
                _appPathsOptions,
                NullLogger<ModInstallerService>.Instance
            );

            var result = await service.InstallModUpdateAsync(mod, _sptDir, new ModInstallOptions(CreateBackup: true));

            Assert.True(result.Success, result.ErrorMessage);
            Assert.False(Directory.Exists(modJunction));
            Assert.True(File.Exists(Path.Combine(modDir, "new_script.js")));
            Assert.True(File.Exists(configPath));
            Assert.True(File.Exists(externalCanary));
            Assert.Equal("do-not-delete", await File.ReadAllTextAsync(externalCanary));
        }
        finally
        {
            if (Directory.Exists(modJunction))
            {
                Directory.Delete(modJunction, recursive: false);
            }

            if (Directory.Exists(cycleLink))
            {
                Directory.Delete(cycleLink, recursive: false);
            }
        }
    }

    [Fact]
    public async Task InstallModUpdateAsync_SevenZipPreValidation_RejectsUnsafeArchivesBeforeExtractionAndPassesDoubleDashTo7z()
    {
        var sevenZipFile = Path.Combine(_testRoot, "-dash-prefixed.7z");
        await File.WriteAllBytesAsync(sevenZipFile, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);
        var mod = CreateTestMod("PreValMod", "1.0.0", "2.0.0", "https://sp-mod.com/files/preval.7z");

        // 1. Path traversal in 7z l -slt is rejected before extraction runs
        var traversal7zOutput = """
            Listing archive: test.7z
            --
            Path = C:\Temp\-dash-prefixed.7z
            Type = 7z
            ----------
            Path = user\mods\PreValMod\package.json
            Size = 32
            Attributes = A

            Path = ..\..\escaped.dll
            Size = 16
            Attributes = A

            """;
        var traversalRunner = new ScriptedSevenZipOnlyProcessRunner(traversal7zOutput);
        var traversalService = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            traversalRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var traversalResult = await traversalService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(traversalResult.Success);
        Assert.Contains("Zip-Slip", traversalResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(traversalRunner.ExtractionInvoked);
        Assert.True(traversalRunner.ListingPassedDoubleDashBeforeArchive);

        // 2. Symlink in tar -t -v -f is rejected before extraction runs
        var symlinkTarOutput =
            "drwxr-xr-x  0 0      0           0 Dec 19 17:32 user/mods/PreValMod/\n"
            + "lrwxr-xr-x  0 0      0           0 Dec 19 17:32 user/mods/PreValMod/evil_link -> /etc/passwd\n";
        var symlinkTarRunner = new ScriptedTarProcessRunner(symlinkTarOutput);
        var symlinkService = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            symlinkTarRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var symlinkResult = await symlinkService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(symlinkResult.Success);
        Assert.Contains("symbolic link", symlinkResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(symlinkTarRunner.ExtractionInvoked);

        // 3. Entry-count and uncompressed-byte caps reject before extraction runs
        var oversized7zOutput = """
            ----------
            Path = user\mods\PreValMod\a.bin
            Size = 600
            Attributes = A

            Path = user\mods\PreValMod\b.bin
            Size = 600
            Attributes = A

            """;
        var byteCapRunner = new ScriptedSevenZipOnlyProcessRunner(oversized7zOutput);
        var byteCapService = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            byteCapRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        )
        {
            MaxExtractedBytes = 1000,
        };

        var byteCapResult = await byteCapService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(byteCapResult.Success);
        Assert.Contains("size", byteCapResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(byteCapRunner.ExtractionInvoked);

        var entryCapRunner = new ScriptedSevenZipOnlyProcessRunner(oversized7zOutput);
        var entryCapService = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            entryCapRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        )
        {
            MaxArchiveEntries = 1,
        };

        var entryCapResult = await entryCapService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(entryCapResult.Success);
        Assert.Contains("entry count", entryCapResult.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(entryCapRunner.ExtractionInvoked);

        // 4. Valid 7z listing proceeds to extraction with '--' before archivePath and caps large stderr on extraction error
        var valid7zListing = """
            ----------
            Path = user\mods\PreValMod\package.json
            Size = 48
            Attributes = A

            """;
        var hugeStderr = new string('E', 12_000);
        var validListFailExtractRunner = new ScriptedSevenZipOnlyProcessRunner(
            valid7zListing,
            extractExitCode: 2,
            extractStderr: hugeStderr
        );
        var extractFailService = new ModInstallerService(
            new FakeSevenZipArchiveDownloader(sevenZipFile),
            _layoutAnalyzer,
            new FakeModBackupService(_fileSystem),
            new FakeModScannerService(),
            validListFailExtractRunner,
            _appPathsOptions,
            NullLogger<ModInstallerService>.Instance
        );

        var extractFailResult = await extractFailService.InstallModUpdateAsync(
            mod,
            _sptDir,
            new ModInstallOptions(DryRun: true)
        );
        Assert.False(extractFailResult.Success);
        Assert.True(validListFailExtractRunner.ExtractionInvoked);
        Assert.True(validListFailExtractRunner.ExtractionPassedDoubleDashBeforeArchive);
        Assert.NotNull(extractFailResult.ErrorMessage);
        Assert.Contains("[truncated]", extractFailResult.ErrorMessage, StringComparison.Ordinal);
        Assert.True(extractFailResult.ErrorMessage.Length < 9500);
    }

    private sealed class ScriptedSevenZipOnlyProcessRunner(
        string listStdout,
        int extractExitCode = 0,
        string extractStderr = ""
    ) : IProcessRunner
    {
        public bool ExtractionInvoked { get; private set; }
        public bool ListingPassedDoubleDashBeforeArchive { get; private set; }
        public bool ExtractionPassedDoubleDashBeforeArchive { get; private set; }

        public Process? Start(ProcessStartInfo startInfo)
        {
            if (
                !string.Equals(startInfo.FileName, "7z", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(startInfo.FileName, "7zz", StringComparison.OrdinalIgnoreCase)
            )
            {
                return null;
            }

            var args = startInfo.ArgumentList;
            if (args.Count > 0 && string.Equals(args[0], "l", StringComparison.Ordinal))
            {
                ListingPassedDoubleDashBeforeArchive =
                    args.Count >= 3 && string.Equals(args[^2], "--", StringComparison.Ordinal);
                return StartSimulatedOutputProcess(listStdout, exitCode: 0);
            }

            ExtractionInvoked = true;
            ExtractionPassedDoubleDashBeforeArchive =
                args.Count >= 3 && string.Equals(args[^2], "--", StringComparison.Ordinal);
            return StartSimulatedOutputProcess(string.Empty, extractExitCode, extractStderr);
        }
    }

    private sealed class ScriptedTarProcessRunner(string listStdout) : IProcessRunner
    {
        public bool ExtractionInvoked { get; private set; }

        public Process? Start(ProcessStartInfo startInfo)
        {
            if (
                !string.Equals(startInfo.FileName, "tar", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(startInfo.FileName, "bsdtar", StringComparison.OrdinalIgnoreCase)
            )
            {
                return null;
            }

            var args = startInfo.ArgumentList;
            if (args.Count > 0 && string.Equals(args[0], "-t", StringComparison.Ordinal))
            {
                return StartSimulatedOutputProcess(listStdout, exitCode: 0);
            }

            ExtractionInvoked = true;
            return StartSimulatedOutputProcess(string.Empty, exitCode: 0);
        }
    }
}
