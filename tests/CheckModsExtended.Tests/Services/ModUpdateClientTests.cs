using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Decorators;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SemanticVersioning;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModUpdateClientTests
{
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<Uri> RequestedUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.RequestUri is not null)
            {
                RequestedUris.Add(request.RequestUri);
            }

            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static (ModUpdateClient Client, StubHandler Handler) CreateClientWithHandler(
        HttpStatusCode status,
        string body
    )
    {
        var options = Options.Create(new ForgeApiOptions { BaseUrl = "https://example.test/" });
        var handler = new StubHandler(status, body);
        var httpClient = new HttpClient(handler);
        var apiClient = new ForgeApiClient(httpClient, NullLogger<ForgeApiClient>.Instance);
        return (new ModUpdateClient(apiClient, options, NullLogger<ModUpdateClient>.Instance), handler);
    }

    private static ModUpdateClient CreateClient(HttpStatusCode status, string body)
    {
        return CreateClientWithHandler(status, body).Client;
    }

    [Fact]
    public async Task GetModUpdatesAsync_ReturnsData_OnSuccess()
    {
        var body =
            @"{""success"":true,""data"":{""updates"":[{""current_version"":{""mod_id"":1,""version"":""1.0.0""}}]}}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var mods = new List<(int, string)> { (1, "1.0.0") };
        var result = await client.GetModUpdatesAsync(mods, sptVersion);

        Assert.True(result.IsT0);
        Assert.Single(result.AsT0.SafeToUpdate!);
    }

    [Fact]
    public async Task GetModUpdatesAsync_ReturnsNotFound_WhenNoModsProvided()
    {
        var client = CreateClient(HttpStatusCode.OK, "{}");
        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var mods = new List<(int, string)>();
        var result = await client.GetModUpdatesAsync(mods, sptVersion);

        Assert.True(result.IsT1);
    }

    [Fact]
    public async Task GetModDependenciesAsync_ReturnsDependencies_OnSuccess()
    {
        var body =
            @"{""success"":true,""data"":{""1:1.0.0"":[{""id"":2,""guid"":""com.test.dep"",""name"":""Dep"",""slug"":""dep"",""conflict"":false,""dependencies"":[]}]}}";
        var (client, handler) = CreateClientWithHandler(HttpStatusCode.OK, body);

        var mods = new List<(string, string)> { ("1", "1.0.0") };
        var sptVersion = SemanticVersioning.Version.Parse("4.0.13");
        var result = await client.GetModDependenciesAsync(mods, sptVersion);

        Assert.True(result.IsT0);
        Assert.Single(result.AsT0);
        Assert.Single(result.AsT0["1:1.0.0"]);
        var requestedUri = Assert.Single(handler.RequestedUris);
        Assert.Contains("spt_version=4.0.13", requestedUri.Query);
        Assert.Contains("1.0.0", requestedUri.Query);
    }

    [Fact]
    public async Task GetModDependenciesAsync_ReturnsNotFound_WhenNoModsProvided()
    {
        var client = CreateClient(HttpStatusCode.OK, "{}");
        var mods = new List<(string, string)>();
        var result = await client.GetModDependenciesAsync(mods);

        Assert.True(result.IsT1);
    }

    [Fact]
    public async Task GetModDependenciesAsync_ReturnsInvalidSptVersion_WhenNonEmptyModsAndSptVersionIsNull()
    {
        var (client, handler) = CreateClientWithHandler(HttpStatusCode.OK, "{}");
        var mods = new List<(string, string)> { ("1", "1.0.0") };

        var result = await client.GetModDependenciesAsync(mods, null);

        Assert.True(result.IsT2);
        Assert.Empty(handler.RequestedUris);
    }

    [Fact]
    public async Task CachedModUpdateClient_GetModDependenciesAsync_PreservesOrderingAndDoesNotCacheInvalidSptVersion()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var body =
            @"{""success"":true,""data"":{""1:1.0.0"":[{""id"":2,""guid"":""com.test.dep"",""name"":""Dep"",""slug"":""dep"",""conflict"":false,""dependencies"":[]}]}}";
        var (inner, handler) = CreateClientWithHandler(HttpStatusCode.OK, body);
        var cached = new CachedModUpdateClient(inner, cache, NullLogger<CachedModUpdateClient>.Instance);

        var emptyNullSpt = await cached.GetModDependenciesAsync([], null);
        Assert.True(emptyNullSpt.IsT1);

        var nonEmptyNullSpt = await cached.GetModDependenciesAsync([("1", "1.0.0")], null);
        Assert.True(nonEmptyNullSpt.IsT2);
        Assert.Empty(handler.RequestedUris);

        var validSpt = await cached.GetModDependenciesAsync(
            [("1", "1.0.0")],
            SemanticVersioning.Version.Parse("4.0.0")
        );
        Assert.True(validSpt.IsT0);
        Assert.Single(handler.RequestedUris);
    }
}
