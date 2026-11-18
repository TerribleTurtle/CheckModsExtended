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
using CheckModsExtended.Services.UI;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

[Collection("Sequential")]
public sealed class UpdateEndpointsTests
{
    private static Mod CreateTestMod(
        string name = "TestMod",
        int? apiModId = 123,
        string guid = "com.author.testmod",
        string localVersion = "1.0.0",
        string latestVersion = "1.1.0",
        bool updateSuppressed = false,
        UpdateStatus status = UpdateStatus.UpdateAvailable
    )
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = guid,
                FilePath = $"user\\mods\\{name}\\package.json",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = localVersion,
            },
            Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = name },
            Update = new ModUpdateState
            {
                LatestVersion = latestVersion,
                DownloadLink = "https://example.com/download.zip",
                UpdateStatus = status,
                UpdateSuppressed = updateSuppressed,
            },
        };
    }

    [Fact]
    public async Task Plan_updates_returns_planned_actions_and_config_notices()
    {
        var mod = CreateTestMod("AlphaMod", apiModId: 101);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);

        var fakeInstaller = new FakeModInstallerService
        {
            ResultFactory = m => new ModInstallResult(
                ModName: m.DisplayName,
                ApiModId: m.Api.ApiModId,
                OldVersion: m.Local.LocalVersion,
                NewVersion: m.Update.LatestVersion ?? "1.1.0",
                Success: true,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: null,
                BackupPath: null,
                ConfigNotices: [new ConfigDiffNotice("config.json", "config.json.new", ["Key1", "Key2"])],
                PlannedActions: [new PlannedFileAction("src/file.dll", "dest/file.dll", true, false, false)],
                TargetDirectoriesToClean: ["old/dir"]
            ),
        };

        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new UpdateModsRequest(ModIds: [101]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/plan",
            request,
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsResponse
        );

        Assert.NotNull(result);
        var installResult = Assert.Single(result.Results);
        Assert.Equal("AlphaMod", installResult.ModName);
        Assert.True(installResult.Success);

        var action = Assert.Single(installResult.PlannedActions!);
        Assert.Equal("src/file.dll", action.SourceRelativePath);
        Assert.Equal("dest/file.dll", action.TargetAbsolutePath);

        var notice = Assert.Single(installResult.ConfigNotices);
        Assert.Equal("config.json", notice.ConfigRelativePath);
        Assert.Equal(["Key1", "Key2"], notice.AddedKeysOrSections);

        var call = Assert.Single(fakeInstaller.Calls);
        Assert.True(call.Options.DryRun);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Install_updates_single_mod_by_id_filters_correctly()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new UpdateModsRequest(ModIds: [102]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/install",
            request,
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsResponse
        );

        Assert.NotNull(result);
        var installed = Assert.Single(result.Results);
        Assert.Equal("BetaMod", installed.ModName);

        var call = Assert.Single(fakeInstaller.Calls);
        Assert.Equal("BetaMod", call.Mod.DisplayName);
        Assert.False(call.Options.DryRun);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Install_updates_single_mod_by_name_is_case_insensitive()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new UpdateModsRequest(ModNames: ["alphamod"]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/install",
            request,
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsResponse
        );

        Assert.NotNull(result);
        var installed = Assert.Single(result.Results);
        Assert.Equal("AlphaMod", installed.ModName);

        var call = Assert.Single(fakeInstaller.Calls);
        Assert.Equal("AlphaMod", call.Mod.DisplayName);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Install_updates_with_mod_ids_filters_out_non_updatable_mods()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101, status: UpdateStatus.UpdateAvailable);
        var mod2 = CreateTestMod("UpToDateMod", apiModId: 102, status: UpdateStatus.UpToDate);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2], []);

        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new UpdateModsRequest(ModIds: [101, 102]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/install",
            request,
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsResponse
        );

        Assert.NotNull(result);
        var installed = Assert.Single(result.Results);
        Assert.Equal("AlphaMod", installed.ModName);

        var call = Assert.Single(fakeInstaller.Calls);
        Assert.Equal("AlphaMod", call.Mod.DisplayName);

        var updatedAlpha = pendingState.Mods.First(m => m.Api.ApiModId == 101);
        Assert.Equal(UpdateStatus.UpToDate, updatedAlpha.Update.UpdateStatus);
        Assert.Equal(installed.NewVersion, updatedAlpha.Local.LocalVersion);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Install_updates_batch_updates_all_available_non_suppressed_mods()
    {
        var mod1 = CreateTestMod("AlphaMod", apiModId: 101, status: UpdateStatus.UpdateAvailable);
        var mod2 = CreateTestMod("BetaMod", apiModId: 102, status: UpdateStatus.UpdateAvailable);
        var mod3 = CreateTestMod("UpToDateMod", apiModId: 103, status: UpdateStatus.UpToDate);
        var mod4 = CreateTestMod("SuppressedMod", apiModId: 104, updateSuppressed: true);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod1, mod2, mod3, mod4], []);

        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new UpdateModsRequest();
        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/install",
            request,
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsResponse
        );

        Assert.NotNull(result);
        Assert.Equal(2, result.Results.Count);
        Assert.Equal(["AlphaMod", "BetaMod"], result.Results.Select(r => r.ModName).OrderBy(n => n));

        Assert.Equal(2, fakeInstaller.Calls.Count);
        Assert.True(progressTracker.ReportStepCallCount >= 2);
        Assert.Equal("Update", progressTracker.LastReportedPhase);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Updates_returns_bad_request_when_no_scan_state()
    {
        var pendingState = new PendingScanState();
        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/plan",
            new UpdateModsRequest(),
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Updates_returns_bad_request_when_no_matching_mods()
    {
        var mod = CreateTestMod("AlphaMod", apiModId: 101);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);

        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new UpdateModsRequest(ModIds: [99999]);
        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/install",
            request,
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Updates_returns_bad_request_when_spt_path_unresolved()
    {
        var mod = CreateTestMod("AlphaMod", apiModId: 101);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);

        var fakeInitService = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var fakeInstaller = new FakeModInstallerService();
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IInitializationService>(fakeInitService);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsJsonAsync(
            $"{url}/api/updates/plan",
            new UpdateModsRequest(ModIds: [101]),
            CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Install_updates_persists_updated_mod_versions_to_scan_cache_and_skips_blocked_incompatible_mods()
    {
        var compatMod = CreateTestMod("CompatMod", apiModId: 101, guid: "com.author.compat", localVersion: "1.0.0") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = "2.1.0",
                LatestVersion = "3.0.0",
                DownloadLink = "https://example.com/compat.zip",
            },
        };
        var blockedCompatMod = CreateTestMod(
            "BlockedMod",
            apiModId: 202,
            guid: "com.author.blocked",
            localVersion: "1.0.0"
        ) with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = "2.1.0",
                LatestVersion = "3.0.0",
                BlockReason = "Blocked by Incompatible Dep",
                DownloadLink = "https://example.com/blocked.zip",
            },
        };

        var pendingState = new PendingScanState();
        pendingState.UpdateState([compatMod, blockedCompatMod], [], new SemanticVersioning.Version("3.11.0"));
        var cacheService = new FakeScanCacheService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var fakeInstaller = new FakeModInstallerService
        {
            ResultFactory = m => new ModInstallResult(
                ModName: m.DisplayName,
                ApiModId: m.Api.ApiModId,
                OldVersion: m.Local.LocalVersion,
                NewVersion: m.Update.CompatibleVersionString ?? m.Update.LatestVersion ?? "2.1.0",
                Success: true,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: null,
                BackupPath: null,
                ConfigNotices: []
            ),
        };
        var launcher = new TestBrowserLauncher();
        var progressTracker = new FakeWebProgressTracker();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [@"C:\Games\SPT"],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/updates/install",
                new UpdateModsRequest(ModIds: [101, 202]),
                CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
            );

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var call = Assert.Single(fakeInstaller.Calls);
            Assert.Equal("CompatMod", call.Mod.DisplayName);
            Assert.NotNull(cacheService.SavedRecord);
            var cachedCompat = cacheService.SavedRecord!.Response.Mods.Single(m => m.Id == 101);
            Assert.Equal("2.1.0", cachedCompat.LocalVersion);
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

    private sealed class FakeModInstallerService : IModInstallerService
    {
        public List<(Mod Mod, string SptPath, ModInstallOptions Options)> Calls { get; } = [];
        public Func<Mod, ModInstallResult>? ResultFactory { get; set; }

        public Task<ModInstallResult> InstallModUpdateAsync(
            Mod mod,
            string sptPath,
            ModInstallOptions options,
            CancellationToken cancellationToken = default
        )
        {
            Calls.Add((mod, sptPath, options));
            if (ResultFactory is not null)
            {
                return Task.FromResult(ResultFactory(mod));
            }

            return Task.FromResult(
                new ModInstallResult(
                    ModName: mod.DisplayName,
                    ApiModId: mod.Api.ApiModId,
                    OldVersion: mod.Local.LocalVersion,
                    NewVersion: mod.Update.LatestVersion ?? "1.1.0",
                    Success: true,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: null,
                    BackupPath: "backups/test.zip",
                    ConfigNotices: []
                )
            );
        }
    }
}
