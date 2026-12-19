using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModBackupServiceTests : IDisposable
{
    private readonly string _testRoot;
    private readonly string _appDataDirectory;
    private readonly string _sptDirectory;
    private readonly IFileSystem _fileSystem;
    private readonly IOptions<AppPaths> _appPathsOptions;

    public ModBackupServiceTests()
    {
        _testRoot = Path.Combine(Path.GetTempPath(), "ModBackupServiceTests_" + Guid.NewGuid().ToString("N"));
        _appDataDirectory = Path.Combine(_testRoot, "AppData");
        _sptDirectory = Path.Combine(_testRoot, "SPT");

        Directory.CreateDirectory(_appDataDirectory);
        Directory.CreateDirectory(_sptDirectory);

        _fileSystem = new FileSystem();
        _appPathsOptions = Options.Create(new AppPaths { AppDataDirectory = _appDataDirectory });
    }

    public void Dispose()
    {
        if (Directory.Exists(_testRoot))
        {
            try
            {
                Directory.Delete(_testRoot, true);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private ModBackupService CreateService()
    {
        return new ModBackupService(_appPathsOptions, _fileSystem, NullLogger<ModBackupService>.Instance);
    }

    private static Mod CreateTestMod(string name = "TestMod", string version = "1.0.0", int? apiId = 42)
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-guid-" + name,
                FilePath = $"user\\mods\\{name}\\package.json",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = version,
            },
            Api = new ForgeApiMetadata { ApiModId = apiId, ApiName = name },
        };
    }

    [Fact]
    public async Task CreateBackupAsync_CreatesZipWithFilesAndManifest_ReturnsModBackupEntry()
    {
        var service = CreateService();
        var mod = CreateTestMod("SimpleMod", "1.2.0", 101);

        var modRelDir = Path.Combine("user", "mods", "SimpleMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);

        var relFile1 = Path.Combine(modRelDir, "package.json");
        var relFile2 = Path.Combine(modRelDir, "mod.js");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFile1), "{\"name\":\"SimpleMod\"}");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFile2), "console.log('mod');");

        var result = await service.CreateBackupAsync(mod, _sptDirectory, [relFile1, relFile2]);

        Assert.True(result.IsT0);
        var backup = result.AsT0;
        Assert.Equal("SimpleMod", backup.ModName);
        Assert.Equal("1.2.0", backup.Version);
        Assert.Equal(101, backup.ApiModId);
        Assert.True(File.Exists(backup.BackupZipPath));
        Assert.Equal(2, backup.BackedUpRelativePaths.Count);

        using var zip = ZipFile.OpenRead(backup.BackupZipPath);
        Assert.NotNull(zip.GetEntry("backup-manifest.json"));
        Assert.NotNull(zip.GetEntry(relFile1.Replace('\\', '/')));
        Assert.NotNull(zip.GetEntry(relFile2.Replace('\\', '/')));
    }

    [Fact]
    public async Task CreateBackupAsync_PrunesOlderBackups_BeyondThree()
    {
        var service = CreateService();
        var mod = CreateTestMod("PrunableMod", "1.0.0", 202);

        var modRelDir = Path.Combine("user", "mods", "PrunableMod");
        Directory.CreateDirectory(Path.Combine(_sptDirectory, modRelDir));
        var relFile = Path.Combine(modRelDir, "mod.js");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFile), "content");

        // Create 4 successive backups
        for (var i = 1; i <= 4; i++)
        {
            var updateMod = CreateTestMod("PrunableMod", $"1.0.{i}", 202);
            var result = await service.CreateBackupAsync(updateMod, _sptDirectory, [relFile]);
            Assert.True(result.IsT0);
            await Task.Delay(50); // Ensure distinct timestamps
        }

        var backups = await service.GetBackupsAsync("PrunableMod");
        Assert.Equal(3, backups.Count);

        var backupsDir = Path.Combine(_appDataDirectory, "backups");
        var zipFiles = Directory.GetFiles(backupsDir, "*.zip");
        Assert.Equal(3, zipFiles.Length);
    }

    [Fact]
    public async Task GetBackupsAsync_FiltersByModNameOrId_AndReturnsOrderedNewestFirst()
    {
        var service = CreateService();
        var modA = CreateTestMod("AlphaMod", "1.0.0", 301);
        var modB = CreateTestMod("BetaMod", "2.0.0", 302);

        var modRelDirA = Path.Combine("user", "mods", "AlphaMod");
        Directory.CreateDirectory(Path.Combine(_sptDirectory, modRelDirA));
        var relFileA = Path.Combine(modRelDirA, "package.json");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFileA), "{}");

        var modRelDirB = Path.Combine("user", "mods", "BetaMod");
        Directory.CreateDirectory(Path.Combine(_sptDirectory, modRelDirB));
        var relFileB = Path.Combine(modRelDirB, "package.json");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFileB), "{}");

        var resultA1 = await service.CreateBackupAsync(modA, _sptDirectory, [relFileA]);
        await Task.Delay(50);
        var resultB = await service.CreateBackupAsync(modB, _sptDirectory, [relFileB]);
        await Task.Delay(50);
        var resultA2 = await service.CreateBackupAsync(modA, _sptDirectory, [relFileA]);

        // Filter by mod name
        var alphaBackups = await service.GetBackupsAsync("AlphaMod");
        Assert.Equal(2, alphaBackups.Count);
        Assert.True(alphaBackups[0].CreatedAtUtc >= alphaBackups[1].CreatedAtUtc);

        // Filter by API mod ID
        var betaBackups = await service.GetBackupsAsync("302");
        Assert.Single(betaBackups);
        Assert.Equal("BetaMod", betaBackups[0].ModName);

        // Unfiltered
        var allBackups = await service.GetBackupsAsync();
        Assert.Equal(3, allBackups.Count);
        Assert.True(allBackups[0].CreatedAtUtc >= allBackups[1].CreatedAtUtc);
    }

    [Fact]
    public async Task RestoreBackupAsync_RestoresAllFilesToSptPath_OnSuccess()
    {
        var service = CreateService();
        var mod = CreateTestMod("RestoreMod", "1.0.0", 401);

        var modRelDir = Path.Combine("user", "mods", "RestoreMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);

        var relFile1 = Path.Combine(modRelDir, "config.json");
        var relFile2 = Path.Combine(modRelDir, "sub", "data.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_sptDirectory, relFile2))!);

        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFile1), "{\"setting\": true}");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relFile2), "hello world");

        var backupResult = await service.CreateBackupAsync(mod, _sptDirectory, [relFile1, relFile2]);
        Assert.True(backupResult.IsT0);
        var backup = backupResult.AsT0;

        // Delete the original files
        File.Delete(Path.Combine(_sptDirectory, relFile1));
        File.Delete(Path.Combine(_sptDirectory, relFile2));
        Assert.False(File.Exists(Path.Combine(_sptDirectory, relFile1)));
        Assert.False(File.Exists(Path.Combine(_sptDirectory, relFile2)));

        // Restore
        var restoreResult = await service.RestoreBackupAsync(backup, _sptDirectory);

        Assert.True(restoreResult.IsT0);
        Assert.True(File.Exists(Path.Combine(_sptDirectory, relFile1)));
        Assert.True(File.Exists(Path.Combine(_sptDirectory, relFile2)));
        Assert.Equal("{\"setting\": true}", await File.ReadAllTextAsync(Path.Combine(_sptDirectory, relFile1)));
        Assert.Equal("hello world", await File.ReadAllTextAsync(Path.Combine(_sptDirectory, relFile2)));
    }

    [Fact]
    public async Task RestoreBackupAsync_MissingBackupFile_ReturnsBackupRestoreError()
    {
        var service = CreateService();
        var missingBackup = new ModBackupEntry(
            Path.Combine(_appDataDirectory, "backups", "nonexistent.zip"),
            500,
            "GhostMod",
            "1.0.0",
            DateTimeOffset.UtcNow,
            []
        );

        var result = await service.RestoreBackupAsync(missingBackup, _sptDirectory);

        Assert.True(result.IsT1);
        Assert.Equal("GhostMod", result.AsT1.ModName);
        Assert.Contains("not found", result.AsT1.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RestoreBackupAsync_ZipSlipAttempt_ReturnsBackupRestoreError()
    {
        var service = CreateService();
        var zipPath = Path.Combine(_appDataDirectory, "backups", "zipslip.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);

        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var maliciousEntry = zip.CreateEntry("../../../evil.dll");
            using var writer = new StreamWriter(maliciousEntry.Open());
            writer.Write("evil payload");
        }

        var backup = new ModBackupEntry(zipPath, 600, "EvilMod", "1.0.0", DateTimeOffset.UtcNow, ["../../../evil.dll"]);

        var result = await service.RestoreBackupAsync(backup, _sptDirectory);

        Assert.True(result.IsT1);
        Assert.Equal("EvilMod", result.AsT1.ModName);
        Assert.Contains("Zip slip", result.AsT1.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateBackupAsync_CancellationRequested_RethrowsOperationCanceledException()
    {
        var service = CreateService();
        var mod = CreateTestMod("CancelMod", "1.0.0", 700);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await service.CreateBackupAsync(mod, _sptDirectory, [], cts.Token);
        });
    }

    [Fact]
    public async Task PruneOlderBackups_WithNumericModName_DoesNotPruneUnrelatedModWithMatchingId()
    {
        var service = CreateService();
        var numericMod = CreateTestMod("999", "1.0.0", apiId: null);
        var unrelatedMod = CreateTestMod("UnrelatedMod", "1.0.0", apiId: 999);

        var numRelDir = Path.Combine("user", "mods", "999");
        Directory.CreateDirectory(Path.Combine(_sptDirectory, numRelDir));
        var numFile = Path.Combine(numRelDir, "package.json");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, numFile), "{}");

        var unrelRelDir = Path.Combine("user", "mods", "UnrelatedMod");
        Directory.CreateDirectory(Path.Combine(_sptDirectory, unrelRelDir));
        var unrelFile = Path.Combine(unrelRelDir, "package.json");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, unrelFile), "{}");

        // Create 1 backup for UnrelatedMod with apiModId 999
        var unrelResult = await service.CreateBackupAsync(unrelatedMod, _sptDirectory, [unrelFile]);
        Assert.True(unrelResult.IsT0);

        // Create 4 backups for numericMod named "999" (without apiModId)
        for (var i = 1; i <= 4; i++)
        {
            var updateMod = CreateTestMod("999", $"1.0.{i}", apiId: null);
            var res = await service.CreateBackupAsync(updateMod, _sptDirectory, [numFile]);
            Assert.True(res.IsT0);
            await Task.Delay(50);
        }

        // UnrelatedMod backup must NOT have been pruned
        var unrelBackups = await service.GetBackupsAsync("UnrelatedMod");
        Assert.Single(unrelBackups);
        Assert.Equal("UnrelatedMod", unrelBackups[0].ModName);
        Assert.True(File.Exists(unrelBackups[0].BackupZipPath));
    }

    [Fact]
    public async Task RestoreBackupAsync_RemovesNewlyAddedNonConfigFiles_PreservesConfigs()
    {
        var service = CreateService();
        var mod = CreateTestMod("RollbackCleanupMod", "1.0.0", 888);

        var modRelDir = Path.Combine("user", "mods", "RollbackCleanupMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        var configDir = Path.Combine(absModDir, "config");
        Directory.CreateDirectory(configDir);

        var relPackage = Path.Combine(modRelDir, "package.json");
        var relModJs = Path.Combine(modRelDir, "mod.js");
        var relConfig = Path.Combine(modRelDir, "config", "config.json");

        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relPackage), "{\"name\":\"RollbackCleanupMod\"}");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relModJs), "console.log('v1.0');");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relConfig), "{\"setting\":1}");

        var backupResult = await service.CreateBackupAsync(mod, _sptDirectory, [relPackage, relModJs, relConfig]);
        Assert.True(backupResult.IsT0);
        var backup = backupResult.AsT0;

        // Simulate update: add a new non-config file and modify config
        var relNewFeature = Path.Combine(modRelDir, "new_feature.js");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relNewFeature), "console.log('v1.1 feature');");
        await File.WriteAllTextAsync(Path.Combine(_sptDirectory, relConfig), "{\"setting\":2}");

        // Restore backup
        var restoreResult = await service.RestoreBackupAsync(backup, _sptDirectory);
        Assert.True(restoreResult.IsT0);

        // Verify newly added non-config file was removed
        Assert.False(File.Exists(Path.Combine(_sptDirectory, relNewFeature)));

        // Verify original files are restored
        Assert.True(File.Exists(Path.Combine(_sptDirectory, relPackage)));
        Assert.True(File.Exists(Path.Combine(_sptDirectory, relModJs)));
        Assert.True(File.Exists(Path.Combine(_sptDirectory, relConfig)));
    }

    [Fact]
    public async Task RestoreBackupAsync_SplitSpt4Installation_RestoresClientFilesInParentBepInExAndCleansNewFiles()
    {
        var service = CreateService();
        var mod = CreateTestMod("MergeConsumables", "1.5.4", 1657);

        var nestedSptDir = Path.Combine(_sptDirectory, "SPT");
        var serverModDir = Path.Combine(nestedSptDir, "user", "mods", "MergeConsumablesServer");
        var clientPluginDir = Path.Combine(_sptDirectory, "BepInEx", "plugins", "MergeConsumables");

        Directory.CreateDirectory(serverModDir);
        Directory.CreateDirectory(clientPluginDir);

        var serverDll = Path.Combine(serverModDir, "MergeConsumablesServer.dll");
        var clientDll = Path.Combine(clientPluginDir, "MergeConsumables.dll");

        await File.WriteAllTextAsync(serverDll, "server-v1.5.4");
        await File.WriteAllTextAsync(clientDll, "client-v1.5.4");

        var relServerDll = Path.GetRelativePath(nestedSptDir, serverDll);
        var relClientDll = Path.GetRelativePath(nestedSptDir, clientDll);

        var backupResult = await service.CreateBackupAsync(mod, nestedSptDir, [relServerDll, relClientDll]);
        Assert.True(backupResult.IsT0);
        var backup = backupResult.AsT0;

        // Simulate update to 1.5.5 plus a newly added file in the client subfolder
        await File.WriteAllTextAsync(serverDll, "server-v1.5.5");
        await File.WriteAllTextAsync(clientDll, "client-v1.5.5");
        var extraClientFile = Path.Combine(clientPluginDir, "extra_v155.dll");
        await File.WriteAllTextAsync(extraClientFile, "extra");

        var restoreResult = await service.RestoreBackupAsync(backup, nestedSptDir);
        Assert.True(restoreResult.IsT0);

        Assert.Equal("server-v1.5.4", await File.ReadAllTextAsync(serverDll));
        Assert.Equal("client-v1.5.4", await File.ReadAllTextAsync(clientDll));
        Assert.False(File.Exists(extraClientFile));
    }

    [Fact]
    public async Task RestoreBackupAsync_SplitSpt41RuntimeInstallation_RestoresClientFilesInParentBepInExAndCleansNewFiles()
    {
        var service = CreateService();
        var mod = CreateTestMod("RuntimeMod", "1.0.0", 2001);

        var nestedRuntimeDir = Path.Combine(_sptDirectory, "SPT_Runtime");
        var serverModDir = Path.Combine(nestedRuntimeDir, "user", "mods", "RuntimeModServer");
        var clientPluginDir = Path.Combine(_sptDirectory, "BepInEx", "plugins", "RuntimeModClient");

        Directory.CreateDirectory(serverModDir);
        Directory.CreateDirectory(clientPluginDir);

        var serverDll = Path.Combine(serverModDir, "RuntimeModServer.dll");
        var clientDll = Path.Combine(clientPluginDir, "RuntimeModClient.dll");

        await File.WriteAllTextAsync(serverDll, "server-v1.0.0");
        await File.WriteAllTextAsync(clientDll, "client-v1.0.0");

        var relServerDll = Path.GetRelativePath(nestedRuntimeDir, serverDll);
        var relClientDll = Path.GetRelativePath(nestedRuntimeDir, clientDll);

        var backupResult = await service.CreateBackupAsync(mod, nestedRuntimeDir, [relServerDll, relClientDll]);
        Assert.True(backupResult.IsT0);
        var backup = backupResult.AsT0;

        // Simulate update to 1.1.0 and a newly added file
        await File.WriteAllTextAsync(serverDll, "server-v1.1.0");
        await File.WriteAllTextAsync(clientDll, "client-v1.1.0");
        var extraClientFile = Path.Combine(clientPluginDir, "new_extra.dll");
        await File.WriteAllTextAsync(extraClientFile, "extra");

        var restoreResult = await service.RestoreBackupAsync(backup, nestedRuntimeDir);
        Assert.True(restoreResult.IsT0);

        Assert.Equal("server-v1.0.0", await File.ReadAllTextAsync(serverDll));
        Assert.Equal("client-v1.0.0", await File.ReadAllTextAsync(clientDll));
        Assert.False(File.Exists(extraClientFile));
    }

    [Fact]
    public async Task RestoreBackupAsync_Spt41RootInstallation_CleansNewlyAddedFilesUnderRuntimeUserMods()
    {
        var service = CreateService();
        var mod = CreateTestMod("RuntimeServerMod", "1.0.0", 3001);

        var serverModDir = Path.Combine(_sptDirectory, "SPT_Runtime", "user", "mods", "RuntimeServerMod");
        Directory.CreateDirectory(serverModDir);

        var packageJson = Path.Combine(serverModDir, "package.json");
        var modJs = Path.Combine(serverModDir, "mod.js");

        await File.WriteAllTextAsync(packageJson, "{\"name\":\"RuntimeServerMod\"}");
        await File.WriteAllTextAsync(modJs, "console.log('v1.0.0');");

        var relPackage = Path.GetRelativePath(_sptDirectory, packageJson);
        var relMod = Path.GetRelativePath(_sptDirectory, modJs);

        var backupResult = await service.CreateBackupAsync(mod, _sptDirectory, [relPackage, relMod]);
        Assert.True(backupResult.IsT0);
        var backup = backupResult.AsT0;

        // Simulate update: change mod.js and add a new file
        await File.WriteAllTextAsync(modJs, "console.log('v1.1.0');");
        var newlyAddedFile = Path.Combine(serverModDir, "new_script.js");
        await File.WriteAllTextAsync(newlyAddedFile, "console.log('new');");

        var restoreResult = await service.RestoreBackupAsync(backup, _sptDirectory);
        Assert.True(restoreResult.IsT0);

        Assert.Equal("console.log('v1.0.0');", await File.ReadAllTextAsync(modJs));
        Assert.False(File.Exists(newlyAddedFile));
    }

    [Fact]
    public async Task RestoreBackupAsync_ClearsPluginScanCacheAndRemovesDotNewFiles()
    {
        var pluginCache = new CheckModsExtended.Tests.Fakes.FakePluginScanCache();
        pluginCache.AddPlugins(
            "some-dir",
            [
                new PluginDll(
                    "some.dll",
                    new BepInPluginAttribute("com.test", "Test", "1.0.0"),
                    "Test",
                    new HashSet<string>()
                ),
            ]
        );
        var service = new ModBackupService(
            _appPathsOptions,
            _fileSystem,
            NullLogger<ModBackupService>.Instance,
            pluginCache
        );
        var mod = CreateTestMod("DotNewMod", "1.0.0", 202);

        var modRelDir = Path.Combine("user", "mods", "DotNewMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);

        var configFile = Path.Combine(absModDir, "config.json");
        await File.WriteAllTextAsync(configFile, "{\"setting\":1}");

        var relConfig = Path.Combine(modRelDir, "config.json");
        var backupResult = await service.CreateBackupAsync(mod, _sptDirectory, [relConfig]);
        Assert.True(backupResult.IsT0);

        var dotNewFile = configFile + ".new";
        await File.WriteAllTextAsync(dotNewFile, "{\"setting\":2}");

        var restoreResult = await service.RestoreBackupAsync(backupResult.AsT0, _sptDirectory);

        Assert.True(restoreResult.IsT0);
        Assert.False(File.Exists(dotNewFile));
        Assert.False(pluginCache.TryGetPlugins("some-dir", out _));
    }

    [Fact]
    public async Task GetBackupsAsync_with_spt_path_returns_matching_and_legacy_pathless_backups_while_excluding_other_installs()
    {
        var service = CreateService();
        var sptA = Path.Combine(_testRoot, "SPT_A");
        var sptB = Path.Combine(_testRoot, "SPT_B");
        var modRelPath = Path.Combine("user", "mods", "ScopedMod", "mod.txt");

        Directory.CreateDirectory(Path.Combine(sptA, "user", "mods", "ScopedMod"));
        Directory.CreateDirectory(Path.Combine(sptB, "user", "mods", "ScopedMod"));
        await File.WriteAllTextAsync(Path.Combine(sptA, modRelPath), "a");
        await File.WriteAllTextAsync(Path.Combine(sptB, modRelPath), "b");

        var modA = CreateTestMod("ScopedMod", "1.0.0", 501);
        var resA = await service.CreateBackupAsync(modA, sptA, [modRelPath]);
        Assert.True(resA.IsT0);

        for (var i = 0; i < 4; i++)
        {
            var modB = CreateTestMod("ScopedMod", $"2.0.{i}", 501);
            var resB = await service.CreateBackupAsync(modB, sptB, [modRelPath]);
            Assert.True(resB.IsT0);
        }

        // Write a legacy backup without SptPath directly into backups/
        var backupsDir = Path.Combine(_appDataDirectory, "backups");
        var legacyZip = Path.Combine(backupsDir, "20240101_000000000-ScopedMod-0.9.0.zip");
        var legacyEntry = new ModBackupEntry(
            legacyZip,
            501,
            "ScopedMod",
            "0.9.0",
            DateTimeOffset.UtcNow.AddDays(-10),
            [modRelPath],
            SptPath: null
        );
        using (var fs = File.Create(legacyZip))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("backup-manifest.json");
            using var entryStream = entry.Open();
            await System.Text.Json.JsonSerializer.SerializeAsync(
                entryStream,
                legacyEntry,
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModBackupEntry
            );
        }

        var scopedA = await service.GetBackupsAsync("501", sptA);
        var scopedB = await service.GetBackupsAsync("501", sptB);

        Assert.Equal(2, scopedA.Count);
        Assert.Contains(scopedA, b => b.Version == "1.0.0");
        Assert.Contains(scopedA, b => b.Version == "0.9.0");
        Assert.DoesNotContain(scopedA, b => b.Version.StartsWith("2.0."));

        Assert.Equal(4, scopedB.Count);
        Assert.DoesNotContain(scopedB, b => b.Version == "1.0.0");
        Assert.Contains(scopedB, b => b.Version == "0.9.0");
    }

    [Fact]
    public async Task RestoreBackupAsync_corrupt_zip_preserves_existing_and_newly_added_files()
    {
        var service = CreateService();
        var mod = CreateTestMod("CorruptBackupMod", "1.0.0", 601);

        var modRelDir = Path.Combine("user", "mods", "CorruptBackupMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);

        var relPkg = Path.Combine(modRelDir, "package.json");
        var absPkg = Path.Combine(_sptDirectory, relPkg);
        await File.WriteAllTextAsync(absPkg, "{\"version\":\"1.0.0\"}");

        var backupResult = await service.CreateBackupAsync(mod, _sptDirectory, [relPkg]);
        Assert.True(backupResult.IsT0);

        var addedFile = Path.Combine(absModDir, "extra.js");
        var dotNewFile = absPkg + ".new";
        await File.WriteAllTextAsync(addedFile, "keep-me");
        await File.WriteAllTextAsync(dotNewFile, "{\"version\":\"2.0.0\"}");

        // Corrupt the backup ZIP on disk before attempting restore
        await File.WriteAllTextAsync(backupResult.AsT0.BackupZipPath, "not-a-valid-zip");

        var restoreResult = await service.RestoreBackupAsync(backupResult.AsT0, _sptDirectory);

        Assert.True(restoreResult.IsT1);
        Assert.True(File.Exists(addedFile));
        Assert.True(File.Exists(dotNewFile));
    }

    [Fact]
    public async Task RestoreBackupAsync_zip_slip_entry_preserves_existing_and_newly_added_files()
    {
        var service = CreateService();
        var mod = CreateTestMod("SlipBackupMod", "1.0.0", 602);

        var modRelDir = Path.Combine("user", "mods", "SlipBackupMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);

        var relPkg = Path.Combine(modRelDir, "package.json");
        var absPkg = Path.Combine(_sptDirectory, relPkg);
        await File.WriteAllTextAsync(absPkg, "{\"version\":\"1.0.0\"}");

        var backupResult = await service.CreateBackupAsync(mod, _sptDirectory, [relPkg]);
        Assert.True(backupResult.IsT0);

        var addedFile = Path.Combine(absModDir, "newly-added.js");
        await File.WriteAllTextAsync(addedFile, "still-here");

        // Replace backup ZIP with a malicious entry escaping the SPT root
        using (var fs = File.Create(backupResult.AsT0.BackupZipPath))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var slipEntry = archive.CreateEntry("../../escaped.txt");
            using var writer = new StreamWriter(slipEntry.Open());
            await writer.WriteAsync("bad");
        }

        var restoreResult = await service.RestoreBackupAsync(backupResult.AsT0, _sptDirectory);

        Assert.True(restoreResult.IsT1);
        Assert.Contains("Zip slip", restoreResult.AsT1.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(addedFile));
    }

    [Fact]
    public async Task RestoreBackupAsync_removes_newly_added_files_under_nested_spt_user_mods_root()
    {
        var service = CreateService();
        var gameRoot = Path.Combine(_testRoot, "NestedGameRoot");
        var modRelDir = Path.Combine("SPT", "user", "mods", "NestedRollbackMod");
        var absModDir = Path.Combine(gameRoot, modRelDir);
        Directory.CreateDirectory(absModDir);

        var relPkg = Path.Combine(modRelDir, "package.json");
        await File.WriteAllTextAsync(Path.Combine(gameRoot, relPkg), "{\"version\":\"1.0.0\"}");

        var mod = CreateTestMod("NestedRollbackMod", "1.0.0", 603);
        var backupResult = await service.CreateBackupAsync(mod, gameRoot, [relPkg]);
        Assert.True(backupResult.IsT0);

        var extraFile = Path.Combine(absModDir, "stale_from_update.js");
        await File.WriteAllTextAsync(extraFile, "stale");

        var restoreResult = await service.RestoreBackupAsync(backupResult.AsT0, gameRoot);

        Assert.True(restoreResult.IsT0);
        Assert.False(File.Exists(extraFile));
        Assert.True(File.Exists(Path.Combine(gameRoot, relPkg)));
    }

    [Fact]
    public async Task CreateBackupAsync_WhenZeroSourceFilesExist_ReturnsErrorWithoutWritingZipOrPruningExistingBackups()
    {
        var service = CreateService();
        var mod = CreateTestMod("ZeroFileMod", "1.0.0", 901);
        var modRelDir = Path.Combine("user", "mods", "ZeroFileMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);
        var relPkg = Path.Combine(modRelDir, "package.json");
        var absPkg = Path.Combine(_sptDirectory, relPkg);
        await File.WriteAllTextAsync(absPkg, "{\"version\":\"1.0.0\"}");

        for (var i = 1; i <= 3; i++)
        {
            var res = await service.CreateBackupAsync(
                CreateTestMod("ZeroFileMod", $"1.0.{i}", 901),
                _sptDirectory,
                [relPkg]
            );
            Assert.True(res.IsT0);
            await Task.Delay(30);
        }

        var existingBefore = (await service.GetBackupsAsync("ZeroFileMod")).Select(b => b.BackupZipPath).ToList();
        Assert.Equal(3, existingBefore.Count);

        File.Delete(absPkg);

        var zeroFileResult = await service.CreateBackupAsync(
            CreateTestMod("ZeroFileMod", "1.0.4", 901),
            _sptDirectory,
            [relPkg]
        );

        Assert.True(zeroFileResult.IsT1);
        var backupsDir = Path.Combine(_appDataDirectory, "backups");
        Assert.Empty(Directory.GetFiles(backupsDir, "*.tmp"));
        var existingAfter = (await service.GetBackupsAsync("ZeroFileMod")).Select(b => b.BackupZipPath).ToList();
        Assert.Equal(existingBefore, existingAfter);
    }

    [Fact]
    public async Task RestoreBackupAsync_WhenOneTargetFileIsLocked_RestoresRemainingUnlockedFilesAndReturnsError()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var appData = Path.Combine(Path.GetTempPath(), "cme_restore_lock_appdata_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(Path.GetTempPath(), "cme_restore_lock_spt_" + Guid.NewGuid().ToString("N"));
        var modRelDir = Path.Combine("user", "mods", "LockedRestoreMod");
        var relA = Path.Combine(modRelDir, "a.dll");
        var relB = Path.Combine(modRelDir, "b.dll");
        var relC = Path.Combine(modRelDir, "c.dll");
        var absA = Path.GetFullPath(Path.Combine(sptRoot, relA));
        var absB = Path.GetFullPath(Path.Combine(sptRoot, relB));
        var absC = Path.GetFullPath(Path.Combine(sptRoot, relC));

        fakeFs.CreateDirectory(Path.GetDirectoryName(absA)!);
        fakeFs.Files[absA] = Encoding.UTF8.GetBytes("orig-A");
        fakeFs.Files[absB] = Encoding.UTF8.GetBytes("orig-B");
        fakeFs.Files[absC] = Encoding.UTF8.GetBytes("orig-C");

        var lockAwareFs = new ExclusiveWriteLockFileSystem(fakeFs);
        var service = new ModBackupService(
            Options.Create(new AppPaths { AppDataDirectory = appData }),
            lockAwareFs,
            NullLogger<ModBackupService>.Instance
        );
        var mod = CreateTestMod("LockedRestoreMod", "1.0.0", 902);
        var backupRes = await service.CreateBackupAsync(mod, sptRoot, [relA, relB, relC]);
        Assert.True(backupRes.IsT0);

        // Simulate partial deletion before rollback while b.dll remains locked by game process
        fakeFs.DeleteFile(absA);
        fakeFs.DeleteFile(absC);
        lockAwareFs.LockedPaths.Add(absB);

        var restoreRes = await service.RestoreBackupAsync(backupRes.AsT0, sptRoot);

        Assert.True(restoreRes.IsT1);
        Assert.True(fakeFs.FileExists(absA));
        Assert.True(fakeFs.FileExists(absC));
        Assert.Equal("orig-A", Encoding.UTF8.GetString(fakeFs.Files[absA]));
        Assert.Equal("orig-C", Encoding.UTF8.GetString(fakeFs.Files[absC]));
    }

    [Fact]
    public async Task RestoreBackupAsync_ManifestWithEscapedRelativePath_DoesNotDeleteDotNewOutsideAllowedRoots()
    {
        var service = CreateService();
        var outsideDir = Path.Combine(_testRoot, "OutsideSpt");
        Directory.CreateDirectory(outsideDir);
        var outsideDotNew = Path.Combine(outsideDir, "secret.json.new");
        await File.WriteAllTextAsync(outsideDotNew, "must-not-be-deleted");

        var modRelDir = Path.Combine("user", "mods", "ContainedMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);
        var relCfg = Path.Combine(modRelDir, "config.json");
        var absCfg = Path.Combine(_sptDirectory, relCfg);
        await File.WriteAllTextAsync(absCfg, "{\"v\":1}");

        var mod = CreateTestMod("ContainedMod", "1.0.0", 903);
        var backupRes = await service.CreateBackupAsync(mod, _sptDirectory, [relCfg]);
        Assert.True(backupRes.IsT0);

        var insideDotNew = absCfg + ".new";
        await File.WriteAllTextAsync(insideDotNew, "{\"v\":2}");

        var tamperedEntry = backupRes.AsT0 with
        {
            BackedUpRelativePaths = [relCfg, Path.Combine("..", "OutsideSpt", "secret.json")],
        };

        var restoreRes = await service.RestoreBackupAsync(tamperedEntry, _sptDirectory);

        Assert.True(restoreRes.IsT0);
        Assert.False(File.Exists(insideDotNew));
        Assert.True(File.Exists(outsideDotNew));
    }

    private sealed class ExclusiveWriteLockFileSystem(CheckModsExtended.Tests.Fixtures.FakeFileSystem inner)
        : IFileSystem
    {
        public HashSet<string> LockedPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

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
                throw new IOException(
                    $"The process cannot access the file '{path}' because it is being used by another process."
                );
            }

            return inner.Open(path, mode, access, share);
        }

        public void DeleteFile(string path)
        {
            if (LockedPaths.Contains(Path.GetFullPath(path)))
            {
                throw new IOException(
                    $"The process cannot access the file '{path}' because it is being used by another process."
                );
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

    [Fact]
    public async Task CollectAndRestoreBackup_ModDirectoryWithSubdirectoryJunction_UnlinksJunctionWithoutDeletingExternalFiles()
    {
        var service = CreateService();
        var modRelDir = Path.Combine("user", "mods", "JunctionRestoreMod");
        var absModDir = Path.Combine(_sptDirectory, modRelDir);
        Directory.CreateDirectory(absModDir);

        var relPkg = Path.Combine(modRelDir, "package.json");
        var absPkg = Path.Combine(_sptDirectory, relPkg);
        await File.WriteAllTextAsync(absPkg, "{\"name\":\"JunctionRestoreMod\",\"version\":\"1.0.0\"}");

        var externalDir = Path.Combine(_testRoot, "ExternalProtectedRestoreTarget");
        Directory.CreateDirectory(externalDir);
        var externalFile = Path.Combine(externalDir, "precious.dll");
        await File.WriteAllTextAsync(externalFile, "external-must-survive");
        var cycleLink = Path.Combine(externalDir, "self_cycle");
        var modJunction = Path.Combine(absModDir, "linked_external");

        CreateDirectoryReparsePoint(cycleLink, externalDir);
        CreateDirectoryReparsePoint(modJunction, externalDir);

        try
        {
            var mod = new Mod
            {
                Local = new LocalModIdentity
                {
                    Guid = "com.test.junctionrestore",
                    LocalName = "JunctionRestoreMod",
                    LocalAuthor = "Author",
                    LocalVersion = "1.0.0",
                    IsServerMod = true,
                    FilePath = absPkg,
                },
                Api = new ForgeApiMetadata { ApiModId = 909, ApiName = "JunctionRestoreMod" },
            };

            var collected = service.CollectModRelativePaths(mod, _sptDirectory);
            Assert.Single(collected);
            Assert.DoesNotContain(collected, p => p.Contains("precious.dll", StringComparison.OrdinalIgnoreCase));

            var backupRes = await service.CreateBackupAsync(mod, _sptDirectory, collected);
            Assert.True(backupRes.IsT0);

            var addedFile = Path.Combine(absModDir, "added_in_v2.js");
            await File.WriteAllTextAsync(addedFile, "v2");
            await File.WriteAllTextAsync(absPkg, "{\"name\":\"JunctionRestoreMod\",\"version\":\"2.0.0\"}");

            var restoreRes = await service.RestoreBackupAsync(backupRes.AsT0, _sptDirectory);
            Assert.True(restoreRes.IsT0);

            Assert.False(File.Exists(addedFile));
            Assert.False(Directory.Exists(modJunction));
            Assert.Contains("1.0.0", await File.ReadAllTextAsync(absPkg));
            Assert.True(File.Exists(externalFile));
            Assert.Equal("external-must-survive", await File.ReadAllTextAsync(externalFile));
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

    private static void CreateDirectoryReparsePoint(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var mklink = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo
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
}
