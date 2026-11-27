using System.Collections.Generic;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using SemanticVersioning;
using Xunit;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Tests.Services;

public sealed class ModResolutionServiceTests
{
    private readonly FakeModSearchClient _forgeApiService = new();
    private readonly ModResolutionService _sut;

    public ModResolutionServiceTests()
    {
        _sut = new ModResolutionService(new ModLookupStrategy(_forgeApiService));
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForModsAsync_matches_by_guid_if_present()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("exact-guid", "TestMod");

        var apiResult = new ModSearchResult(
            1,
            null,
            "Test Mod",
            "test-mod",
            null,
            null,
            0,
            null,
            "url",
            new ModAuthor(1, "Author", null),
            []
        );
        _forgeApiService.OnGetModByGuid = _ => apiResult;

        // Act
        mod = (await _sut.FetchSourceCodeUrlsForModsAsync([mod], sptVersion))[0];

        // Assert
        Assert.True(mod.IsMatched);
        Assert.Equal(1, mod.Api.ApiModId);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForModsAsync_falls_back_to_name_search_and_exact_match()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("unknown", "Exact Name Match");

        // Guid lookup fails
        _forgeApiService.OnGetModByGuid = _ => new NotFound();

        var apiResult = new ModSearchResult(
            2,
            null,
            "Exact Name Match",
            "exact",
            null,
            null,
            0,
            null,
            "url",
            new ModAuthor(1, "Author", null),
            []
        );
        _forgeApiService.OnSearch = _ => new List<ModSearchResult> { apiResult };

        // Act
        mod = (await _sut.FetchSourceCodeUrlsForModsAsync([mod], sptVersion))[0];

        // Assert
        Assert.True(mod.IsMatched);
        Assert.Equal(2, mod.Api.ApiModId);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForModsAsync_falls_back_to_fuzzy_match_above_threshold()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("unknown", "Some Plugin Mod");

        var apiResult = new ModSearchResult(
            3,
            null,
            "Some Plugin Mdo",
            "some",
            null,
            null,
            0,
            null,
            "url",
            new ModAuthor(1, "Author", null),
            []
        );
        _forgeApiService.OnSearch = _ => new List<ModSearchResult> { apiResult };

        // Act
        mod = (await _sut.FetchSourceCodeUrlsForModsAsync([mod], sptVersion))[0];

        // Assert
        Assert.True(mod.IsMatched);
        Assert.Equal(3, mod.Api.ApiModId);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForModsAsync_rejects_fuzzy_match_below_threshold()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("unknown", "Short");

        var apiResult = new ModSearchResult(
            4,
            null,
            "Completely Unrelated Mod Name Here",
            "unrelated",
            null,
            null,
            0,
            null,
            "url",
            new ModAuthor(1, "Author", null),
            []
        );
        _forgeApiService.OnSearch = _ => new List<ModSearchResult> { apiResult };

        // Act
        mod = (await _sut.FetchSourceCodeUrlsForModsAsync([mod], sptVersion))[0];

        // Assert
        Assert.False(mod.IsMatched);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForModsAsync_extracts_url_from_NoCompatibleVersion_fallback()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("outdated-guid", "OutdatedMod");

        var apiResult = new ModSearchResult(
            5,
            null,
            "Outdated Mod",
            "outdated-mod",
            null,
            null,
            0,
            [new SourceCodeLink("https://github.com/outdated/mod", null)],
            null,
            new ModAuthor(1, "Author", null),
            []
        );
        _forgeApiService.OnGetModByGuid = _ => new NoCompatibleVersion(apiResult);

        // Act
        mod = (await _sut.FetchSourceCodeUrlsForModsAsync([mod], sptVersion))[0];

        // Assert
        Assert.True(mod.IsMatched);
        Assert.Equal(5, mod.Api.ApiModId);
        Assert.Equal("https://github.com/outdated/mod", mod.Api.ApiSourceCodeUrl);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForPairedModsAsync_preserves_selected_server_mod_alternate_guids_and_paired_path()
    {
        // Arrange
        var sptVersion = new Version("3.11.0");
        var serverMod = ModFixture.CreateServerMod("com.author.server", "PairedMod") with
        {
            Local = ModFixture.CreateServerMod("com.author.server", "PairedMod").Local with
            {
                FilePath = @"user\mods\PairedMod\package.json",
                PairedComponentPath = @"BepInEx\plugins\PairedMod\PairedMod.dll",
            },
        };
        var clientMod = ModFixture.CreateClientMod("com.author.client", "PairedMod") with
        {
            Local = ModFixture.CreateClientMod("com.author.client", "PairedMod").Local with
            {
                FilePath = @"BepInEx\plugins\PairedMod\PairedMod.dll",
                PairedComponentPath = @"user\mods\PairedMod\package.json",
            },
        };
        // Mirrors ModReconciliationService: SelectedMod gets AlternateGuids via `with`, breaking record `==` with ServerMod
        var selectedMod = serverMod with
        {
            Local = serverMod.Local with { AlternateGuids = ["com.author.client"] },
        };
        var pair = new ModPair
        {
            ServerMod = serverMod,
            ClientMod = clientMod,
            SelectedMod = selectedMod,
            Notes = ["Version mismatch"],
        };

        var apiResult = new ModSearchResult(
            42,
            null,
            "PairedMod",
            "paired-mod",
            null,
            null,
            0,
            [new SourceCodeLink("https://github.com/author/paired", null)],
            "https://sp-mod.com/mod/42/paired-mod",
            new ModAuthor(1, "Author", null),
            []
        );
        _forgeApiService.OnGetModByGuid = g => g == "com.author.server" ? apiResult : new NotFound();

        // Act
        var (updatedPairs, _) = await _sut.FetchSourceCodeUrlsForPairedModsAsync([pair], sptVersion);

        // Assert
        var updatedPair = Assert.Single(updatedPairs);
        Assert.True(updatedPair.SelectedMod.Local.IsServerMod);
        Assert.Equal("com.author.server", updatedPair.SelectedMod.Local.Guid);
        Assert.Contains("com.author.client", updatedPair.SelectedMod.Local.AlternateGuids);
        Assert.Equal(@"BepInEx\plugins\PairedMod\PairedMod.dll", updatedPair.SelectedMod.Local.PairedComponentPath);
        Assert.True(updatedPair.SelectedMod.IsMatched);
        Assert.Equal(42, updatedPair.SelectedMod.Api.ApiModId);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForModsAsync_does_not_apply_api_match_when_confidence_below_name_search_threshold()
    {
        // Arrange
        var sptVersion = new Version("3.11.0");
        var mod = ModFixture.CreateServerMod("unknown", "Custom Mod");
        var stubLookup = new StubModLookupStrategy(
            new ModSearchResult(
                99,
                null,
                "Custom Mod Lite",
                "custom-mod-lite",
                null,
                null,
                0,
                null,
                "https://sp-mod.com/mod/99/custom-mod-lite",
                new ModAuthor(1, "Author", null),
                []
            ),
            confidenceScore: 75
        );
        var sut = new ModResolutionService(stubLookup);

        // Act
        var updated = (await sut.FetchSourceCodeUrlsForModsAsync([mod], sptVersion))[0];

        // Assert
        Assert.False(updated.IsMatched);
        Assert.Null(updated.Api.ApiModId);
    }

    [Fact]
    public async Task FetchSourceCodeUrlsForPairedModsAsync_does_not_apply_api_match_when_confidence_below_name_search_threshold()
    {
        // Arrange
        var sptVersion = new Version("3.11.0");
        var serverMod = ModFixture.CreateServerMod("com.author.server", "Custom Mod");
        var clientMod = ModFixture.CreateClientMod("com.author.client", "Custom Mod");
        var pair = new ModPair
        {
            ServerMod = serverMod,
            ClientMod = clientMod,
            SelectedMod = serverMod with { Local = serverMod.Local with { AlternateGuids = ["com.author.client"] } },
            Notes = ["Note"],
        };
        var stubLookup = new StubModLookupStrategy(
            new ModSearchResult(
                99,
                null,
                "Custom Mod Lite",
                "custom-mod-lite",
                null,
                null,
                0,
                null,
                "https://sp-mod.com/mod/99/custom-mod-lite",
                new ModAuthor(1, "Author", null),
                []
            ),
            confidenceScore: 75
        );
        var sut = new ModResolutionService(stubLookup);

        // Act
        var (updatedPairs, updatedMods) = await sut.FetchSourceCodeUrlsForPairedModsAsync([pair], sptVersion);

        // Assert
        Assert.Empty(updatedMods);
        var updatedPair = Assert.Single(updatedPairs);
        Assert.False(updatedPair.SelectedMod.IsMatched);
        Assert.Null(updatedPair.SelectedMod.Api.ApiModId);
    }

    private sealed class StubModLookupStrategy(ModSearchResult match, int confidenceScore)
        : CheckModsExtended.Services.Interfaces.IModLookupStrategy
    {
        public Task<(ModSearchResult Match, int ConfidenceScore)?> LookupModAsync(
            Mod mod,
            Version sptVersion,
            IReadOnlyList<string>? additionalGuidsToTry = null,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<(ModSearchResult Match, int ConfidenceScore)?>((match, confidenceScore));
        }
    }
}
