using System.Collections.Generic;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModLookupStrategyTests
{
    [Fact]
    public async Task LookupModAsync_WhenGuidMatches_ReturnsMatchAnd100Confidence()
    {
        // Arrange
        var fakeClient = new FakeModSearchClient();
        var expectedResult = new ModSearchResult(1, null, "Test Mod", "slug", null, null, 0, null, null, null, null);
        fakeClient.OnGetModByGuid = guid =>
        {
            if (guid == "test.guid")
            {
                return expectedResult;
            }
            return new NoCompatibleVersion(expectedResult);
        };
        var strategy = new ModLookupStrategy(fakeClient);
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test.guid",
                LocalName = "Test",
                FilePath = "",
                LocalAuthor = "",
                IsServerMod = false,
                LocalVersion = "1.0",
            },
        };
        var sptVersion = new SemanticVersioning.Version("3.9.0");

        // Act
        var result = await strategy.LookupModAsync(mod, sptVersion);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(expectedResult, result!.Value.Match);
        Assert.Equal(100, result.Value.ConfidenceScore);
    }

    [Fact]
    public async Task LookupModAsync_WhenSearchHasExactNameMatch_ReturnsMatchAnd100Confidence()
    {
        // Arrange
        var fakeClient = new FakeModSearchClient();
        var expectedResult = new ModSearchResult(1, null, "Test Mod", "slug", null, null, 0, null, null, null, null);
        fakeClient.OnSearch = term =>
        {
            if (term == "Test Mod")
            {
                return new List<ModSearchResult> { expectedResult };
            }
            return new List<ModSearchResult>();
        };
        var strategy = new ModLookupStrategy(fakeClient);
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "unmatched.guid",
                LocalName = "Test Mod",
                FilePath = "",
                LocalAuthor = "",
                IsServerMod = false,
                LocalVersion = "1.0",
            },
        };
        var sptVersion = new SemanticVersioning.Version("3.9.0");

        // Act
        var result = await strategy.LookupModAsync(mod, sptVersion);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(expectedResult, result!.Value.Match);
        Assert.Equal(100, result.Value.ConfidenceScore);
    }

    [Fact]
    public async Task LookupModAsync_WhenGuidAndFilteredSearchMiss_FallsBackToUnfilteredSearch()
    {
        // Arrange
        var fakeClient = new FakeModSearchClient();
        var expectedResult = new ModSearchResult(
            1,
            null,
            "SPT4 Mod",
            "spt4-mod",
            null,
            null,
            0,
            null,
            null,
            null,
            null
        );

        fakeClient.OnSearchWithVersion = (term, version) =>
        {
            if (version is not null)
            {
                // Filtered search returns empty (no compatible version for 4.1.0)
                return new List<ModSearchResult>();
            }

            // Unfiltered search returns the mod (which only exists for 4.0)
            if (term == "SPT4 Mod")
            {
                return new List<ModSearchResult> { expectedResult };
            }

            return new List<ModSearchResult>();
        };

        var strategy = new ModLookupStrategy(fakeClient);
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "missing.guid",
                LocalName = "SPT4 Mod",
                FilePath = "",
                LocalAuthor = "",
                IsServerMod = false,
                LocalVersion = "1.0",
            },
        };
        var sptVersion = new SemanticVersioning.Version("4.1.0");

        // Act
        var result = await strategy.LookupModAsync(mod, sptVersion);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(expectedResult, result!.Value.Match);
        Assert.Equal(100, result.Value.ConfidenceScore);
    }

    [Fact]
    public async Task LookupModAsync_WhenGuidIsIncompatible_ReturnsIncompatibleGuidMatchWithoutUnfilteredSearch()
    {
        // Arrange
        var fakeClient = new FakeModSearchClient();
        var guidMod = new ModSearchResult(
            1,
            null,
            "Guid Mod",
            "guid-mod",
            null,
            null,
            0,
            null,
            null,
            null,
            null,
            "test.guid"
        );
        var fallbackMod = new ModSearchResult(
            2,
            null,
            "Local Name",
            "local-name",
            null,
            null,
            0,
            null,
            null,
            null,
            null
        );

        fakeClient.OnGetModByGuid = guid =>
        {
            return new NoCompatibleVersion(guidMod);
        };

        var unfilteredSearchCalled = false;
        fakeClient.OnSearchWithVersion = (term, version) =>
        {
            if (version is null)
            {
                unfilteredSearchCalled = true;
                return new List<ModSearchResult> { fallbackMod };
            }

            return new List<ModSearchResult>();
        };

        var strategy = new ModLookupStrategy(fakeClient);
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test.guid",
                LocalName = "Local Name",
                FilePath = "",
                LocalAuthor = "",
                IsServerMod = false,
                LocalVersion = "1.0",
            },
        };
        var sptVersion = new SemanticVersioning.Version("4.1.0");

        // Act
        var result = await strategy.LookupModAsync(mod, sptVersion);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(guidMod, result!.Value.Match);
        Assert.Equal(100, result.Value.ConfidenceScore);
        Assert.False(unfilteredSearchCalled);
    }
}
