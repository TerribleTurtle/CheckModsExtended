using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using CheckModsExtended.Utils;
using OneOf;
using OneOf.Types;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

[Collection("Sequential")]
public sealed class RollbackModsCommandTests
{
    private readonly FakeFileSystem _fileSystem = new();

    private static ModBackupEntry CreateBackupEntry(
        string modName = "TestMod",
        int? apiModId = 123,
        string version = "1.0.0",
        string backupZipPath = @"backups\20261025_000000-TestMod-1.0.0.zip",
        DateTimeOffset? createdAt = null
    )
    {
        return new ModBackupEntry(
            BackupZipPath: backupZipPath,
            ApiModId: apiModId,
            ModName: modName,
            Version: version,
            CreatedAtUtc: createdAt ?? DateTimeOffset.UtcNow,
            BackedUpRelativePaths: [@"user\mods\TestMod\package.json"]
        );
    }

    private static Mod CreateTestMod(
        string name = "TestMod",
        int? apiModId = 123,
        string guid = "com.author.testmod",
        string localVersion = "1.0.0"
    )
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = guid,
                FilePath = Path.Combine("user", "mods", name, "package.json"),
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = localVersion,
            },
            Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = name },
            Update = new ModUpdateState { LatestVersion = localVersion, UpdateStatus = UpdateStatus.UpToDate },
        };
    }

    private static ModReconciliationResult CreateReconciliationResult(params Mod[] mods) =>
        new()
        {
            Mods = mods,
            ReconciledPairs = [],
            UnmatchedServerMods = [],
            UnmatchedClientMods = [],
        };

    [Fact]
    public async Task Execute_async_when_path_invalid_and_restoring_returns_invalid_path()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var backupService = new FakeModBackupService(_fileSystem);
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = "invalid/path", ListOnly = false },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.InvalidPath, exitCode);
        Assert.Empty(backupService.RestoreCalls);
    }

    [Fact]
    public async Task Execute_async_list_only_when_path_invalid_still_returns_success()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [CreateBackupEntry()] };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = "invalid/path", ListOnly = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(backupService.RestoreCalls);
    }

    [Fact]
    public async Task Execute_async_list_only_json_format_outputs_json()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup = CreateBackupEntry("JsonMod", 456, "2.0.0");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "json" };
        var command = new RollbackModsCommand(initService, backupService, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new RollbackModsCommand.Settings { ListOnly = true, Format = "json" },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        var output = sw.ToString().Trim();
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Equal("JsonMod", doc.RootElement[0].GetProperty("modName").GetString());
    }

    [Fact]
    public async Task Execute_async_list_only_csv_format_outputs_csv()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup = CreateBackupEntry("CsvMod", 789, "1.5.0");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "csv" };
        var command = new RollbackModsCommand(initService, backupService, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new RollbackModsCommand.Settings { ListOnly = true, Format = "csv" },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        var lines = sw.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("ModName,ApiModId,Version,CreatedAtUtc,BackupZipPath", lines[0]);
        Assert.Contains("CsvMod", lines[1]);
    }

    [Fact]
    public async Task Execute_async_restore_newest_backup_success_returns_success()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var older = CreateBackupEntry("TestMod", 123, "1.0.0", createdAt: DateTimeOffset.UtcNow.AddHours(-2));
        var newer = CreateBackupEntry("TestMod", 123, "1.1.0", createdAt: DateTimeOffset.UtcNow.AddHours(-1));
        var backupService = new FakeModBackupService(_fileSystem)
        {
            Backups = [newer, older], // Ordered newest first
        };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.RestoreCalls);
        Assert.Equal("1.1.0", backupService.RestoreCalls[0].Backup.Version);
        Assert.Equal(@"C:\Games\SPT", backupService.RestoreCalls[0].SptPath);
    }

    [Fact]
    public async Task Execute_async_restore_newest_backup_failure_returns_error()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup = CreateBackupEntry("FailingMod");
        var backupService = new FakeModBackupService(_fileSystem)
        {
            Backups = [backup],
            RestoreResultToReturn = new BackupRestoreError("FailingMod", "Corrupt archive"),
        };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Single(backupService.RestoreCalls);
    }

    [Fact]
    public async Task Execute_async_no_matching_backups_returns_error()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [] };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "NonExistent" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Empty(backupService.RestoreCalls);
    }

    [Fact]
    public async Task Execute_async_filters_by_mod_filter()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup1 = CreateBackupEntry("ModOne", 111, "1.0.0");
        var backup2 = CreateBackupEntry("ModTwo", 222, "2.0.0");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup1, backup2] };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "222" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.RestoreCalls);
        Assert.Equal(222, backupService.RestoreCalls[0].Backup.ApiModId);
    }

    [Fact]
    public async Task Execute_async_restore_json_format_outputs_json()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup = CreateBackupEntry("RestoreJsonMod", 999, "1.0.0");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "json" };
        var command = new RollbackModsCommand(initService, backupService, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new RollbackModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    ListOnly = false,
                    Format = "json",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.RestoreCalls);
        var output = sw.ToString().Trim();
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Equal("RestoreJsonMod", doc.RootElement[0].GetProperty("modName").GetString());
    }

    [Fact]
    public async Task Execute_async_restore_csv_format_outputs_csv()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup = CreateBackupEntry("RestoreCsvMod", 888, "2.0.0");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "csv" };
        var command = new RollbackModsCommand(initService, backupService, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new RollbackModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    ListOnly = false,
                    Format = "csv",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.RestoreCalls);
        var lines = sw.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("ModName,ApiModId,Version,CreatedAtUtc,BackupZipPath", lines[0]);
        Assert.Contains("RestoreCsvMod", lines[1]);
    }

    [Fact]
    public async Task Execute_async_create_backup_success_creates_backups_and_returns_success()
    {
        var sptRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "rollback-cmd-spt"));
        var pkgPath = Path.Combine(sptRoot, "user", "mods", "AlphaMod", "package.json");
        _fileSystem.CreateDirectory(Path.GetDirectoryName(pkgPath)!);
        _fileSystem.Files[pkgPath] = [1, 2, 3];

        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptRoot };
        var backupService = new FakeModBackupService(_fileSystem);
        var mod = CreateTestMod("AlphaMod", 101);
        var scannerService = new FakeModScannerService { ServerModsToReturn = [mod] };
        var reconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = CreateReconciliationResult(mod),
        };
        var command = new RollbackModsCommand(initService, backupService, scannerService, reconciliationService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = sptRoot, Create = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.CreateBackupCalls);
        Assert.Equal("AlphaMod", backupService.CreateBackupCalls[0].Mod.DisplayName);
        Assert.Contains(
            backupService.CreateBackupCalls[0].RelativePaths,
            p => p.Replace('\\', '/').Equals("user/mods/AlphaMod/package.json", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public async Task Execute_async_create_backup_with_mod_filter_only_creates_matching_backup()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupService = new FakeModBackupService(_fileSystem);
        var mod1 = CreateTestMod("AlphaMod", 101);
        var mod2 = CreateTestMod("BetaMod", 202);
        var scannerService = new FakeModScannerService { ServerModsToReturn = [mod1, mod2] };
        var reconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = CreateReconciliationResult(mod1, mod2),
        };
        var command = new RollbackModsCommand(initService, backupService, scannerService, reconciliationService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                Create = true,
                ModFilter = "BetaMod",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.CreateBackupCalls);
        Assert.Equal("BetaMod", backupService.CreateBackupCalls[0].Mod.DisplayName);
    }

    [Fact]
    public async Task Execute_async_create_backup_when_no_mods_match_filter_returns_error()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupService = new FakeModBackupService(_fileSystem);
        var mod = CreateTestMod("AlphaMod", 101);
        var scannerService = new FakeModScannerService { ServerModsToReturn = [mod] };
        var reconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = CreateReconciliationResult(mod),
        };
        var command = new RollbackModsCommand(initService, backupService, scannerService, reconciliationService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                Create = true,
                ModFilter = "NonExistent",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Empty(backupService.CreateBackupCalls);
    }

    [Fact]
    public async Task Execute_async_create_backup_when_backup_service_fails_returns_error()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupService = new FakeModBackupService(_fileSystem)
        {
            CreateBackupResultToReturn = new BackupRestoreError("FailingMod", "Failed to write archive"),
        };
        var mod = CreateTestMod("FailingMod", 101);
        var scannerService = new FakeModScannerService { ServerModsToReturn = [mod] };
        var reconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = CreateReconciliationResult(mod),
        };
        var command = new RollbackModsCommand(initService, backupService, scannerService, reconciliationService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", Create = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Single(backupService.CreateBackupCalls);
    }

    [Fact]
    public async Task Execute_async_restore_with_file_path_restores_specified_backup()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup1 = CreateBackupEntry("ModOne", 111, "1.0.0", @"backups\20261025_000001-ModOne-1.0.0.zip");
        var backup2 = CreateBackupEntry("ModTwo", 222, "2.0.0", @"backups\20261025_000002-ModTwo-2.0.0.zip");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup1, backup2] };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                FilePath = @"backups\20261025_000002-ModTwo-2.0.0.zip",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.RestoreCalls);
        Assert.Equal("ModTwo", backupService.RestoreCalls[0].Backup.ModName);
    }

    [Fact]
    public async Task Execute_async_restore_with_file_path_not_found_returns_error()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup1 = CreateBackupEntry("ModOne", 111, "1.0.0", @"backups\20261025_000001-ModOne-1.0.0.zip");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup1] };
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", FilePath = @"backups\nonexistent.zip" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Empty(backupService.RestoreCalls);
    }

    [Fact]
    public async Task Execute_async_create_prioritizes_exact_name_match_over_substring()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupService = new FakeModBackupService(_fileSystem);
        var exactMod = CreateTestMod("SPT", 101, "com.author.spt");
        var substringMod = CreateTestMod("SPT Realism", 202, "com.author.realism");
        var scannerService = new FakeModScannerService { ServerModsToReturn = [substringMod, exactMod] };
        var reconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = CreateReconciliationResult(substringMod, exactMod),
        };
        var command = new RollbackModsCommand(initService, backupService, scannerService, reconciliationService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                Create = true,
                ModFilter = "SPT",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.CreateBackupCalls);
        Assert.Equal("SPT", backupService.CreateBackupCalls[0].Mod.DisplayName);
    }

    [Fact]
    public async Task Execute_async_create_enriches_api_mod_id_from_scan_cache_and_excludes_misplaced_mods()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupService = new FakeModBackupService(_fileSystem);
        var validMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.validmod",
                FilePath = @"user\mods\ValidMod\package.json",
                IsServerMod = true,
                LocalName = "ValidMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        var misplacedMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.misplaced",
                FilePath = @"BepInEx\plugins\WrongDir\Misplaced.dll",
                IsServerMod = false,
                LocalName = "MisplacedMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        var scannerService = new FakeModScannerService
        {
            ServerModsToReturn = [validMod],
            ClientModsToReturn = [misplacedMod],
            MisplacedModReportToReturn = new MisplacedModReport(
                [
                    new MisplacedMod(
                        true,
                        "com.author.misplaced",
                        "MisplacedMod",
                        "1.0.0",
                        @"BepInEx\plugins\WrongDir\Misplaced.dll"
                    ),
                ],
                []
            ),
        };
        var reconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = CreateReconciliationResult(validMod),
        };
        var misplacedAnalyzer = new StubMisplacedAnalyzer(misplacedMod);
        var scanCache = new FakeScanCacheService();
        var cachedDto = new ModDto(
            Id: 999,
            Name: "ValidMod (Forge)",
            LocalName: "ValidMod",
            Author: "Author",
            LocalVersion: "1.0.0",
            LatestVersion: "1.0.0",
            Status: "UpToDate",
            IsServerMod: true,
            ModUrl: null,
            DownloadUrl: null,
            LocalGuid: "com.author.validmod"
        );
        await scanCache.SaveCacheAsync(
            new ScanCacheRecord(DateTimeOffset.UtcNow, @"C:\Games\SPT", new ScanResponse([cachedDto], null, "3.11.0"))
        );

        var command = new RollbackModsCommand(
            initService,
            backupService,
            scannerService,
            reconciliationService,
            null,
            scanCache,
            misplacedAnalyzer
        );

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                Create = true,
                ModFilter = "999",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(backupService.CreateBackupCalls);
        Assert.Equal(999, backupService.CreateBackupCalls[0].Mod.Api.ApiModId);
        Assert.Equal("ValidMod (Forge)", backupService.CreateBackupCalls[0].Mod.DisplayName);
        Assert.True(misplacedAnalyzer.WasExcludeCalled);
    }

    [Fact]
    public async Task Execute_async_list_and_restore_scope_backups_to_validated_spt_path()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\SPT_A" };
        var backupA = CreateBackupEntry("ScopedMod", 123, "1.0.0", @"backups\a-1.0.0.zip") with
        {
            SptPath = @"C:\SPT_A",
        };
        var backupB = CreateBackupEntry("ScopedMod", 123, "2.0.0", @"backups\b-2.0.0.zip") with
        {
            SptPath = @"C:\SPT_B",
        };
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backupA, backupB] };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "json" };
        var command = new RollbackModsCommand(initService, backupService, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        int listExitCode;
        try
        {
            listExitCode = await command.ExecuteAsync(
                null!,
                new RollbackModsCommand.Settings
                {
                    SptPath = @"C:\SPT_A",
                    ListOnly = true,
                    Format = "json",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, listExitCode);
        using var doc = JsonDocument.Parse(sw.ToString().Trim());
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Equal(@"backups\a-1.0.0.zip", doc.RootElement[0].GetProperty("backupZipPath").GetString());

        var restoreExitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\SPT_A", FilePath = @"backups\b-2.0.0.zip" },
            CancellationToken.None
        );
        Assert.Equal(ExitCodes.Error, restoreExitCode);
        Assert.Empty(backupService.RestoreCalls);
    }

    private sealed class StubMisplacedAnalyzer(Mod modToExclude) : IMisplacedModAnalyzerService
    {
        public bool WasExcludeCalled { get; private set; }

        public IReadOnlyList<string> GetExcludedFilePaths(MisplacedModReport report)
        {
            return [];
        }

        public IReadOnlyList<string> GetExcludedDirectories(MisplacedModReport report)
        {
            return [];
        }

        public List<Mod> ExcludeMisplacedMods(IReadOnlyList<Mod> mods, MisplacedModReport report)
        {
            WasExcludeCalled = true;
            return mods.Where(m => !ReferenceEquals(m, modToExclude)).ToList();
        }

        public async Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAndExcludeMisplacedAsync(
            IModScannerService modScannerService,
            string sptPath,
            MisplacedModReport? misplacedReport,
            CancellationToken cancellationToken = default
        )
        {
            var (serverMods, clientMods) = await modScannerService.ScanAllModsAsync(sptPath, cancellationToken);
            if (misplacedReport is not null && misplacedReport.Any)
            {
                serverMods = ExcludeMisplacedMods(serverMods, misplacedReport);
                clientMods = ExcludeMisplacedMods(clientMods, misplacedReport);
            }

            return (serverMods, clientMods);
        }
    }

    [Fact]
    public async Task Execute_async_list_and_create_with_invalid_path_returns_invalid_path_without_throwing()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var backupService = new FakeModBackupService(_fileSystem);
        var command = new RollbackModsCommand(initService, backupService);

        var exitCode = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings
            {
                SptPath = "missing/path",
                ListOnly = true,
                Create = true,
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.InvalidPath, exitCode);
        Assert.Empty(backupService.CreateBackupCalls);
    }

    [Fact]
    public async Task Execute_async_settings_format_overrides_default_table_runtime_config()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup = CreateBackupEntry("FormatOverrideMod", 321, "1.0.0");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "table" };
        var command = new RollbackModsCommand(initService, backupService, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new RollbackModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    ListOnly = true,
                    Format = "json",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        using var doc = JsonDocument.Parse(sw.ToString().Trim());
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Single(doc.RootElement.EnumerateArray());
    }

    [Fact]
    public async Task Execute_async_interactive_bare_restore_uses_picker_and_confirmation_and_cancels_cleanly()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backup1 = CreateBackupEntry("ModOne", 111, "1.0.0", @"backups\ModOne-1.0.0.zip");
        var backup2 = CreateBackupEntry("ModTwo", 222, "2.0.0", @"backups\ModTwo-2.0.0.zip");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backup1, backup2] };

        // 1. Declined confirmation returns Success without restoring
        var declinePrompt = new FakeModCheckReporter { BackupToSelect = backup2, PromptConfirmRollbackResult = false };
        var declineCmd = new RollbackModsCommand(
            initService,
            backupService,
            null,
            null,
            new RuntimeConfig { IsHeadless = false },
            null,
            null,
            declinePrompt
        )
        {
            IsConsoleRedirected = static () => false,
        };

        var declineExit = await declineCmd.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, declineExit);
        Assert.Equal(1, declinePrompt.SelectBackupCallCount);
        Assert.Single(declinePrompt.ConfirmRollbackCalls);
        Assert.Equal("ModTwo", declinePrompt.ConfirmRollbackCalls[0].ModName);
        Assert.Empty(backupService.RestoreCalls);

        // 2. Accepted confirmation restores picked backup2 (not backups[0])
        var acceptPrompt = new FakeModCheckReporter { BackupToSelect = backup2, PromptConfirmRollbackResult = true };
        var acceptCmd = new RollbackModsCommand(
            initService,
            backupService,
            null,
            null,
            new RuntimeConfig { IsHeadless = false },
            null,
            null,
            acceptPrompt
        )
        {
            IsConsoleRedirected = static () => false,
        };

        var acceptExit = await acceptCmd.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, acceptExit);
        Assert.Single(backupService.RestoreCalls);
        Assert.Equal("ModTwo", backupService.RestoreCalls[0].Backup.ModName);

        // 3. NoPrompt (-y) bypasses picker and confirmation and restores backups[0]
        backupService.RestoreCalls.Clear();
        var noPromptReporter = new FakeModCheckReporter
        {
            BackupToSelect = backup2,
            PromptConfirmRollbackResult = false,
        };
        var headlessCmd = new RollbackModsCommand(
            initService,
            backupService,
            null,
            null,
            new RuntimeConfig { IsHeadless = false },
            null,
            null,
            noPromptReporter
        )
        {
            IsConsoleRedirected = static () => false,
        };

        var headlessExit = await headlessCmd.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", NoPrompt = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, headlessExit);
        Assert.Equal(0, noPromptReporter.SelectBackupCallCount);
        Assert.Empty(noPromptReporter.ConfirmRollbackCalls);
        Assert.Single(backupService.RestoreCalls);
        Assert.Equal("ModOne", backupService.RestoreCalls[0].Backup.ModName);
    }

    private sealed class FakeModBackupService(IFileSystem fileSystem) : IModBackupService
    {
        public List<ModBackupEntry> Backups { get; set; } = [];
        public List<(ModBackupEntry Backup, string SptPath)> RestoreCalls { get; } = [];
        public List<(Mod Mod, string SptPath, IReadOnlyList<string> RelativePaths)> CreateBackupCalls { get; } = [];
        public OneOf<Success, BackupRestoreError> RestoreResultToReturn { get; set; } = new Success();
        public OneOf<ModBackupEntry, BackupRestoreError>? CreateBackupResultToReturn { get; set; }

        public Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
            Mod mod,
            string sptPath,
            IReadOnlyList<string> relativePathsToBackup,
            CancellationToken cancellationToken = default
        )
        {
            CreateBackupCalls.Add((mod, sptPath, relativePathsToBackup));
            var result =
                CreateBackupResultToReturn
                ?? CreateBackupEntry(mod.DisplayName, mod.Api.ApiModId, mod.Local?.LocalVersion ?? "1.0.0");
            return Task.FromResult(result);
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
            var results = Backups.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(sptPath))
            {
                results = results.Where(b =>
                    string.IsNullOrWhiteSpace(b.SptPath)
                    || CheckModsExtended.Services.Utils.ModPathUtils.ArePathsEquivalent(b.SptPath, sptPath)
                );
            }

            if (!string.IsNullOrWhiteSpace(modIdOrName))
            {
                var isId = int.TryParse(modIdOrName, out var id);
                var exact = results
                    .Where(b =>
                        (isId && b.ApiModId == id)
                        || string.Equals(b.ModName, modIdOrName, StringComparison.OrdinalIgnoreCase)
                    )
                    .ToList();
                results =
                    exact.Count > 0
                        ? exact
                        : results.Where(b => b.ModName.Contains(modIdOrName, StringComparison.OrdinalIgnoreCase));
            }

            return Task.FromResult<IReadOnlyList<ModBackupEntry>>(results.ToList());
        }

        public Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
            ModBackupEntry backup,
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            RestoreCalls.Add((backup, sptPath));
            return Task.FromResult(RestoreResultToReturn);
        }

        public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
        {
            return CheckModsExtended.Services.ModBackupService.CollectModRelativePathsCore(mod, sptPath, fileSystem);
        }
    }

    [Fact]
    public async Task Execute_async_restore_syncs_scan_cache_and_rejects_ambiguous_substring_filter()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var backupA = CreateBackupEntry("AlphaMod", 101, "1.0.0", @"backups\alpha-1.0.0.zip");
        var backupB = CreateBackupEntry("AlphaModExtra", 102, "1.0.0", @"backups\alpha-extra-1.0.0.zip");
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [backupA, backupB] };
        var cache = new FakeScanCacheService();
        await cache.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow.AddMinutes(-5),
                @"C:\Games\SPT",
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 101,
                            Name: "AlphaMod",
                            LocalName: "AlphaMod",
                            Author: "Author",
                            LocalVersion: "2.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpToDate",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );
        var command = new RollbackModsCommand(
            initService,
            backupService,
            null,
            null,
            new RuntimeConfig { IsHeadless = true },
            cache
        );

        var ambiguousExit = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "Alpha" },
            CancellationToken.None
        );
        Assert.Equal(ExitCodes.Error, ambiguousExit);
        Assert.Empty(backupService.RestoreCalls);

        var exactExit = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "AlphaMod" },
            CancellationToken.None
        );
        Assert.Equal(ExitCodes.Success, exactExit);
        Assert.Single(backupService.RestoreCalls);
        Assert.Equal("1.0.0", cache.SavedRecord!.Response.Mods[0].LocalVersion);
        Assert.Equal("UpdateAvailable", cache.SavedRecord.Response.Mods[0].Status);
    }

    [Fact]
    public async Task Execute_async_restore_preserves_unknown_status_for_unmatched_mods_and_reapplies_ignored_update_store()
    {
        var sptPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "rollback-unknown-ignore-spt"));
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var unmatchedBackup = CreateBackupEntry(
            "LocalUnmatchedMod",
            apiModId: null,
            version: "1.0.0",
            backupZipPath: @"backups\unmatched-1.0.0.zip"
        ) with
        {
            SptPath = sptPath,
        };
        var ignoredModBackup = CreateBackupEntry(
            "IgnoredMod",
            apiModId: 101,
            version: "1.0.0.0",
            backupZipPath: @"backups\ignored-1.0.0.zip"
        ) with
        {
            SptPath = sptPath,
        };
        var backupService = new FakeModBackupService(_fileSystem) { Backups = [unmatchedBackup, ignoredModBackup] };
        var cache = new FakeScanCacheService();
        await cache.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow.AddMinutes(-5),
                sptPath,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: null,
                            Name: "LocalUnmatchedMod",
                            LocalName: "LocalUnmatchedMod",
                            Author: "LocalAuthor",
                            LocalVersion: "2.0.0",
                            LatestVersion: "Unknown",
                            Status: "Unknown",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null
                        ),
                        new ModDto(
                            Id: 101,
                            Name: "IgnoredMod",
                            LocalName: "IgnoredMod",
                            Author: "Author",
                            LocalVersion: "2.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpToDate",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: "https://sp-mod.com/dl/101.zip",
                            IsIgnored: false,
                            IgnoreSource: null
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );

        var ignoredStore = new FakeIgnoredUpdateStore();
        await ignoredStore.SaveAsync([
            new IgnoredUpdate(
                ApiModId: 101,
                LocalVersion: "1.0.0",
                IgnoredLatestVersion: "2.0.0",
                Source: IgnoreSource.Remote
            ),
        ]);

        var command = new RollbackModsCommand(
            initService,
            backupService,
            null,
            null,
            new RuntimeConfig { IsHeadless = true },
            cache,
            null,
            null,
            ignoredStore
        );

        var unmatchedExit = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = sptPath, ModFilter = "LocalUnmatchedMod" },
            CancellationToken.None
        );
        Assert.Equal(ExitCodes.Success, unmatchedExit);
        var cachedUnmatched = cache.SavedRecord!.Response.Mods.Single(m => m.LocalName == "LocalUnmatchedMod");
        Assert.Equal("1.0.0", cachedUnmatched.LocalVersion);
        Assert.Equal("Unknown", cachedUnmatched.Status);
        Assert.False(cachedUnmatched.IsIgnored);
        Assert.Null(cachedUnmatched.IgnoreSource);

        var ignoredExit = await command.ExecuteAsync(
            null!,
            new RollbackModsCommand.Settings { SptPath = sptPath, ModFilter = "IgnoredMod" },
            CancellationToken.None
        );
        Assert.Equal(ExitCodes.Success, ignoredExit);
        var cachedIgnored = cache.SavedRecord.Response.Mods.Single(m => m.Id == 101);
        Assert.Equal("1.0.0.0", cachedIgnored.LocalVersion);
        Assert.Equal("UpdateAvailable", cachedIgnored.Status);
        Assert.True(cachedIgnored.IsIgnored);
        Assert.Equal("Remote", cachedIgnored.IgnoreSource);
    }
}
