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
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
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
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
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
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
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
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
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
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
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
        Assert.Equal(1, progressTracker.StartNewRunCallCount);
        Assert.Equal(1, progressTracker.CompleteRunCallCount);
        Assert.True(progressTracker.IsCurrentRunCompleted);
        Assert.Equal(WebScanPhase.Updating, progressTracker.LastReportedPhase);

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
        var cacheService = new FakeScanCacheService();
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
                services.AddSingleton<IScanCacheService>(cacheService);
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
                services.AddSingleton<IScanCacheService>(new FakeScanCacheService());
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

    [Fact]
    public async Task Install_updates_clears_dependency_changes_and_suppression_metadata()
    {
        var mod = CreateTestMod("DepMod", apiModId: 303, guid: "com.author.dep", localVersion: "1.0.0") with
        {
            Update = new ModUpdateState
            {
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/dep.zip",
                UpdateStatus = UpdateStatus.UpdateAvailable,
                UpdateSuppressed = false,
                UpdateSuppressedSource = IgnoreSource.User,
                UpdateDependencyChanges = new UpdateDependencyDelta(
                    [
                        new DependencyChange
                        {
                            ModId = 999,
                            Slug = "lib",
                            Guid = "com.test.lib",
                            Name = "LibMod",
                            RecommendedVersion = "1.0.0",
                            InstallState = DependencyInstallState.NotInstalled,
                        },
                    ],
                    []
                ),
            },
        };
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], [], new SemanticVersioning.Version("4.0.0"));
        var cacheService = new FakeScanCacheService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\Games\SPT" };
        var fakeInstaller = new FakeModInstallerService();
        var progressTracker = new FakeWebProgressTracker();
        var launcher = new TestBrowserLauncher();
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
                new UpdateModsRequest(ModIds: [303]),
                CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
            );

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var updated = Assert.Single(pendingState.Mods);
            Assert.Null(updated.Update.UpdateDependencyChanges);
            Assert.False(updated.Update.UpdateSuppressed);
            Assert.Null(updated.Update.UpdateSuppressedSource);
            Assert.Equal(1, progressTracker.StartNewRunCallCount);
            Assert.Equal(WebScanPhase.Updating, progressTracker.LastReportedPhase);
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
    public async Task Install_updates_hydrates_empty_pending_state_from_cache_on_warm_start()
    {
        var sptPath = @"C:\SPT_WarmUpdate";
        var pendingState = new PendingScanState();
        var cacheService = new FakeScanCacheService();
        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow,
                sptPath,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 303,
                            Name: "WarmMod",
                            LocalName: "WarmMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "1.2.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: "https://forge.sp-tarkov.com/dl/303.zip",
                            LocalGuid: "com.test.warmmod"
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) };
        var fakeInstaller = new FakeModInstallerService();
        var progressTracker = new FakeWebProgressTracker();
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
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
                new UpdateModsRequest(ModIds: [303]),
                CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
            );

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var call = Assert.Single(fakeInstaller.Calls);
            Assert.Equal("WarmMod", call.Mod.DisplayName);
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
    public async Task Install_updates_and_set_spt_path_serialize_under_workspace_lock()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "cme_lock_test_" + Guid.NewGuid().ToString("N"));
        var sptPathA = Path.Combine(tempRoot, "SPT_A");
        var sptPathB = Path.Combine(tempRoot, "SPT_B");
        Directory.CreateDirectory(sptPathA);
        Directory.CreateDirectory(sptPathB);

        var mod = CreateTestMod("LockedMod", apiModId: 505);
        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], []);
        var cacheService = new FakeScanCacheService();
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) };
        var progressTracker = new FakeWebProgressTracker();
        var installStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseInstall = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingInstaller = new BlockingModInstallerService(installStarted, releaseInstall);
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [sptPathA],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IModInstallerService>(blockingInstaller);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var installTask = client.PostAsJsonAsync(
                $"{url}/api/updates/install",
                new UpdateModsRequest(ModIds: [505]),
                CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
            );

            await installStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Start path switch while install holds WorkspaceLock
            var switchTask = client.PostAsJsonAsync(
                $"{url}/api/system/path",
                new SetSptPathRequest(sptPathB),
                CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
            );

            // Path switch must NOT complete while install is still running
            await Task.Delay(80);
            Assert.False(switchTask.IsCompleted);

            releaseInstall.SetResult(true);

            var installResp = await installTask;
            var switchResp = await switchTask;
            Assert.Equal(HttpStatusCode.OK, installResp.StatusCode);
            Assert.Equal(HttpStatusCode.OK, switchResp.StatusCode);
            Assert.NotNull(cacheService.SavedRecord);
            Assert.Equal(sptPathA, cacheService.SavedRecord!.SptPath);
            Assert.Empty(pendingState.Mods);
        }
        finally
        {
            releaseInstall.TrySetResult(true);
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Fact]
    public async Task Install_updates_preserves_local_version_on_unbumped_warning_and_reruns_dependency_analysis()
    {
        var unbumpedMod = CreateTestMod(
            "UnbumpedMod",
            apiModId: 301,
            guid: "com.test.unbumped",
            localVersion: "1.0.0",
            latestVersion: "1.1.0"
        );
        var normalMod = CreateTestMod(
            "NormalMod",
            apiModId: 302,
            guid: "com.test.normal",
            localVersion: "1.0.0",
            latestVersion: "1.2.0"
        );
        var pendingState = new PendingScanState();
        pendingState.UpdateState([unbumpedMod, normalMod], [], new SemanticVersioning.Version(4, 0, 0));

        var dependencyCalls = 0;
        var depService = new RecordingDependencyService(mods =>
        {
            dependencyCalls++;
            return mods.ToList();
        });
        var fakeInstaller = new FakeModInstallerService
        {
            ResultFactory = m => new ModInstallResult(
                ModName: m.DisplayName,
                ApiModId: m.Api.ApiModId,
                OldVersion: m.Local.LocalVersion,
                NewVersion: m.Update.LatestVersion ?? "1.1.0",
                Success: true,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: m.Api.ApiModId == 301,
                ErrorMessage: null,
                BackupPath: "backups/test.zip",
                ConfigNotices: []
            ),
        };
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IModInstallerService>(fakeInstaller);
                services.AddSingleton<IModDependencyService>(depService);
                services.AddSingleton<IWebProgressTracker>(new FakeWebProgressTracker());
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/updates/install",
                new UpdateModsRequest(ModIds: [301, 302]),
                CheckModsExtendedJsonSerializerContext.Default.UpdateModsRequest
            );

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, dependencyCalls);

            var stateUnbumped = pendingState.Mods.First(m => m.Api.ApiModId == 301);
            Assert.Equal("1.0.0", stateUnbumped.Local.LocalVersion);
            Assert.Equal(UpdateStatus.UpdateAvailable, stateUnbumped.Update.UpdateStatus);

            var stateNormal = pendingState.Mods.First(m => m.Api.ApiModId == 302);
            Assert.Equal("1.2.0", stateNormal.Local.LocalVersion);
            Assert.Equal(UpdateStatus.UpToDate, stateNormal.Update.UpdateStatus);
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

    private sealed class RecordingDependencyService(Func<IEnumerable<Mod>, IReadOnlyList<Mod>> onAnalyze)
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
            return Task.FromResult((onAnalyze(mods), new DependencyAnalysisResult()));
        }
    }

    private sealed class BlockingModInstallerService(
        TaskCompletionSource<bool> started,
        TaskCompletionSource<bool> release
    ) : IModInstallerService
    {
        public async Task<ModInstallResult> InstallModUpdateAsync(
            Mod mod,
            string sptPath,
            ModInstallOptions options,
            CancellationToken cancellationToken = default
        )
        {
            started.TrySetResult(true);
            await release.Task.WaitAsync(cancellationToken);
            return new ModInstallResult(
                ModName: mod.DisplayName,
                ApiModId: mod.Api.ApiModId,
                OldVersion: mod.Local.LocalVersion,
                NewVersion: mod.Update.LatestVersion ?? "1.1.0",
                Success: true,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: null,
                BackupPath: "backups/locked.zip",
                ConfigNotices: []
            );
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
