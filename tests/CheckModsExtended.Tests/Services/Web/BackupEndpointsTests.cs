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
using Microsoft.Extensions.DependencyInjection;
using OneOf;
using OneOf.Types;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

[Collection("Sequential")]
public sealed class BackupEndpointsTests
{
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
        var fakeBackup = new FakeModBackupService { Backups = [backup1, backup2] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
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
        var fakeBackup = new FakeModBackupService { Backups = [backup1, backup2] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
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
        var fakeBackup = new FakeModBackupService { Backups = [backup] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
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
        var fakeBackup = new FakeModBackupService { Backups = [older, newer] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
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
        var fakeBackup = new FakeModBackupService { Backups = [] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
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
        var fakeBackup = new FakeModBackupService { Backups = [] };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IModBackupService>(fakeBackup);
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
        var fakeBackup = new FakeModBackupService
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
        var fakeBackup = new FakeModBackupService { Backups = [backup] };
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
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeBackup = new FakeModBackupService();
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
        Assert.Single(result.Created);
        Assert.Equal("AlphaMod", result.Created[0].ModName);
        Assert.Empty(result.Errors);

        var call = Assert.Single(fakeBackup.CreateCalls);
        Assert.Equal("AlphaMod", call.Mod.DisplayName);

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

        var fakeBackup = new FakeModBackupService();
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

        var fakeBackup = new FakeModBackupService();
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

        var fakeBackup = new FakeModBackupService();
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

        var fakeBackup = new FakeModBackupService();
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

        var fakeBackup = new FakeModBackupService();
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

        var fakeBackup = new FakeModBackupService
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

    private sealed class FakeModBackupService : IModBackupService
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
            if (string.IsNullOrWhiteSpace(modIdOrName))
            {
                return Task.FromResult<IReadOnlyList<ModBackupEntry>>(Backups);
            }

            var filtered = Backups
                .Where(b =>
                    (b.ApiModId.HasValue && b.ApiModId.Value.ToString() == modIdOrName)
                    || string.Equals(b.ModName, modIdOrName, StringComparison.OrdinalIgnoreCase)
                )
                .ToList();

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
    }
}
