using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using SemanticVersioning;
using Xunit;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Tests.Services;

public sealed class ModEnrichmentServiceTests
{
    private readonly FakeModUpdateClient _forgeApiService = new();
    private readonly FakeGitHubReleaseClient _gitHubClient = new();
    private readonly FakeLogger<ModEnrichmentService> _logger = new();
    private readonly ModEnrichmentService _service;
    private readonly Version _sptVersion = Version.Parse("3.9.0");

    public ModEnrichmentServiceTests()
    {
        _service = new ModEnrichmentService(
            _forgeApiService,
            _gitHubClient,
            _logger,
            new CheckModsExtended.Services.ModLinkResolverService()
        );
    }

    [Fact]
    public async Task Skips_unmatched_mods()
    {
        // Arrange
        var unmatchedMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };

        // Act
        unmatchedMod = (await _service.EnrichAllWithVersionDataAsync([unmatchedMod], _sptVersion))[0];

        // Assert
        Assert.Contains("No matched mods to enrich", _logger.LoggedMessages);
        Assert.Null(unmatchedMod.Update.LatestVersion);
    }

    [Fact]
    public async Task Handles_api_error_gracefully()
    {
        // Arrange
        var matchedMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        matchedMod = matchedMod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod", "test-mod", null, null, 0, null, null, null, null)
        );

        _forgeApiService.OnGetModUpdates = () => new ApiError("Failed to fetch");

        // Act
        matchedMod = (await _service.EnrichAllWithVersionDataAsync([matchedMod], _sptVersion))[0];

        // Assert
        Assert.Null(matchedMod.Update.LatestVersion);
        Assert.Equal(UpdateStatus.Unknown, matchedMod.Update.UpdateStatus);
    }

    [Fact]
    public async Task Maps_safe_to_update_payload_correctly()
    {
        // Arrange
        var matchedMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        matchedMod = matchedMod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod", "test-mod", null, null, 0, null, null, null, null)
        );

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(
                SafeToUpdate:
                [
                    new SafeToUpdateMod(
                        CurrentVersion: new ModUpdateVersion(10, 123, null, null, null, "1.0.0", null, null),
                        RecommendedVersion: new ModUpdateVersion(
                            11,
                            123,
                            null,
                            null,
                            null,
                            "2.0.0",
                            "http://download",
                            null
                        ),
                        UpdateReason: null
                    ),
                ],
                Blocked: null,
                UpToDate: null,
                Incompatible: null
            );

        // Act
        matchedMod = (await _service.EnrichAllWithVersionDataAsync([matchedMod], _sptVersion))[0];

        // Assert
        Assert.Equal("2.0.0", matchedMod.Update.LatestVersion);
        Assert.Equal("http://download", matchedMod.Update.DownloadLink);
        Assert.Equal(UpdateStatus.UpdateAvailable, matchedMod.Update.UpdateStatus);
    }

    [Fact]
    public async Task Falls_back_to_local_url_when_api_source_code_url_is_missing()
    {
        // Arrange
        var matchedMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                Url = "https://github.com/author/testmod",
            },
        };
        matchedMod = matchedMod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod", "test-mod", null, null, 0, null, null, null, null)
        );

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(null, null, [new UpToDateMod(null, 123, null, null, "1.0.0", null)], null);

        _gitHubClient.OnTryGetLatestReleaseAssetUrlAsync = _ =>
            "https://github.com/author/testmod/releases/download/v1.0.0/testmod.zip";

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([matchedMod], _sptVersion))[0];

        // Assert
        Assert.Equal(
            "https://github.com/author/testmod/releases/download/v1.0.0/testmod.zip",
            result.Update.DownloadLink
        );
    }

    [Fact]
    public async Task Gracefully_handles_invalid_fallback_url()
    {
        // Arrange
        var matchedMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                Url = "not a valid url format!!",
            },
        };
        matchedMod = matchedMod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod", "test-mod", null, null, 0, null, null, null, null)
        );

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(null, null, [new UpToDateMod(null, 123, null, null, "1.0.0", null)], null);

        // TryGetLatestReleaseAssetUrlAsync returns null when the URL is invalid.
        _gitHubClient.OnTryGetLatestReleaseAssetUrlAsync = _ => null;

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([matchedMod], _sptVersion))[0];

        // Assert
        Assert.Null(result.Update.DownloadLink);
    }

    [Fact]
    public async Task Normalizes_non_strict_versions_when_querying_forge_updates()
    {
        var fourPartMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.flir.increaselookdirection",
                FilePath = "IncreaseLookDirection.dll",
                IsServerMod = false,
                LocalName = "IncreaseLookDirection",
                LocalAuthor = "flir",
                LocalVersion = "1.0.4.0",
            },
        }.WithApiMatch(
            new ModSearchResult(2121, null, "Increase Look Direction", "ild", null, null, 0, null, null, null, null)
        );

        var twoPartMod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.moddingstatshelper.spt",
                FilePath = "ModdingStatsHelper.dll",
                IsServerMod = false,
                LocalName = "Modding Stats Helper",
                LocalAuthor = "ChooChoo",
                LocalVersion = "1.0",
            },
        }.WithApiMatch(
            new ModSearchResult(1300, null, "Modding Stats Helper", "msh", null, null, 0, null, null, null, null)
        );

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(
                null,
                null,
                [
                    new UpToDateMod(null, 2121, null, null, "1.0.4", null),
                    new UpToDateMod(null, 1300, null, null, "1.0.0", null),
                ],
                null
            );

        var results = await _service.EnrichAllWithVersionDataAsync([fourPartMod, twoPartMod], _sptVersion);

        Assert.Contains((2121, "1.0.4"), _forgeApiService.LastRequestedModUpdates);
        Assert.Contains((1300, "1.0.0"), _forgeApiService.LastRequestedModUpdates);
        Assert.All(results, r => Assert.Equal(UpdateStatus.UpToDate, r.Update.UpdateStatus));
    }

    [Fact]
    public async Task Enriches_duplicate_mod_installations_with_same_guid_without_throwing()
    {
        var mod1 = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.author.duplicate",
                FilePath = "dir1/Mod.dll",
                IsServerMod = false,
                LocalName = "Duplicate Mod",
                LocalAuthor = "Author",
                LocalVersion = "2.0.0",
            },
        }.WithApiMatch(new ModSearchResult(500, null, "Duplicate Mod", "dup", null, null, 0, null, null, null, null));

        var mod2 = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.author.duplicate",
                FilePath = "dir2/Mod.dll",
                IsServerMod = false,
                LocalName = "Duplicate Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(new ModSearchResult(500, null, "Duplicate Mod", "dup", null, null, 0, null, null, null, null));

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(null, null, [new UpToDateMod(null, 500, null, null, "2.0.0", null)], null);

        var results = await _service.EnrichAllWithVersionDataAsync([mod1, mod2], _sptVersion);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.IsDuplicate));
        var highest = results.Single(r => r.Local.LocalVersion == "2.0.0");
        var older = results.Single(r => r.Local.LocalVersion == "1.0.0");
        Assert.Equal(UpdateStatus.UpToDate, highest.Update.UpdateStatus);
        Assert.Equal(UpdateStatus.UpdateAvailable, older.Update.UpdateStatus);
        Assert.Equal("2.0.0", older.Update.LatestVersion);
    }

    [Fact]
    public async Task Enriches_mods_with_empty_guids_without_throwing()
    {
        var mod1 = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "",
                FilePath = "mod1.dll",
                IsServerMod = false,
                LocalName = "Mod One",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(new ModSearchResult(501, null, "Mod One", "mod-one", null, null, 0, null, null, null, null));

        var mod2 = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "",
                FilePath = "mod2.dll",
                IsServerMod = false,
                LocalName = "Mod Two",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(new ModSearchResult(502, null, "Mod Two", "mod-two", null, null, 0, null, null, null, null));

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(
                null,
                null,
                [
                    new UpToDateMod(null, 501, null, null, "1.0.0", null),
                    new UpToDateMod(null, 502, null, null, "1.0.0", null),
                ],
                null
            );

        var results = await _service.EnrichAllWithVersionDataAsync([mod1, mod2], _sptVersion);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(UpdateStatus.UpToDate, r.Update.UpdateStatus));
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_omitted_from_updates_and_no_versions_satisfy_spt_marks_incompatible()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [new ModVersion(1, null, "1.0.0", null, "https://download/1.0.0", "~3.8.0", null, 0, null, null, null)]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        // Assert
        Assert.Equal(UpdateStatus.Incompatible, result.Update.UpdateStatus);
        Assert.True(result.Update.IsLocalSptIncompatible);
        Assert.Contains("requires SPT ~3.8.0", result.Update.IncompatibilityReason);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_omitted_from_updates_and_compatible_version_exists_marks_uptodate_when_versions_equivalent()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.2.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [
                    new ModVersion(
                        1,
                        null,
                        "1.1.0",
                        null,
                        "https://download/1.1.0",
                        "~3.8.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                    new ModVersion(
                        2,
                        null,
                        "1.2.0",
                        null,
                        "https://download/1.2.0",
                        "~3.9.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                ]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        // Assert
        Assert.Equal(UpdateStatus.UpToDate, result.Update.UpdateStatus);
        Assert.Equal("1.2.0", result.Update.LatestVersion);
        Assert.Equal("https://download/1.2.0", result.Update.DownloadLink);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_omitted_from_updates_and_compatible_version_exists_marks_newer_installed()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "2.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [new ModVersion(1, null, "1.2.0", null, "https://download/1.2.0", "~3.9.0", null, 0, null, null, null)]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        // Assert
        Assert.Equal(UpdateStatus.NewerInstalled, result.Update.UpdateStatus);
        Assert.Equal("1.2.0", result.Update.LatestVersion);
        Assert.Equal("https://download/1.2.0", result.Update.DownloadLink);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_omitted_from_updates_and_compatible_version_exists_marks_update_available()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [
                    new ModVersion(
                        1,
                        null,
                        "1.0.0",
                        null,
                        "https://download/1.0.0",
                        "~3.9.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                    new ModVersion(
                        2,
                        null,
                        "1.2.0",
                        null,
                        "https://download/1.2.0",
                        "~3.9.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                ]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        // Assert
        Assert.Equal(UpdateStatus.UpdateAvailable, result.Update.UpdateStatus);
        Assert.Equal("1.2.0", result.Update.LatestVersion);
        Assert.Equal("https://download/1.2.0", result.Update.DownloadLink);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_omitted_from_updates_and_installed_version_is_incompatible_marks_incompatible_with_compatible_version()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [
                    new ModVersion(
                        1,
                        null,
                        "1.0.0",
                        null,
                        "https://download/1.0.0",
                        "~3.8.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                    new ModVersion(
                        2,
                        null,
                        "2.0.0",
                        null,
                        "https://download/2.0.0",
                        "~3.9.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                ]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        // Act
        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        // Assert
        Assert.Equal(UpdateStatus.Incompatible, result.Update.UpdateStatus);
        Assert.True(result.Update.IsLocalSptIncompatible);
        Assert.Equal("2.0.0", result.Update.CompatibleVersionString);
        Assert.Equal("2.0.0", result.Update.LatestVersion);
        Assert.Equal("https://download/2.0.0", result.Update.DownloadLink);
        Assert.Contains("requires SPT ~3.8.0", result.Update.IncompatibilityReason);
    }

    [Fact]
    public async Task Enrichallwithversiondata_does_not_attach_github_asset_when_release_tag_mismatches_target_version()
    {
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                Url = "https://github.com/author/testmod",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [new ModVersion(1, null, "1.5.0", null, null, "~3.9.0", null, 0, null, null, null)]
            )
        );

        _forgeApiService.OnGetModUpdates = () =>
            new ModUpdatesData(
                SafeToUpdate:
                [
                    new SafeToUpdateMod(
                        new ModUpdateVersion(1, 123, null, null, null, "1.0.0", null, null),
                        new ModUpdateVersion(2, 123, null, null, null, "1.5.0", null, null),
                        null
                    ),
                ],
                Blocked: null,
                UpToDate: null,
                Incompatible: null
            );

        string? requestedExpectedVersion = null;
        _gitHubClient.OnTryGetLatestReleaseAssetUrlAsyncWithVersion = (_, expectedVersion) =>
        {
            requestedExpectedVersion = expectedVersion;
            return expectedVersion == "2.0.0"
                ? "https://github.com/author/testmod/releases/download/v2.0.0/mod.zip"
                : null;
        };

        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        Assert.Equal("1.5.0", requestedExpectedVersion);
        Assert.Null(result.Update.DownloadLink);
    }

    [Fact]
    public void Resolveincompatiblelink_does_not_fall_back_to_unrelated_api_version_link()
    {
        var resolver = new CheckModsExtended.Services.ModLinkResolverService();
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [new ModVersion(1, null, "2.0.0", null, "https://download/2.0.0", "~4.0.0", null, 0, null, null, null)]
            )
        );

        var incompatible = new IncompatibleMod(null, 123, "com.test.mod", "Test Mod", "1.0.0", "no_version", null);

        var link = resolver.ResolveIncompatibleLink(mod, incompatible);

        Assert.Null(link);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_installed_forge_constraint_is_unparseable_allows_update_classification()
    {
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [
                    new ModVersion(
                        1,
                        null,
                        "1.0.0",
                        null,
                        "https://download/1.0.0",
                        "unparseable constraint",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                    new ModVersion(
                        2,
                        null,
                        "1.2.0",
                        null,
                        "https://download/1.2.0",
                        "~3.9.0",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                ]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        Assert.False(result.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.UpdateAvailable, result.Update.UpdateStatus);
        Assert.Equal("1.2.0", result.Update.LatestVersion);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_latest_compatible_null_and_installed_forge_constraint_unparseable_does_not_mark_incompatible()
    {
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [
                    new ModVersion(
                        1,
                        null,
                        "1.0.0",
                        null,
                        "https://download/1.0.0",
                        "unparseable constraint",
                        null,
                        0,
                        null,
                        null,
                        null
                    ),
                ]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        Assert.False(result.Update.IsLocalSptIncompatible);
        Assert.NotEqual(UpdateStatus.Incompatible, result.Update.UpdateStatus);
    }

    [Fact]
    public async Task Enrichallwithversiondata_when_latest_compatible_null_and_installed_absent_uses_local_spt_constraint()
    {
        var mod = new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.test.mod",
                FilePath = "test.dll",
                IsServerMod = true,
                LocalName = "Test Mod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                LocalSptVersion = "~3.7.0",
            },
        }.WithApiMatch(
            new ModSearchResult(
                123,
                null,
                "Test Mod",
                "test-mod",
                null,
                null,
                0,
                null,
                null,
                null,
                [new ModVersion(1, null, "0.9.0", null, "https://download/0.9.0", "~3.8.0", null, 0, null, null, null)]
            )
        );

        _forgeApiService.OnGetModUpdates = () => new ModUpdatesData(null, null, null, null);

        var result = (await _service.EnrichAllWithVersionDataAsync([mod], _sptVersion))[0];

        Assert.True(result.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, result.Update.UpdateStatus);
        Assert.Equal("Version 1.0.0 requires SPT ~3.7.0", result.Update.IncompatibilityReason);
    }
}
