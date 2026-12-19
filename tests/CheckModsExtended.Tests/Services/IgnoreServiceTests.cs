using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public class IgnoreServiceTests
{
    [Fact]
    public async Task AddIgnoreAsync_NewIgnore_ReturnsTrueAndSaves()
    {
        var store = new FakeIgnoredUpdateStore();
        var service = new IgnoreService(store);

        var result = await service.AddIgnoreAsync(123, "1.0.0", "1.1.0");

        Assert.True(result);
        var ignores = await store.LoadAsync();
        Assert.Single(ignores);
        Assert.Equal(123, ignores.First().ApiModId);
    }

    [Fact]
    public async Task AddIgnoreAsync_ExistingIgnore_ReturnsFalseAndDoesNotDuplicate()
    {
        var store = new FakeIgnoredUpdateStore();
        await store.SaveAsync(
            new[]
            {
                new IgnoredUpdate(
                    123,
                    "1.0.0",
                    "1.1.0",
                    Source: IgnoreSource.User,
                    DismissedUtc: DateTimeOffset.UtcNow
                ),
            }
        );
        var service = new IgnoreService(store);

        var result = await service.AddIgnoreAsync(123, "1.0.0", "1.1.0");

        Assert.False(result);
        var ignores = await store.LoadAsync();
        Assert.Single(ignores);
    }

    [Fact]
    public async Task RemoveIgnoreAsync_ExistingIgnore_ReturnsCountAndRemoves()
    {
        var store = new FakeIgnoredUpdateStore();
        await store.SaveAsync(
            new[]
            {
                new IgnoredUpdate(
                    123,
                    "1.0.0",
                    "1.1.0",
                    Source: IgnoreSource.User,
                    DismissedUtc: DateTimeOffset.UtcNow
                ),
                new IgnoredUpdate(
                    456,
                    "2.0.0",
                    "2.1.0",
                    Source: IgnoreSource.User,
                    DismissedUtc: DateTimeOffset.UtcNow
                ),
            }
        );
        var service = new IgnoreService(store);

        var result = await service.RemoveIgnoreAsync(123);

        Assert.Equal(1, result);
        var ignores = await store.LoadAsync();
        Assert.Single(ignores);
        Assert.Equal(456, ignores.First().ApiModId);
    }

    [Fact]
    public async Task GetIgnoresAsync_ReturnsIgnoresFromStore()
    {
        var store = new FakeIgnoredUpdateStore();
        await store.SaveAsync(
            new[]
            {
                new IgnoredUpdate(
                    123,
                    "1.0.0",
                    "1.1.0",
                    Source: IgnoreSource.User,
                    DismissedUtc: DateTimeOffset.UtcNow
                ),
            }
        );
        var service = new IgnoreService(store);

        var result = await service.GetIgnoresAsync();

        Assert.Single(result);
        Assert.Equal(123, result[0].ApiModId);
    }

    [Fact]
    public async Task AddIgnoreAsync_resolves_mod_name_from_explicit_arg_or_scan_cache_or_mod_search_client()
    {
        var store = new FakeIgnoredUpdateStore();
        var cache = new FakeScanCacheService();
        await cache.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow,
                @"C:\SPT",
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 200,
                            Name: "Cached Mod Name",
                            LocalName: "cachedmod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            LocalGuid: "com.author.cachedmod"
                        ),
                    ],
                    null,
                    "3.11.0"
                )
            )
        );
        var searchClient = new FakeModSearchClient
        {
            OnGetModById = id => new ModSearchResult(
                Id: id,
                HubId: null,
                Name: "API Resolved Mod",
                Slug: "api-resolved-mod",
                Teaser: null,
                Thumbnail: null,
                Downloads: 0,
                SourceCodeLinks: null,
                DetailUrl: null,
                Owner: null,
                Versions: null,
                Guid: "com.author.apimod"
            ),
        };
        var service = new IgnoreService(store, cache, searchClient);

        Assert.True(await service.AddIgnoreAsync(100, "1.0.0", "1.1.0", "Explicit Mod Name", "com.author.explicit"));
        Assert.True(await service.AddIgnoreAsync(200, "1.0.0", "2.0.0"));
        Assert.True(await service.AddIgnoreAsync(300, "1.0.0", "3.0.0"));

        var ignores = await store.LoadAsync();
        Assert.Equal("Explicit Mod Name", ignores.Single(i => i.ApiModId == 100).Name);
        Assert.Equal("Cached Mod Name", ignores.Single(i => i.ApiModId == 200).Name);
        Assert.Equal("com.author.cachedmod", ignores.Single(i => i.ApiModId == 200).Guid);
        Assert.Equal("API Resolved Mod", ignores.Single(i => i.ApiModId == 300).Name);
    }

    [Fact]
    public async Task AddIgnoreAsync_rejects_malformed_entries_without_saving()
    {
        var store = new FakeIgnoredUpdateStore();
        var service = new IgnoreService(store);

        Assert.False(await service.AddIgnoreAsync(0, "1.0.0", "2.0.0"));
        Assert.False(await service.AddIgnoreAsync(-4, "1.0.0", "2.0.0"));
        Assert.False(await service.AddIgnoreAsync(100, "   ", "2.0.0"));
        Assert.False(await service.AddIgnoreAsync(100, "1.0.0", ""));

        var ignores = await store.LoadAsync();
        Assert.Empty(ignores);
    }

    [Fact]
    public async Task Add_and_remove_ignore_sync_scan_cache_ignored_state()
    {
        var store = new FakeIgnoredUpdateStore();
        var cache = new FakeScanCacheService();
        await cache.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow,
                @"C:\SPT",
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 200,
                            Name: "Cached Mod",
                            LocalName: "cachedmod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            IsIgnored: false,
                            IgnoreSource: null
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );
        var service = new IgnoreService(store, cache);

        Assert.True(await service.AddIgnoreAsync(200, "1.0.0", "2.0.0"));
        var afterAdd = await cache.LoadCacheAsync();
        Assert.True(afterAdd!.Response.Mods[0].IsIgnored);
        Assert.Equal("User", afterAdd.Response.Mods[0].IgnoreSource);

        Assert.Equal(1, await service.RemoveIgnoreAsync(200));
        var afterRemove = await cache.LoadCacheAsync();
        Assert.False(afterRemove!.Response.Mods[0].IsIgnored);
        Assert.Null(afterRemove.Response.Mods[0].IgnoreSource);
    }

    [Fact]
    public async Task Add_and_remove_ignore_sync_both_primary_and_per_path_scan_caches_without_overwriting_active_primary_path()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var appDataDir = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "IgnorePerPathSync_" + Guid.NewGuid().ToString("N")
        );
        using var scanCacheService = new ScanCacheService(
            fakeFs,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ScanCacheService>.Instance,
            Microsoft.Extensions.Options.Options.Create(
                new CheckModsExtended.Configuration.AppPaths { AppDataDirectory = appDataDir }
            )
        );

        var pathA = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Games", "SPT_40");
        var pathB = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Games", "SPT_41");

        var modDto = new ModDto(
            Id: 200,
            Name: "Shared Mod",
            LocalName: "sharedmod",
            Author: "Author",
            LocalVersion: "1.0.0",
            LatestVersion: "2.0.0",
            Status: "UpdateAvailable",
            IsServerMod: true,
            ModUrl: null,
            DownloadUrl: null,
            IsIgnored: false,
            IgnoreSource: null
        );

        await scanCacheService.SaveCacheAsync(
            new ScanCacheRecord(DateTimeOffset.UtcNow, pathA, new ScanResponse([modDto], null, "4.0.13"))
        );
        await scanCacheService.SaveCacheAsync(
            new ScanCacheRecord(DateTimeOffset.UtcNow, pathB, new ScanResponse([modDto], null, "4.1.6"))
        );

        var store = new FakeIgnoredUpdateStore();
        var service = new IgnoreService(store, scanCacheService);

        Assert.True(await service.AddIgnoreAsync(200, "1.0.0", "2.0.0"));

        var primaryAfterAdd = await scanCacheService.LoadCacheAsync();
        var pathAAfterAdd = await scanCacheService.LoadCacheForPathAsync(pathA);
        var pathBAfterAdd = await scanCacheService.LoadCacheForPathAsync(pathB);

        Assert.NotNull(primaryAfterAdd);
        Assert.Equal(pathB, primaryAfterAdd!.SptPath);
        Assert.True(primaryAfterAdd.Response.Mods[0].IsIgnored);
        Assert.Equal("User", primaryAfterAdd.Response.Mods[0].IgnoreSource);

        Assert.NotNull(pathAAfterAdd);
        Assert.Equal(pathA, pathAAfterAdd!.SptPath);
        Assert.True(pathAAfterAdd.Response.Mods[0].IsIgnored);
        Assert.Equal("User", pathAAfterAdd.Response.Mods[0].IgnoreSource);

        Assert.NotNull(pathBAfterAdd);
        Assert.True(pathBAfterAdd!.Response.Mods[0].IsIgnored);

        Assert.Equal(1, await service.RemoveIgnoreAsync(200));

        var pathAAfterRemove = await scanCacheService.LoadCacheForPathAsync(pathA);
        var pathBAfterRemove = await scanCacheService.LoadCacheForPathAsync(pathB);

        Assert.False(pathAAfterRemove!.Response.Mods[0].IsIgnored);
        Assert.Null(pathAAfterRemove.Response.Mods[0].IgnoreSource);
        Assert.False(pathBAfterRemove!.Response.Mods[0].IsIgnored);
        Assert.Null(pathBAfterRemove.Response.Mods[0].IgnoreSource);
    }
}
