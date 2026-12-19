using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using CheckModsExtended.Utils;
using Microsoft.Extensions.DependencyInjection;
using OneOf;
using OneOf.Types;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

[Collection("Sequential")]
public sealed class BackupEndpointsTests
{
    private readonly FakeFileSystem _fileSystem = new();

    private static ModBackupEntry CreateBackupEntry(
        string modName = "TestMod",
        string version = "1.0.0",
        string? zipPath = null,
        int? apiModId = 123,
        DateTimeOffset? createdAt = null
    )
    {
        return new ModBackupEntry(
            BackupZipPath: zipPath ?? $"C:/spt/backups/{modName}-{version}.zip",
            ApiModId: apiModId,
            ModName: modName,
            Version: version,
            CreatedAtUtc: createdAt ?? DateTimeOffset.UtcNow,
            BackedUpRelativePaths: ["user/mods/test/mod.dll"]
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
                FilePath = $"user/mods/{name}/package.json",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = localVersion,
            },
            Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = name },
        };
    }

    [Fact]
    public async Task Get_backups_returns_all_backups()
    {
        var backup1 = CreateBackupEntry("AlphaMod", "1.0.0");
        var backup2 = CreateBackupEntry("BetaMod", "2.0.0");
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backup1, backup2] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.GetAsync($"{url}/api/backups");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.BackupsResponse
        );

        Assert.NotNull(result);
        Assert.Equal(2, result.Backups.Count);
        Assert.Equal("AlphaMod", result.Backups[0].ModName);
        Assert.Equal("BetaMod", result.Backups[1].ModName);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_backups_with_mod_filter_returns_filtered_backups()
    {
        var backup1 = CreateBackupEntry("AlphaMod", "1.0.0");
        var backup2 = CreateBackupEntry("BetaMod", "2.0.0");
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backup1, backup2] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.GetAsync($"{url}/api/backups?mod=AlphaMod");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.BackupsResponse
        );

        Assert.NotNull(result);
        var entry = Assert.Single(result.Backups);
        Assert.Equal("AlphaMod", entry.ModName);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_by_zip_path_succeeds()
    {
        var zipPath = "C:/spt/backups/AlphaMod-1.0.0.zip";
        var backup = CreateBackupEntry("AlphaMod", "1.0.0", zipPath: zipPath);
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new RestoreBackupRequest(BackupZipPath: zipPath);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/restore",
            request,
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupResponse
        );

        Assert.NotNull(result);
        Assert.Equal("AlphaMod", result.ModName);
        Assert.Equal("1.0.0", result.RestoredVersion);
        Assert.Equal(zipPath, result.BackupZipPath);
        Assert.Contains("Restored AlphaMod to v1.0.0.", result.Message);

        var call = Assert.Single(fakeBackup.RestoreCalls);
        Assert.Equal(zipPath, call.Backup.BackupZipPath);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_by_mod_name_picks_latest_backup()
    {
        var older = CreateBackupEntry(
            "AlphaMod",
            "1.0.0",
            zipPath: "C:/spt/backups/AlphaMod-1.0.0.zip",
            createdAt: DateTimeOffset.UtcNow.AddHours(-2)
        );
        var newer = CreateBackupEntry(
            "AlphaMod",
            "1.1.0",
            zipPath: "C:/spt/backups/AlphaMod-1.1.0.zip",
            createdAt: DateTimeOffset.UtcNow
        );
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [older, newer] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new RestoreBackupRequest(ModIdOrName: "AlphaMod");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/restore",
            request,
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupResponse
        );

        Assert.NotNull(result);
        Assert.Equal("AlphaMod", result.ModName);
        Assert.Equal("1.1.0", result.RestoredVersion);

        var call = Assert.Single(fakeBackup.RestoreCalls);
        Assert.Equal(newer.BackupZipPath, call.Backup.BackupZipPath);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_returns_not_found_when_no_matching_archive()
    {
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new RestoreBackupRequest(ModIdOrName: "NonExistentMod");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/restore",
            request,
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.Equal("No matching backup archive found.", error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_returns_bad_request_when_request_is_empty()
    {
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new RestoreBackupRequest();
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/restore",
            request,
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.Equal("Either BackupZipPath or ModIdOrName must be specified.", error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_returns_bad_request_when_service_returns_error()
    {
        var backup = CreateBackupEntry("AlphaMod", "1.0.0");
        var fakeBackup = new FakeModBackupService(_fileSystem)
        {
            Backups = [backup],
            RestoreHandler = (b, path) => new BackupRestoreError(b.ModName, "Archive is corrupt or unreadable."),
        };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new RestoreBackupRequest(ModIdOrName: "AlphaMod");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/restore",
            request,
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.Equal("Archive is corrupt or unreadable.", error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_returns_bad_request_when_spt_path_unresolved()
    {
        var backup = CreateBackupEntry("AlphaMod", "1.0.0");
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new RestoreBackupRequest(ModIdOrName: "AlphaMod");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/restore",
            request,
            CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.Equal("SPT installation path could not be resolved.", error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_for_single_mod_by_id_succeeds()
    {
        var sptRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "backup-endpoints-spt"));
        var alphaPkgPath = Path.Combine(sptRoot, "user", "mods", "AlphaMod", "package.json");
        _fileSystem.CreateDirectory(Path.GetDirectoryName(alphaPkgPath)!);
        _fileSystem.Files[alphaPkgPath] = [1, 2, 3];

        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeBackup = new FakeModBackupService(_fileSystem);
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = sptRoot };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IFileSystem>(_fileSystem);
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest(ModIds: [101]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupResponse
        );

        Assert.NotNull(result);
        Assert.Single(result.Created);
        Assert.Equal("AlphaMod", result.Created[0].ModName);
        Assert.Empty(result.Errors);

        var call = Assert.Single(fakeBackup.CreateCalls);
        Assert.Equal("AlphaMod", call.Mod.DisplayName);
        Assert.Contains(
            call.RelativePaths,
            p => p.Replace('\\', '/').Equals("user/mods/AlphaMod/package.json", StringComparison.OrdinalIgnoreCase)
        );

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_for_selected_mods_by_name_succeeds()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeBackup = new FakeModBackupService(_fileSystem);
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = "C:/spt" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest(ModNames: ["BetaMod"]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupResponse
        );

        Assert.NotNull(result);
        Assert.Single(result.Created);
        Assert.Equal("BetaMod", result.Created[0].ModName);

        var call = Assert.Single(fakeBackup.CreateCalls);
        Assert.Equal("BetaMod", call.Mod.DisplayName);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_for_all_mods_succeeds()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeBackup = new FakeModBackupService(_fileSystem);
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = "C:/spt" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest(AllMods: true);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupResponse
        );

        Assert.NotNull(result);
        Assert.Equal(2, result.Created.Count);
        Assert.Equal(2, fakeBackup.CreateCalls.Count);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_with_no_filters_backs_up_all_mods()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeBackup = new FakeModBackupService(_fileSystem);
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = "C:/spt" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest();
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupResponse
        );

        Assert.NotNull(result);
        Assert.Equal(2, result.Created.Count);
        Assert.Equal(2, fakeBackup.CreateCalls.Count);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_returns_bad_request_when_spt_path_unresolved()
    {
        var mod = CreateTestMod("AlphaMod", apiModId: 101);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);

        var fakeBackup = new FakeModBackupService(_fileSystem);
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest(ModIds: [101]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.Equal("SPT installation path could not be resolved.", error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_returns_bad_request_when_no_matching_mods_found()
    {
        var mod = CreateTestMod("AlphaMod", apiModId: 101);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);

        var fakeBackup = new FakeModBackupService(_fileSystem);
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = "C:/spt" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest(ModNames: ["NonExistentMod"]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.Equal("No matching mods found to back up.", error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Create_backups_handles_backup_service_error_gracefully()
    {
        var mod = CreateTestMod("AlphaMod", apiModId: 101);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);

        var fakeBackup = new FakeModBackupService(_fileSystem)
        {
            CreateHandler = (m, s, p) =>
            {
                return new BackupRestoreError(m.DisplayName, "Disk full");
            },
        };
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = "C:/spt" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new CreateBackupRequest(ModIds: [101]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/backups/create",
            request,
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.CreateBackupResponse
        );

        Assert.NotNull(result);
        Assert.Empty(result.Created);
        var err = Assert.Single(result.Errors);
        Assert.Contains("Disk full", err);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Restore_backup_persists_to_scan_cache_uses_semver_equivalence_and_keeps_unmatched_mod_unknown()
    {
        var semverMod = CreateTestMod("SemverMod", apiModId: 101, guid: "com.author.semver", localVersion: "2.0.0") with
        {
            Update = new ModUpdateState { LatestVersion = "v1.0.0", UpdateStatus = UpdateStatus.NewerInstalled },
            Status = ModStatus.Verified,
        };
        var unmatchedMod = CreateTestMod(
            "UnmatchedMod",
            apiModId: null,
            guid: "com.author.unmatched",
            localVersion: "2.0.0"
        ) with
        {
            Update = new ModUpdateState { LatestVersion = null, UpdateStatus = UpdateStatus.Unknown },
            Status = ModStatus.NoMatch,
        };

        var pendingState = new PendingScanState();
        pendingState.UpdateState([semverMod, unmatchedMod], [], new SemanticVersioning.Version("3.11.0"));
        var cacheService = new FakeScanCacheService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\SPT" };
        var semverBackup = CreateBackupEntry("SemverMod", "1.0.0", "C:/spt/backups/semver-1.0.0.zip", 101);
        var unmatchedBackup = CreateBackupEntry(
            "OriginalUnmatchedName",
            "1.0.0",
            "C:/spt/backups/unmatched-1.0.0.zip",
            null
        );
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [semverBackup, unmatchedBackup] };
        var fakeIgnoredStore = new FakeIgnoredUpdateStore();
        var fakeDepService = new FakeModDependencyService();
        var fakeUpdateClient = new FakeModUpdateClient();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [@"C:\SPT"],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IIgnoredUpdateStore>(fakeIgnoredStore);
                services.AddSingleton<IModDependencyService>(fakeDepService);
                services.AddSingleton<IModUpdateClient>(fakeUpdateClient);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var resp1 = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(ModIdOrName: "101"),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

            var updatedSemver = pendingState.Mods.Single(m => m.Api.ApiModId == 101);
            Assert.Equal(UpdateStatus.UpToDate, updatedSemver.Update.UpdateStatus);
            Assert.NotNull(cacheService.SavedRecord);
            Assert.Equal("UpToDate", cacheService.SavedRecord!.Response.Mods.Single(m => m.Id == 101).Status);

            var resp2 = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(
                    BackupZipPath: "C:/spt/backups/unmatched-1.0.0.zip",
                    ModIdOrName: "UnmatchedMod"
                ),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
            var updatedUnmatched = pendingState.Mods.Single(m => m.Local.Guid == "com.author.unmatched");
            Assert.Equal(UpdateStatus.Unknown, updatedUnmatched.Update.UpdateStatus);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Get_backups_and_restore_scope_to_active_spt_path_while_keeping_legacy_pathless_backups()
    {
        var backupA = new ModBackupEntry(
            "C:/spt_a/backup.zip",
            101,
            "ScopedMod",
            "1.0.0",
            DateTimeOffset.UtcNow,
            ["user/mods/ScopedMod/package.json"],
            SptPath: @"C:\SPT_A"
        );
        var backupB = new ModBackupEntry(
            "C:/spt_b/backup.zip",
            101,
            "ScopedMod",
            "1.1.0",
            DateTimeOffset.UtcNow.AddMinutes(1),
            ["user/mods/ScopedMod/package.json"],
            SptPath: @"C:\SPT_B"
        );
        var legacyBackup = new ModBackupEntry(
            "C:/legacy/backup.zip",
            102,
            "LegacyMod",
            "0.9.0",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            ["user/mods/LegacyMod/package.json"],
            SptPath: null
        );
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backupA, backupB, legacyBackup] };
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\SPT_A" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [@"C:\SPT_A"],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var listResp = await client.GetAsync($"{url}/api/backups");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var list = await listResp.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.BackupsResponse
            );
            Assert.NotNull(list);
            Assert.Equal(2, list.Backups.Count);
            Assert.Contains(list.Backups, b => b.BackupZipPath == "C:/spt_a/backup.zip");
            Assert.Contains(list.Backups, b => b.BackupZipPath == "C:/legacy/backup.zip");
            Assert.DoesNotContain(list.Backups, b => b.BackupZipPath == "C:/spt_b/backup.zip");

            var restoreB = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(BackupZipPath: "C:/spt_b/backup.zip"),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.False(restoreB.IsSuccessStatusCode);
            Assert.Empty(fakeBackup.RestoreCalls);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Restore_backup_clears_incompatible_flag_and_hydrates_cache_on_warm_start()
    {
        var sptPath = @"C:\SPT_WarmRestore";
        var zipPath = @"C:\backups\CompatRestoreMod-1.0.0.zip";
        var backup = new ModBackupEntry(
            zipPath,
            404,
            "CompatRestoreMod",
            "1.0.0",
            DateTimeOffset.UtcNow,
            ["user/mods/CompatRestoreMod/package.json"],
            SptPath: sptPath
        );
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var pendingState = new PendingScanState();
        var cacheService = new FakeScanCacheService();
        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow,
                sptPath,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 404,
                            Name: "CompatRestoreMod",
                            LocalName: "CompatRestoreMod",
                            Author: "Author",
                            LocalVersion: "2.0.0",
                            LatestVersion: "2.0.0",
                            Status: "Incompatible",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            IncompatibilityReason: "Only supports SPT 4.0",
                            LocalSptVersion: "~4.0.0",
                            LocalGuid: "com.test.compatrestore"
                        ),
                    ],
                    null,
                    "4.1.0"
                )
            )
        );
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 1, 0) };
        var fakeIgnoredStore = new FakeIgnoredUpdateStore();
        var fakeDepService = new FakeModDependencyService();
        var fakeUpdateClient = new FakeModUpdateClient();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IIgnoredUpdateStore>(fakeIgnoredStore);
                services.AddSingleton<IModDependencyService>(fakeDepService);
                services.AddSingleton<IModUpdateClient>(fakeUpdateClient);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(BackupZipPath: zipPath),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var payload = await response.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupResponse
            );
            Assert.NotNull(payload);
            Assert.NotNull(payload.UpdatedMod);
            Assert.Equal("1.0.0", payload.UpdatedMod!.LocalVersion);
            Assert.Equal("UpdateAvailable", payload.UpdatedMod.Status);

            var mod = Assert.Single(pendingState.Mods);
            Assert.Equal("1.0.0", mod.Local.LocalVersion);
            Assert.False(mod.Update.IsLocalSptIncompatible);
            Assert.Null(mod.Update.IncompatibilityReason);
            Assert.NotNull(cacheService.SavedRecord);
            Assert.Equal("UpdateAvailable", cacheService.SavedRecord!.Response.Mods[0].Status);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Restore_backup_resets_stale_ignore_and_dependencies_reevaluates_and_returns_updated_mod()
    {
        var sptPath = @"C:\SPT_RollbackSync";
        var backupToV1 = CreateBackupEntry("RollbackMod", "1.0.0", @"C:\backups\RollbackMod-1.0.0.zip", 777);
        var backupToV15 = CreateBackupEntry("RollbackMod", "1.5.0", @"C:\backups\RollbackMod-1.5.0.zip", 777);
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backupToV1, backupToV15] };

        var mod = CreateTestMod("RollbackMod", apiModId: 777, guid: "com.test.rollback", localVersion: "2.0.0") with
        {
            Status = ModStatus.Verified,
            Update = new ModUpdateState
            {
                LatestVersion = "2.0.0",
                UpdateStatus = UpdateStatus.UpToDate,
                UpdateSuppressed = true,
                UpdateSuppressedSource = IgnoreSource.User,
                UpdateDependencyChanges = new UpdateDependencyDelta(
                    [
                        new DependencyChange
                        {
                            ModId = 888,
                            Slug = "stale-dep",
                            Guid = "com.test.stale",
                            Name = "StaleDep",
                            RecommendedVersion = "1.0.0",
                            InstallState = DependencyInstallState.NotInstalled,
                        },
                    ],
                    []
                ),
            },
        };

        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], [], new SemanticVersioning.Version(4, 0, 0));
        var cacheService = new FakeScanCacheService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var fakeIgnoredStore = new FakeIgnoredUpdateStore
        {
            Store = [new IgnoredUpdate(777, "1.0.0", "2.0.0", Source: IgnoreSource.Remote)],
        };
        var freshDelta = new UpdateDependencyDelta(
            [
                new DependencyChange
                {
                    ModId = 999,
                    Slug = "fresh-dep",
                    Guid = "com.test.fresh",
                    Name = "FreshDep",
                    RecommendedVersion = "2.0.0",
                    InstallState = DependencyInstallState.NotInstalled,
                },
            ],
            []
        );
        var customDepService = new DeltaInjectingDependencyService(
            targetModId: 777,
            deltaWhenNotSuppressed: freshDelta
        );
        var fakeUpdateClient = new FakeModUpdateClient();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [sptPath],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IIgnoredUpdateStore>(fakeIgnoredStore);
                services.AddSingleton<IModDependencyService>(customDepService);
                services.AddSingleton<IModUpdateClient>(fakeUpdateClient);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            // 1. Restore to 1.0.0 (matches Community ignore -> re-suppressed as Community, stale dependency cleared)
            var resp1 = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(BackupZipPath: backupToV1.BackupZipPath),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
            var body1 = await resp1.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupResponse
            );
            Assert.NotNull(body1?.UpdatedMod);
            Assert.Equal("1.0.0", body1!.UpdatedMod!.LocalVersion);
            Assert.True(body1.UpdatedMod.IsIgnored);
            Assert.Equal("Remote", body1.UpdatedMod.IgnoreSource);
            Assert.Null(body1.UpdatedMod.AddedDependencies);

            // 2. Restore to 1.5.0 (no matching ignore -> unsuppressed, fresh dependency delta populated)
            var resp2 = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(BackupZipPath: backupToV15.BackupZipPath),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
            var body2 = await resp2.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupResponse
            );
            Assert.NotNull(body2?.UpdatedMod);
            Assert.Equal("1.5.0", body2!.UpdatedMod!.LocalVersion);
            Assert.False(body2.UpdatedMod.IsIgnored);
            Assert.Null(body2.UpdatedMod.IgnoreSource);
            var addedDep = Assert.Single(body2.UpdatedMod.AddedDependencies!);
            Assert.Equal("FreshDep", addedDep.Name);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Restore_backup_backfills_fallback_spt_version_when_pending_state_version_is_null()
    {
        var sptPath = @"C:\SPT_FallbackVer";
        var zipPath = @"C:\backups\FallbackMod-1.0.0.zip";
        var backup = CreateBackupEntry("FallbackMod", "1.0.0", zipPath, 808);
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backup] };
        var mod = CreateTestMod("FallbackMod", apiModId: 808, guid: "com.test.fallback", localVersion: "2.0.0") with
        {
            Status = ModStatus.Verified,
            Update = new ModUpdateState { LatestVersion = "2.0.0", UpdateStatus = UpdateStatus.UpToDate },
        };
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], [], sptVersion: null);

        var cacheService = new FakeScanCacheService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(3, 11, 0) };
        var fakeIgnoredStore = new FakeIgnoredUpdateStore();
        var fakeDepService = new FakeModDependencyService();
        var fakeUpdateClient = new FakeModUpdateClient();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [sptPath],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IIgnoredUpdateStore>(fakeIgnoredStore);
                services.AddSingleton<IModDependencyService>(fakeDepService);
                services.AddSingleton<IModUpdateClient>(fakeUpdateClient);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(BackupZipPath: zipPath),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new SemanticVersioning.Version(3, 11, 0), pendingState.SptVersion);
            Assert.NotNull(cacheService.SavedRecord);
            Assert.Equal("3.11.0", cacheService.SavedRecord!.Response.SptVersion);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Restore_backup_rejects_ambiguous_multi_mod_substring_filter()
    {
        var backupA = CreateBackupEntry(
            "AlphaMod",
            "1.0.0",
            zipPath: "C:/spt/backups/AlphaMod-1.0.0.zip",
            apiModId: 101
        );
        var backupB = CreateBackupEntry(
            "AlphaModExtra",
            "2.0.0",
            zipPath: "C:/spt/backups/AlphaModExtra-2.0.0.zip",
            apiModId: 102
        );
        var fakeBackup = new FakeModBackupService(_fileSystem) { Backups = [backupA, backupB] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
                services.AddSingleton<IIgnoredUpdateStore>(new FakeIgnoredUpdateStore());
                services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/backups/restore",
                new RestoreBackupRequest(ModIdOrName: "Alpha"),
                CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Empty(fakeBackup.RestoreCalls);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    private sealed class DeltaInjectingDependencyService(int targetModId, UpdateDependencyDelta deltaWhenNotSuppressed)
        : IModDependencyService
    {
        public Task<(IReadOnlyList<Mod> UpdatedMods, DependencyAnalysisResult Result)> AnalyzeDependenciesAsync(
            IEnumerable<Mod> mods,
            ISet<string> installedModGuids,
            IProgress<int>? progress = null,
            SemanticVersioning.Version? sptVersion = null,
            CancellationToken cancellationToken = default
        )
        {
            var updated = mods.Select(m =>
                    m.Api.ApiModId == targetModId && !m.Update.UpdateSuppressed
                        ? m.WithUpdateDependencyChanges(deltaWhenNotSuppressed)
                        : m
                )
                .ToList();
            return Task.FromResult<(IReadOnlyList<Mod>, DependencyAnalysisResult)>(
                (updated, new DependencyAnalysisResult())
            );
        }
    }

    private sealed class FakeModBackupService(IFileSystem fileSystem) : IModBackupService
    {
        public List<ModBackupEntry> Backups { get; set; } = [];
        public List<(ModBackupEntry Backup, string SptPath)> RestoreCalls { get; } = [];
        public List<(Mod Mod, string SptPath, IReadOnlyList<string> RelativePaths)> CreateCalls { get; } = [];
        public Func<ModBackupEntry, string, OneOf<Success, BackupRestoreError>>? RestoreHandler { get; set; }
        public Func<
            Mod,
            string,
            IReadOnlyList<string>,
            OneOf<ModBackupEntry, BackupRestoreError>
        >? CreateHandler { get; set; }

        public Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
            Mod mod,
            string sptPath,
            IReadOnlyList<string> relativePathsToBackup,
            CancellationToken cancellationToken = default
        )
        {
            CreateCalls.Add((mod, sptPath, relativePathsToBackup));
            if (CreateHandler is not null)
            {
                return Task.FromResult(CreateHandler(mod, sptPath, relativePathsToBackup));
            }

            return Task.FromResult<OneOf<ModBackupEntry, BackupRestoreError>>(
                new ModBackupEntry(
                    $"backup-{mod.DisplayName}.zip",
                    mod.Api.ApiModId,
                    mod.DisplayName,
                    mod.Local.LocalVersion,
                    DateTimeOffset.UtcNow,
                    relativePathsToBackup
                )
            );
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
            IEnumerable<ModBackupEntry> query = Backups;
            if (!string.IsNullOrWhiteSpace(sptPath))
            {
                query = query.Where(b =>
                    string.IsNullOrWhiteSpace(b.SptPath)
                    || CheckModsExtended.Services.Utils.ModPathUtils.ArePathsEquivalent(b.SptPath, sptPath)
                );
            }

            if (string.IsNullOrWhiteSpace(modIdOrName))
            {
                return Task.FromResult<IReadOnlyList<ModBackupEntry>>(query.ToList());
            }

            var exact = query
                .Where(b =>
                    (b.ApiModId.HasValue && b.ApiModId.Value.ToString() == modIdOrName)
                    || string.Equals(b.ModName, modIdOrName, StringComparison.OrdinalIgnoreCase)
                )
                .ToList();

            var filtered =
                exact.Count > 0
                    ? exact
                    : query.Where(b => b.ModName.Contains(modIdOrName, StringComparison.OrdinalIgnoreCase)).ToList();

            return Task.FromResult<IReadOnlyList<ModBackupEntry>>(filtered);
        }

        public Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
            ModBackupEntry backup,
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            RestoreCalls.Add((backup, sptPath));
            if (RestoreHandler is not null)
            {
                return Task.FromResult(RestoreHandler(backup, sptPath));
            }

            return Task.FromResult<OneOf<Success, BackupRestoreError>>(new Success());
        }

        public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
        {
            return ModBackupService.CollectModRelativePathsCore(mod, sptPath, fileSystem);
        }
    }
}
