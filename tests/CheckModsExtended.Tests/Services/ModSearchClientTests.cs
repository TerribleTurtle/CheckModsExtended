using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Decorators;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SemanticVersioning;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModSearchClientTests
{
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private sealed class RecordingHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static ModSearchClient CreateClient(HttpStatusCode status, string body)
    {
        var options = Options.Create(new ForgeApiOptions { BaseUrl = "https://example.test/" });
        var httpClient = new HttpClient(new StubHandler(status, body));
        var apiClient = new ForgeApiClient(httpClient, NullLogger<ForgeApiClient>.Instance);
        return new ModSearchClient(apiClient, options, NullLogger<ModSearchClient>.Instance);
    }

    [Fact]
    public async Task SearchModsAsync_ReturnsMods_OnSuccess()
    {
        var body = @"{""success"":true,""data"":[{""name"":""TestMod"",""slug"":""test-slug"",""versions"":[]}]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var result = await client.SearchModsAsync("TestMod", sptVersion);

        Assert.True(result.IsT0);
        Assert.Single(result.AsT0);
        Assert.Equal("test-slug", result.AsT0[0].Slug);
    }

    [Fact]
    public async Task SearchModsAsync_WithoutSptVersion_OmitsSptVersionFilterFromUrl()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, @"{""success"":true,""data"":[]}");
        var options = Options.Create(new ForgeApiOptions { BaseUrl = "https://example.test/" });
        var httpClient = new HttpClient(handler);
        var apiClient = new ForgeApiClient(httpClient, NullLogger<ForgeApiClient>.Instance);
        var client = new ModSearchClient(apiClient, options, NullLogger<ModSearchClient>.Instance);

        var result = await client.SearchModsAsync("TestMod", null);

        Assert.True(result.IsT0);
        Assert.NotNull(handler.LastRequest);
        var url = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains("query=Test Mod", url);
        Assert.DoesNotContain("filter[spt_version]", url);
    }

    [Fact]
    public async Task PrefetchModsByGuidsAsync_IsNoOp_AndSendsNoHttpRequests()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, @"{""success"":true,""data"":[]}");
        var options = Options.Create(new ForgeApiOptions { BaseUrl = "https://example.test/" });
        var httpClient = new HttpClient(handler);
        var apiClient = new ForgeApiClient(httpClient, NullLogger<ForgeApiClient>.Instance);
        var client = new ModSearchClient(apiClient, options, NullLogger<ModSearchClient>.Instance);

        await client.PrefetchModsByGuidsAsync(
            ["com.mod.one", "com.mod.two"],
            SemanticVersioning.Version.Parse("3.8.0")
        );

        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task CachedModSearchClient_PairedServerAndClientLookup_HitsForgeOncePerQuery()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var searchCallCount = 0;
        var expected = new ModSearchResult(42, null, "Paired Mod", "paired-mod", null, null, 0, null, null, null, null);
        var inner = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ =>
            {
                searchCallCount++;
                return new System.Collections.Generic.List<ModSearchResult> { expected };
            },
        };
        var cachedClient = new CachedModSearchClient(inner, cache, NullLogger<CachedModSearchClient>.Instance);
        var strategy = new ModLookupStrategy(cachedClient);
        var sptVersion = SemanticVersioning.Version.Parse("4.0.0");

        var serverMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.test.server",
                LocalName = "Paired Mod",
                FilePath = "user/mods/PairedMod/package.json",
                LocalAuthor = "Author",
                IsServerMod = true,
                LocalVersion = "1.0.0",
            },
        };
        var clientMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.test.client",
                LocalName = "Paired Mod",
                FilePath = "BepInEx/plugins/PairedMod.dll",
                LocalAuthor = "Author",
                IsServerMod = false,
                LocalVersion = "1.0.0",
            },
        };

        var serverMatch = await strategy.LookupModAsync(serverMod, sptVersion);
        var clientMatch = await strategy.LookupModAsync(clientMod, sptVersion);

        Assert.NotNull(serverMatch);
        Assert.NotNull(clientMatch);
        Assert.Equal(42, serverMatch!.Value.Match.Id);
        Assert.Equal(42, clientMatch!.Value.Match.Id);
        Assert.Equal(1, searchCallCount);
    }

    [Fact]
    public async Task CachedModSearchClient_PrefetchModsByGuidsAsync_WarmsGuidLookupCache()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var guidLookups = 0;
        var expected = new ModSearchResult(77, null, "Cached Mod", "cached-mod", null, null, 0, null, null, null, null);
        var inner = new FakeModSearchClient
        {
            OnGetModByGuid = _ =>
            {
                guidLookups++;
                return expected;
            },
        };
        var cachedClient = new CachedModSearchClient(inner, cache, NullLogger<CachedModSearchClient>.Instance);
        var sptVersion = SemanticVersioning.Version.Parse("4.0.0");

        await cachedClient.PrefetchModsByGuidsAsync(["com.test.cached"], sptVersion);
        var single = await cachedClient.GetModByGuidAsync("com.test.cached", sptVersion);

        Assert.True(single.IsT0);
        Assert.Equal(77, single.AsT0.Id);
        Assert.Equal(1, guidLookups);
    }

    [Fact]
    public async Task CachedModSearchClient_GetModsByGuidsAsync_ThrowsWhenCancelledOnFastPaths()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var expected = new ModSearchResult(77, null, "Cached Mod", "cached-mod", null, null, 0, null, null, null, null);
        var inner = new FakeModSearchClient { OnGetModByGuid = _ => expected };
        var cachedClient = new CachedModSearchClient(inner, cache, NullLogger<CachedModSearchClient>.Instance);
        var sptVersion = SemanticVersioning.Version.Parse("4.0.0");

        await cachedClient.PrefetchModsByGuidsAsync(["com.test.cached"], sptVersion);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cachedClient.GetModsByGuidsAsync(["com.test.cached"], sptVersion, cts.Token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cachedClient.GetModsByGuidsAsync([], sptVersion, cts.Token)
        );
    }

    [Fact]
    public async Task GetModByIdAsync_ReturnsMod_OnSuccess()
    {
        var body = @"{""success"":true,""data"":{""name"":""TestMod"",""slug"":""test-slug"",""versions"":[]}}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var result = await client.GetModByIdAsync(1);

        Assert.True(result.IsT0);
        Assert.Equal("test-slug", result.AsT0.Slug);
    }

    [Fact]
    public async Task GetModByIdAsync_ReturnsInvalidInput_OnInvalidId()
    {
        var client = CreateClient(HttpStatusCode.OK, "{}");
        var result = await client.GetModByIdAsync(0);

        Assert.True(result.IsT2);
    }

    [Fact]
    public async Task GetModByGuidAsync_ReturnsMod_OnSuccess()
    {
        var body =
            @"{""success"":true,""data"":[{""name"":""TestMod"",""slug"":""test-slug"",""versions"":[{""version"":""1.0.0"", ""spt_version_constraint"":""3.8.0""}]}]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var result = await client.GetModByGuidAsync("test-slug", sptVersion);

        Assert.True(result.IsT0);
        Assert.Equal("test-slug", result.AsT0.Slug);
    }

    [Fact]
    public async Task GetModByGuidAsync_ReturnsNoCompatibleVersion()
    {
        var body =
            @"{""success"":true,""data"":[{""name"":""TestMod"",""slug"":""test-slug"",""versions"":[{""version"":""1.0.0"", ""spt_version"":""3.9.0""}]}]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var result = await client.GetModByGuidAsync("test-slug", sptVersion);

        Assert.True(result.IsT2);
    }

    [Fact]
    public async Task GetModByGuidAsync_ReturnsNotFound_WhenEmpty()
    {
        var body = @"{""success"":true,""data"":[]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var result = await client.GetModByGuidAsync("test-slug", sptVersion);

        Assert.True(result.IsT1);
    }

    [Fact]
    public async Task GetModsByGuidsAsync_ReturnsBatchResults_OnSuccess()
    {
        var body =
            @"{""success"":true,""data"":[{""guid"":""com.mod.one"",""name"":""ModOne"",""slug"":""mod-one"",""versions"":[{""version"":""1.0.0"",""spt_version_constraint"":""3.8.0""}]},{""guid"":""com.mod.two"",""name"":""ModTwo"",""slug"":""mod-two"",""versions"":[{""version"":""1.0.0"",""spt_version_constraint"":""3.9.0""}]}]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var sptVersion = SemanticVersioning.Version.Parse("3.8.0");
        var result = await client.GetModsByGuidsAsync(["com.mod.one", "com.mod.two", "com.mod.missing"], sptVersion);

        Assert.True(result.IsT0);
        var map = result.AsT0;
        Assert.True(map["com.mod.one"].IsT0);
        Assert.Equal("mod-one", map["com.mod.one"].AsT0.Slug);
        Assert.True(map["com.mod.two"].IsT2);
        Assert.True(map["com.mod.missing"].IsT1);
    }

    private sealed class SequenceHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<string> RequestedUrls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestedUrls.Add(request.RequestUri!.ToString());
            return Task.FromResult(responder(request));
        }
    }

    [Fact]
    public async Task GetModByGuidAsync_prefers_compatible_match_over_earlier_incompatible_duplicate()
    {
        var body =
            @"{""success"":true,""data"":[{""id"":1,""guid"":""com.dup.mod"",""name"":""OldMod"",""slug"":""old-mod"",""versions"":[{""version"":""1.0.0"",""spt_version_constraint"":""~3.8.0""}]},{""id"":2,""guid"":""com.dup.mod"",""name"":""NewMod"",""slug"":""new-mod"",""versions"":[{""version"":""2.0.0"",""spt_version_constraint"":""~4.0.0""}]}]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var result = await client.GetModByGuidAsync("com.dup.mod", SemanticVersioning.Version.Parse("4.0.0"));

        Assert.True(result.IsT0);
        Assert.Equal(2, result.AsT0.Id);
        Assert.Equal("new-mod", result.AsT0.Slug);
    }

    [Fact]
    public async Task GetModsByGuidsAsync_prefers_compatible_match_over_later_incompatible_duplicate()
    {
        var body =
            @"{""success"":true,""data"":[{""id"":10,""guid"":""com.dup.mod"",""name"":""GoodMod"",""slug"":""good-mod"",""versions"":[{""version"":""2.0.0"",""spt_version_constraint"":""~4.0.0""}]},{""id"":11,""guid"":""com.dup.mod"",""name"":""OldDup"",""slug"":""old-dup"",""versions"":[{""version"":""1.0.0"",""spt_version_constraint"":""~3.8.0""}]}]}";
        var client = CreateClient(HttpStatusCode.OK, body);

        var result = await client.GetModsByGuidsAsync(["com.dup.mod"], SemanticVersioning.Version.Parse("4.0.0"));

        Assert.True(result.IsT0);
        Assert.True(result.AsT0["com.dup.mod"].IsT0);
        Assert.Equal(10, result.AsT0["com.dup.mod"].AsT0.Id);
    }

    [Fact]
    public async Task GetModsByGuidsAsync_splits_batches_and_paginates_when_page_is_full()
    {
        var guids = Enumerable.Range(1, 30).Select(i => $"com.mod.g{i}").ToList();
        var handler = new SequenceHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("com.mod.g1") && !url.Contains("page=2"))
            {
                // Return 50 entries (25 requested + 25 duplicates) to trigger page=2 pagination
                var items = Enumerable
                    .Range(1, 50)
                    .Select(i =>
                        $@"{{""id"":{i},""guid"":""com.mod.g{((i - 1) % 24) + 1}"",""name"":""Mod{i}"",""slug"":""mod-{i}"",""versions"":[{{""version"":""1.0.0"",""spt_version_constraint"":""~4.0.0""}}]}}"
                    );
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($@"{{""success"":true,""data"":[{string.Join(",", items)}]}}"),
                };
            }

            if (url.Contains("page=2"))
            {
                var body =
                    @"{""success"":true,""data"":[{""id"":51,""guid"":""com.mod.g25"",""name"":""Mod25"",""slug"":""mod-25"",""versions"":[{""version"":""1.0.0"",""spt_version_constraint"":""~4.0.0""}]}]}";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
            }

            var secondChunk = Enumerable
                .Range(26, 5)
                .Select(i =>
                    $@"{{""id"":{100 + i},""guid"":""com.mod.g{i}"",""name"":""Mod{i}"",""slug"":""mod-{i}"",""versions"":[{{""version"":""1.0.0"",""spt_version_constraint"":""~4.0.0""}}]}}"
                );
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($@"{{""success"":true,""data"":[{string.Join(",", secondChunk)}]}}"),
            };
        });

        var options = Options.Create(new ForgeApiOptions { BaseUrl = "https://example.test/" });
        var apiClient = new ForgeApiClient(new HttpClient(handler), NullLogger<ForgeApiClient>.Instance);
        var client = new ModSearchClient(apiClient, options, NullLogger<ModSearchClient>.Instance);

        var result = await client.GetModsByGuidsAsync(guids, SemanticVersioning.Version.Parse("4.0.0"));

        Assert.True(result.IsT0);
        Assert.Equal(3, handler.RequestedUrls.Count);
        Assert.Contains(handler.RequestedUrls, u => u.Contains("page=2"));
        Assert.True(result.AsT0["com.mod.g25"].IsT0);
        Assert.True(result.AsT0["com.mod.g30"].IsT0);
    }
}
