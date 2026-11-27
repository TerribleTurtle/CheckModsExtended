using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

[Collection("Sequential")]
public sealed class ConfirmEndpointTests
{
    [Fact]
    public async Task Confirm_accept_matches_guid_case_insensitively()
    {
        var guid = "test-mixed-case-guid";
        var apiModId = 123;
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation(guid, apiModId);
        pendingState.UpdateState([conf.OriginalMod], [conf]);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService();
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        // Request uses uppercase GUID
        var request = new ConfirmMatchRequest(guid.ToUpperInvariant(), true);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var stateMod = pendingState.Mods.First();
        Assert.Equal(ModStatus.Verified, stateMod.Status);
        Assert.Empty(pendingState.PendingConfirmations);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public void Pending_scan_state_guid_operations_are_case_insensitive()
    {
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation("case-guid", 999);
        pendingState.UpdateState([conf.OriginalMod], [conf]);

        Assert.True(pendingState.TryGetConfirmation("CASE-GUID", out var found));
        Assert.NotNull(found);

        Assert.True(pendingState.RemoveConfirmation("CASE-GUID"));
        Assert.Empty(pendingState.PendingConfirmations);

        var updatedMod = conf.OriginalMod.WithApiMatch(
            new ModSearchResult(
                999,
                null,
                "Updated",
                "slug",
                "teaser",
                null,
                1,
                null,
                "url",
                new ModAuthor(1, "A", null),
                null
            )
        );
        pendingState.UpdateMod(updatedMod);
        Assert.Equal(999, pendingState.Mods[0].Api.ApiModId);
    }

    private PendingConfirmation CreateTestConfirmation(string guid, int apiModId)
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = guid,
                LocalName = "Test Mod",
                FilePath = "",
                IsServerMod = false,
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Status = ModStatus.NeedsConfirmation,
        };
        var apiMatch = new ModSearchResult(
            Id: apiModId,
            HubId: null,
            Name: "API Mod",
            Slug: "slug",
            Teaser: "teaser",
            Thumbnail: null,
            Downloads: 100,
            SourceCodeLinks: null,
            DetailUrl: "url",
            Owner: new ModAuthor(0, "Author", null),
            Versions: null
        );
        return new PendingConfirmation(mod, apiMatch, 85);
    }

    [Fact]
    public async Task Confirm_accept_updates_mod_to_verified()
    {
        var guid = "test-guid";
        var apiModId = 123;
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation(guid, apiModId);
        var sptVersion = new SemanticVersioning.Version(3, 9, 0);
        var misplacedReport = new MisplacedModReport(
            [new MisplacedMod(false, "guid-1", "TestMisplaced", "1.0", "path")],
            []
        );
        pendingState.UpdateState([conf.OriginalMod], [conf], sptVersion, misplacedReport);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService
        {
            EnrichedModsToReturn =
            [
                new Mod
                {
                    Local = conf.OriginalMod.Local,
                    Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = "API Mod" },
                    Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate, LatestVersion = "1.0.0" },
                    Status = ModStatus.Verified,
                },
            ],
        };
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService { ValidatedVersion = sptVersion };

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new ConfirmMatchRequest(guid, true);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var returnedModDto = await response.Content.ReadFromJsonAsync<ModDto>(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModDto
        );

        Assert.NotNull(returnedModDto);
        Assert.False(returnedModDto.NeedsConfirmation);
        Assert.Equal(apiModId, returnedModDto.Id);
        Assert.Equal(UpdateStatus.UpToDate.ToString(), returnedModDto.Status);
        Assert.Equal("1.0.0", returnedModDto.LatestVersion);

        Assert.True(enrichmentService.WasCalled);
        Assert.True(updateOrchService.ApplyIgnoredUpdatesCalled);

        var stateMod = pendingState.Mods.First();
        Assert.Equal(ModStatus.Verified, stateMod.Status);
        Assert.Equal(apiModId, stateMod.Api.ApiModId);
        Assert.Equal(UpdateStatus.UpToDate, stateMod.Update.UpdateStatus);

        Assert.NotNull(cacheService.SavedRecord);
        Assert.Equal("3.9.0", cacheService.SavedRecord.Response.SptVersion);
        Assert.NotNull(cacheService.SavedRecord.Response.MisplacedMods);
        Assert.Single(cacheService.SavedRecord.Response.MisplacedMods.WrongFolder);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Confirm_reject_marks_mod_unmatched()
    {
        var guid = "test-guid-reject";
        var apiModId = 456;
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation(guid, apiModId);
        pendingState.UpdateState([conf.OriginalMod], [conf]);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService();
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new ConfirmMatchRequest(guid, false);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var stateMod = pendingState.Mods.First();
        Assert.Equal(ModStatus.NoMatch, stateMod.Status);
        Assert.Null(stateMod.Api.ApiModId);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Confirm_accept_persists_to_confirmed_store()
    {
        var guid = "test-guid-persist";
        var apiModId = 789;
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation(guid, apiModId);
        pendingState.UpdateState([conf.OriginalMod], [conf]);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService();
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new ConfirmMatchRequest(guid, true);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Assert that the store saved it
        Assert.True(confirmedStore.Matches.ContainsKey(guid));
        Assert.Equal(apiModId, confirmedStore.Matches[guid]);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Confirm_unknown_guid_returns_404()
    {
        var pendingState = new PendingScanState();
        pendingState.UpdateState([], []);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService();
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new ConfirmMatchRequest("non-existent-guid", true);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Confirm_accept_resolves_spt_version_from_installation_service_when_state_version_null()
    {
        var guid = "test-guid-fallback";
        var apiModId = 321;
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation(guid, apiModId);
        pendingState.UpdateState([conf.OriginalMod], [conf]); // SptVersion is null

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var fallbackVersion = new SemanticVersioning.Version(3, 8, 3);
        var enrichmentService = new FakeModEnrichmentService
        {
            EnrichedModsToReturn =
            [
                new Mod
                {
                    Local = conf.OriginalMod.Local,
                    Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = "API Mod" },
                    Update = new ModUpdateState
                    {
                        UpdateStatus = UpdateStatus.UpdateAvailable,
                        LatestVersion = "2.0.0",
                    },
                    Status = ModStatus.Verified,
                },
            ],
        };
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService { ValidatedVersion = fallbackVersion };

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new ConfirmMatchRequest(guid, true);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var returnedModDto = await response.Content.ReadFromJsonAsync<ModDto>(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModDto
        );

        Assert.NotNull(returnedModDto);
        Assert.Equal(UpdateStatus.UpdateAvailable.ToString(), returnedModDto.Status);
        Assert.Equal("2.0.0", returnedModDto.LatestVersion);

        Assert.NotNull(cacheService.SavedRecord);
        Assert.Equal("3.8.3", cacheService.SavedRecord.Response.SptVersion);
        Assert.Equal(fallbackVersion, pendingState.SptVersion);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Confirm_accept_when_version_constraint_incompatible_returns_incompatible_status()
    {
        var guid = "test-incompatible-guid";
        var apiModId = 555;
        var pendingState = new PendingScanState();
        var conf = CreateTestConfirmation(guid, apiModId);
        var sptVersion = new SemanticVersioning.Version(4, 1, 0);
        pendingState.UpdateState([conf.OriginalMod], [conf], sptVersion: sptVersion);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService
        {
            EnrichedModsToReturn =
            [
                new Mod
                {
                    Local = conf.OriginalMod.Local with { LocalVersion = "1.0.0" },
                    Api = new ForgeApiMetadata
                    {
                        ApiModId = apiModId,
                        ApiName = "Incompatible API Mod",
                        ApiVersions =
                        [
                            new ModVersion(
                                1,
                                null,
                                "1.0.0",
                                null,
                                "https://download/1.0.0",
                                "~4.0.0",
                                null,
                                0,
                                null,
                                null,
                                null
                            ),
                        ],
                    },
                    Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate, LatestVersion = "1.0.0" },
                    Status = ModStatus.Verified,
                },
            ],
        };
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService { ValidatedVersion = sptVersion };
        var spyCompatibilityService = new SpyCompatibilityValidationService(new CompatibilityValidationService());

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
                services.AddSingleton<ICompatibilityValidationService>(spyCompatibilityService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new ConfirmMatchRequest(guid, true);
        var response = await client.PostAsJsonAsync($"{url}/api/confirm", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var returnedModDto = await response.Content.ReadFromJsonAsync<ModDto>(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModDto
        );

        Assert.NotNull(returnedModDto);
        Assert.True(spyCompatibilityService.Called);
        Assert.Equal("Incompatible", returnedModDto.Status);
        Assert.False(string.IsNullOrWhiteSpace(returnedModDto.IncompatibilityReason));

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Confirm_accept_succeeds_when_hydrated_from_warm_cache()
    {
        var guid = "com.umbigopreto.facetheknightmaskfix";
        var apiModId = 2685;
        var pendingState = new PendingScanState();
        var sptVersion = new SemanticVersioning.Version(4, 0, 13);

        var conf = CreateTestConfirmation(guid, apiModId);
        var cachedDto = conf.OriginalMod.ToDto([conf]);

        var cacheService = new FakeScanCacheService();
        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(DateTimeOffset.UtcNow, null, new ScanResponse([cachedDto], null, "4.0.13", 1))
        );

        var confirmedStore = new FakeConfirmedMatchStore();
        var launcher = new TestBrowserLauncher();
        var enrichmentService = new FakeModEnrichmentService
        {
            EnrichedModsToReturn =
            [
                new Mod
                {
                    Local = new LocalModIdentity
                    {
                        Guid = guid,
                        LocalName = "Face the Knight - Mask Fix",
                        FilePath = "",
                        IsServerMod = true,
                        LocalAuthor = "Flex Wayne",
                        LocalVersion = "2.0.0",
                    },
                    Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = "Knight Mask Fix (4.0+)" },
                    Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate, LatestVersion = "2.0.0" },
                    Status = ModStatus.Verified,
                },
            ],
        };
        var updateOrchService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService { ValidatedVersion = sptVersion };

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        // Warm startup loads /api/cache, then user clicks "Yes, same mod" (/api/confirm)
        var cacheResp = await client.GetAsync($"{url}/api/cache");
        Assert.Equal(HttpStatusCode.OK, cacheResp.StatusCode);

        var confirmResp = await client.PostAsJsonAsync($"{url}/api/confirm", new ConfirmMatchRequest(guid, true));
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);

        var returnedModDto = await confirmResp.Content.ReadFromJsonAsync<ModDto>(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModDto
        );
        Assert.NotNull(returnedModDto);
        Assert.False(returnedModDto.NeedsConfirmation);
        Assert.Equal(apiModId, returnedModDto.Id);
        Assert.Equal("UpToDate", returnedModDto.Status);

        // Verify GET /api/confirmed-matches lists the confirmed link
        var listResp = await client.GetAsync($"{url}/api/confirmed-matches");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var confirmedList = await listResp.Content.ReadFromJsonAsync(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ListConfirmedMatchDto
        );
        Assert.NotNull(confirmedList);
        Assert.Single(confirmedList);
        Assert.Equal(guid, confirmedList[0].LocalGuid);
        Assert.Equal(apiModId, confirmedList[0].ApiModId);

        // Verify POST /api/confirm/unlink removes the link and marks the mod unmatched
        var unlinkResp = await client.PostAsJsonAsync($"{url}/api/confirm/unlink", new UnlinkMatchRequest(guid));
        Assert.Equal(HttpStatusCode.OK, unlinkResp.StatusCode);
        var unlinkedDto = await unlinkResp.Content.ReadFromJsonAsync(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModDto
        );
        Assert.NotNull(unlinkedDto);
        Assert.Null(unlinkedDto.Id);
        Assert.Equal("Unknown", unlinkedDto.Status);
        Assert.Empty(confirmedStore.Matches);

        // Verify Undo re-links the mod using explicit ApiModId even when not in PendingConfirmations
        var relinkResp = await client.PostAsJsonAsync(
            $"{url}/api/confirm",
            new ConfirmMatchRequest(guid, true, apiModId)
        );
        Assert.Equal(HttpStatusCode.OK, relinkResp.StatusCode);
        var relinkedDto = await relinkResp.Content.ReadFromJsonAsync(
            CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ModDto
        );
        Assert.NotNull(relinkedDto);
        Assert.Equal(apiModId, relinkedDto.Id);
        Assert.Equal("UpToDate", relinkedDto.Status);
        Assert.Equal(apiModId, confirmedStore.Matches[guid]);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    private sealed class SpyCompatibilityValidationService(ICompatibilityValidationService inner)
        : ICompatibilityValidationService
    {
        public bool Called { get; private set; }

        public (IReadOnlyList<Mod> UpdatedMods, IReadOnlyList<string> ValidationEvents) CheckModVersionCompatibility(
            IEnumerable<Mod> mods,
            SemanticVersioning.Version sptVersion
        )
        {
            Called = true;
            return inner.CheckModVersionCompatibility(mods, sptVersion);
        }
    }
}
