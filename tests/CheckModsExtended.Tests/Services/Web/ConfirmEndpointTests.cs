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
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

[Collection("Sequential")]
public sealed class ConfirmEndpointTests
{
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
        pendingState.UpdateState([conf.OriginalMod], [conf]);

        var confirmedStore = new FakeConfirmedMatchStore();
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();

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
        Assert.Equal(UpdateStatus.Unknown.ToString(), returnedModDto.Status); // Note: mapper sets status string based on mod.Update.UpdateStatus which defaults to Unknown

        var stateMod = pendingState.Mods.First();
        Assert.Equal(ModStatus.Verified, stateMod.Status);
        Assert.Equal(apiModId, stateMod.Api.ApiModId);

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
}
