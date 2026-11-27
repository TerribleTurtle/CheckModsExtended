using System.Collections.Generic;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Utils;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

public class ScanResponseMapperTests
{
    [Fact]
    public void Map_WithEmptyContext_ReturnsEmptyScanResponse()
    {
        // Arrange
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod>(),
            SptVersion = null,
            SptPath = "C:\\SPT",
            MisplacedReport = null,
        };

        // Act
        var result = ScanResponseMapper.Map(context);

        // Assert
        Assert.NotNull(result);
        Assert.Empty(result.Mods);
        Assert.Null(result.MisplacedMods);
        Assert.Null(result.SptVersion);
    }

    [Fact]
    public void Map_WithPopulatedContext_ReturnsMappedResponse()
    {
        // Arrange
        var context = new UpdateWorkflowContext
        {
            Args = [],
            SptVersion = new SemanticVersioning.Version("3.9.0"),
            MisplacedReport = new MisplacedModReport(
                new List<MisplacedMod> { new MisplacedMod(false, "guid1", "BadMod", "1.0", "wrong/path") },
                new List<CrossInstalledDirectory>
                {
                    new CrossInstalledDirectory(
                        "cross/dir",
                        new List<MisplacedMod> { new MisplacedMod(true, "guid2", "CrossMod", "1.0", "cross/dir/mod") },
                        new List<MisplacedMod> { new MisplacedMod(true, "guid2", "CrossMod", "1.0", "cross/dir/mod") },
                        true
                    ),
                }
            ),
            Mods = new List<Mod>
            {
                new Mod
                {
                    Local = new LocalModIdentity
                    {
                        Guid = "mod-guid",
                        LocalName = "TestMod",
                        LocalAuthor = "Author",
                        LocalVersion = "1.0.0",
                        IsServerMod = true,
                        FilePath = "path/to/mod",
                    },
                    Api = new ForgeApiMetadata { ApiModId = 123, ApiUrl = "http://example.com" },
                    Update = new ModUpdateState
                    {
                        LatestVersion = "2.0.0",
                        UpdateStatus = UpdateStatus.UpdateAvailable,
                        DownloadLink = "http://example.com/dl",
                        UpdateDependencyChanges = new UpdateDependencyDelta(
                            new List<DependencyChange>
                            {
                                new DependencyChange
                                {
                                    ModId = 999,
                                    Guid = "dep-guid",
                                    Slug = "dep-slug",
                                    Name = "Dep Mod",
                                    RecommendedVersion = "1.0",
                                    InstallState = DependencyInstallState.NotInstalled,
                                    Conflict = false,
                                    DownloadLink = "http://dl",
                                },
                            },
                            new List<DependencyChange>()
                        ),
                    },
                    Status = ModStatus.Verified,
                },
            },
        };

        // Act
        var result = ScanResponseMapper.Map(context);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("3.9.0", result.SptVersion);

        Assert.NotNull(result.MisplacedMods);
        Assert.Single(result.MisplacedMods.WrongFolder);
        Assert.Equal("BadMod", result.MisplacedMods.WrongFolder[0].Name);

        Assert.Single(result.MisplacedMods.CrossInstalled);
        Assert.Equal("cross/dir", result.MisplacedMods.CrossInstalled[0].Directory);
        Assert.Single(result.MisplacedMods.CrossInstalled[0].Mods);
        Assert.True(result.MisplacedMods.CrossInstalled[0].Ambiguous);

        Assert.Single(result.Mods);
        var mappedMod = result.Mods[0];
        Assert.Equal(123, mappedMod.Id);
        Assert.Equal("TestMod", mappedMod.Name);
        Assert.Equal("1.0.0", mappedMod.LocalVersion);
        Assert.Equal("2.0.0", mappedMod.LatestVersion);
        Assert.Equal("UpdateAvailable", mappedMod.Status);
        Assert.True(mappedMod.IsServerMod);
        Assert.Equal("http://example.com", mappedMod.ModUrl);
        Assert.Equal("http://example.com/dl", mappedMod.DownloadUrl);
        Assert.NotNull(mappedMod.AddedDependencies);
        Assert.Single(mappedMod.AddedDependencies);
        Assert.Equal(999, mappedMod.AddedDependencies[0].ModId);
        Assert.Equal("dep-slug", mappedMod.AddedDependencies[0].Slug);
    }

    [Fact]
    public void Maps_needs_confirmation_fields_when_pending()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "needs-guid",
                LocalName = "NeedsName",
                FilePath = "package.json",
                IsServerMod = true,
                LocalAuthor = "author",
                LocalVersion = "1.0.0",
            },
            Status = ModStatus.NeedsConfirmation,
            Api = new ForgeApiMetadata(),
            Update = new ModUpdateState(),
        };
        var apiMatch = new ModSearchResult(
            555,
            null,
            "CandName",
            "cand-slug",
            null,
            null,
            0,
            null,
            null,
            new ModAuthor(0, "CandAuthor", null),
            null
        );
        var pending = new PendingConfirmation(mod, apiMatch, 85);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod> { mod },
            PendingConfirmations = new List<PendingConfirmation> { pending },
        };

        // Act
        var result = ScanResponseMapper.Map(context);

        // Assert
        Assert.Single(result.Mods);
        var mappedMod = result.Mods[0];
        Assert.True(mappedMod.NeedsConfirmation);
        Assert.Equal(85, mappedMod.ConfidenceScore);
        Assert.Equal(555, mappedMod.CandidateApiModId);
        Assert.Equal("CandName", mappedMod.CandidateApiName);
        Assert.Equal("CandAuthor", mappedMod.CandidateApiAuthor);
        Assert.Equal("cand-slug", mappedMod.CandidateApiSlug);
    }

    [Fact]
    public void Maps_confirmation_count_on_scan_response()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "needs-guid",
                LocalName = "NeedsName",
                FilePath = "package.json",
                IsServerMod = true,
                LocalAuthor = "author",
                LocalVersion = "1.0.0",
            },
            Status = ModStatus.NeedsConfirmation,
            Api = new ForgeApiMetadata(),
            Update = new ModUpdateState(),
        };
        var apiMatch = new ModSearchResult(
            555,
            null,
            "CandName",
            "cand-slug",
            null,
            null,
            0,
            null,
            null,
            new ModAuthor(0, "CandAuthor", null),
            null
        );
        var pending = new PendingConfirmation(mod, apiMatch, 85);
        var pending2 = new PendingConfirmation(mod, apiMatch, 80);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod> { mod },
            PendingConfirmations = new List<PendingConfirmation> { pending, pending2 },
        };

        // Act
        var result = ScanResponseMapper.Map(context);

        // Assert
        Assert.Equal(2, result.PendingConfirmationCount);
    }

    [Fact]
    public void Omits_confirmation_fields_for_normal_mods()
    {
        // Arrange
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "normal-guid",
                LocalName = "NormalName",
                FilePath = "package.json",
                IsServerMod = true,
                LocalAuthor = "author",
                LocalVersion = "1.0.0",
            },
            Status = ModStatus.Verified,
            Api = new ForgeApiMetadata(),
            Update = new ModUpdateState(),
        };

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod> { mod },
            PendingConfirmations = new List<PendingConfirmation>(),
        };

        // Act
        var result = ScanResponseMapper.Map(context);

        // Assert
        Assert.Single(result.Mods);
        var mappedMod = result.Mods[0];
        Assert.False(mappedMod.NeedsConfirmation);
        Assert.Null(mappedMod.ConfidenceScore);
        Assert.Null(mappedMod.CandidateApiModId);
        Assert.Null(mappedMod.CandidateApiName);
        Assert.Null(mappedMod.CandidateApiAuthor);
        Assert.Null(mappedMod.CandidateApiSlug);
    }

    [Fact]
    public void To_dto_maps_status_to_incompatible_when_is_local_spt_incompatible()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-guid",
                LocalName = "IncompatibleMod",
                FilePath = "package.json",
                IsServerMod = true,
                LocalAuthor = "author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata(),
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = "1.3.0",
                IncompatibilityReason = "Incompatible with SPT 3.9.0",
            },
        };

        var dto = mod.ToDto();

        Assert.Equal("Incompatible", dto.Status);
    }

    [Fact]
    public void To_domain_sets_is_local_spt_incompatible_when_dto_status_is_incompatible()
    {
        var dto = new ModDto(
            Id: 123,
            Name: "IncompatibleMod",
            LocalName: "IncompatibleMod",
            Author: "Author",
            LocalVersion: "1.0.0",
            LatestVersion: "1.3.0",
            Status: "Incompatible",
            IsServerMod: true,
            ModUrl: null,
            DownloadUrl: null,
            IncompatibilityReason: "Requires newer SPT",
            CompatibleVersion: "1.3.0",
            BlockReason: null,
            BlockingMods: null,
            AddedDependencies: null,
            RemovedDependencies: null,
            SourceCodeUrl: null,
            LocalSptVersion: "3.8.0",
            HasWarnings: false,
            IsDuplicate: false,
            LoadWarnings: null,
            IsIgnored: false,
            IsPaired: false,
            LocalDirectory: null,
            IgnoreSource: null,
            NeedsConfirmation: false,
            ConfidenceScore: null,
            CandidateApiModId: null,
            CandidateApiName: null,
            CandidateApiAuthor: null,
            CandidateApiSlug: null,
            LocalGuid: "guid-123"
        );

        var domain = dto.ToDomain();

        Assert.True(domain.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, domain.Update.UpdateStatus);
    }

    [Fact]
    public void ToDto_and_ToDomain_roundtrip_preserves_file_path_paired_path_alternate_guids_blocking_mods_and_dependencies()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.client",
                AlternateGuids = ["com.author.server"],
                LocalName = "DualMod",
                FilePath = @"BepInEx\plugins\Dual\Client.dll",
                PairedComponentPath = @"user\mods\Dual\package.json",
                IsServerMod = false,
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 42, ApiName = "DualMod" },
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateBlocked,
                LatestVersion = "2.0.0",
                BlockReason = "Blocked by OtherMod",
                BlockingMods = [new BlockingModInfo(77, "other.guid", "OtherMod", "1.0.0", "<2.0.0", null)],
                UpdateDependencyChanges = new UpdateDependencyDelta(
                    [
                        new DependencyChange
                        {
                            ModId = 99,
                            Guid = "dep.guid",
                            Slug = "dep-slug",
                            Name = "RequiredDep",
                            RecommendedVersion = "1.2.0",
                            InstallState = DependencyInstallState.NotInstalled,
                            Conflict = false,
                            DownloadLink = "https://example.com/dep.zip",
                        },
                    ],
                    []
                ),
            },
            Status = ModStatus.Verified,
        };

        var dto = mod.ToDto();
        var domain = dto.ToDomain();

        Assert.Equal(@"BepInEx\plugins\Dual\Client.dll", domain.Local.FilePath);
        Assert.Equal(@"user\mods\Dual\package.json", domain.Local.PairedComponentPath);
        Assert.Equal(["com.author.server"], domain.Local.AlternateGuids);
        Assert.Single(domain.Update.BlockingMods!);
        Assert.Equal(77, domain.Update.BlockingMods![0].ModId);
        Assert.NotNull(domain.Update.UpdateDependencyChanges);
        Assert.Single(domain.Update.UpdateDependencyChanges!.Added);
        Assert.Equal(99, domain.Update.UpdateDependencyChanges.Added[0].ModId);

        var unmatchedMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "unmatched.guid",
                LocalName = "UnmatchedMod",
                FilePath = @"BepInEx\plugins\Unmatched.dll",
                IsServerMod = false,
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Status = ModStatus.NoMatch,
        };

        var unmatchedDomain = unmatchedMod.ToDto().ToDomain();
        Assert.Equal(ModStatus.NoMatch, unmatchedDomain.Status);
    }
}
