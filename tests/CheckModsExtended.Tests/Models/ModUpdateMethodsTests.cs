using CheckModsExtended.Models;

namespace CheckModsExtended.Tests.Models;

/// <summary>
/// Tests for the <see cref="Mod"/> enrichment methods and computed display properties - the transforms that carry
/// Forge API data onto the mod model. Pure logic with no I/O.
/// </summary>
public sealed class ModUpdateMethodsTests
{
    private static Mod NewMod(string name = "Cool Mod", string author = "Author", string version = "1.0.0")
    {
        return new Mod
        {
            Local = new CheckModsExtended.Models.LocalModIdentity
            {
                Guid = "com.author.coolmod",
                FilePath = $"mods/{name}.dll",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = author,
                LocalVersion = version,
            },
        };
    }

    private static ModVersion ApiVersion(string version, string constraint = ">=1.0.0", string? link = null)
    {
        return new ModVersion(
            Id: 1,
            HubId: null,
            Version: version,
            Description: null,
            Link: link,
            SptVersionConstraint: constraint,
            VirusTotalLink: null,
            Downloads: 0,
            PublishedAt: null,
            CreatedAt: null,
            UpdatedAt: null
        );
    }

    private static ModSearchResult ApiResult(
        int id = 2471,
        string name = "Cool Mod",
        ModAuthor? owner = null,
        string? detailUrl = "https://sp-mod.com/mod/2471/cool-mod",
        List<SourceCodeLink>? sourceLinks = null,
        List<ModVersion>? versions = null
    )
    {
        return new ModSearchResult(
            Id: id,
            HubId: null,
            Name: name,
            Slug: "cool-mod",
            Teaser: null,
            Thumbnail: null,
            Downloads: 0,
            SourceCodeLinks: sourceLinks,
            DetailUrl: detailUrl,
            Owner: owner,
            Versions: versions
        );
    }

    private static ModUpdateVersion UpdateVersion(string version, string? link = null)
    {
        return new ModUpdateVersion(
            Id: null,
            ModId: 2471,
            Guid: "com.author.coolmod",
            Name: "Cool Mod",
            Slug: "cool-mod",
            Version: version,
            Link: link,
            SptVersions: null
        );
    }

    [Fact]
    public void Updatefromapimatch_populates_api_fields_and_marks_verified()
    {
        var mod = NewMod();
        var result = ApiResult(
            owner: new ModAuthor(7, "ForgeAuthor", null),
            sourceLinks: [new SourceCodeLink("https://github.com/author/coolmod", "GitHub")],
            versions: [ApiVersion("1.0.0"), ApiVersion("1.1.0")]
        );

        mod = mod.WithApiMatch(result);

        Assert.Equal(2471, mod.Api.ApiModId);
        Assert.Equal("Cool Mod", mod.Api.ApiName);
        Assert.Equal("ForgeAuthor", mod.Api.ApiAuthor?.Name);
        Assert.Equal("cool-mod", mod.Api.ApiSlug);
        Assert.Equal("https://sp-mod.com/mod/2471/cool-mod", mod.Api.ApiUrl);
        Assert.Equal("https://github.com/author/coolmod", mod.Api.ApiSourceCodeUrl);
        Assert.Equal(2, mod.Api.ApiVersions?.Count);
        Assert.Equal(ModStatus.Verified, mod.Status);
        Assert.True(mod.IsMatched);
    }

    [Fact]
    public void Updatefromapimatch_handles_null_optionals()
    {
        var mod = NewMod();
        var result = ApiResult(owner: null, detailUrl: null, sourceLinks: null, versions: null);

        mod = mod.WithApiMatch(result);

        Assert.Null(mod.Api.ApiAuthor);
        Assert.Null(mod.Api.ApiUrl);
        Assert.Null(mod.Api.ApiSourceCodeUrl);
        Assert.Null(mod.Api.ApiVersions);
        Assert.Equal(ModStatus.Verified, mod.Status);

        Assert.True(mod.IsMatched);
    }

    [Fact]
    public void Markunmatched_resets_status_after_a_match()
    {
        var mod = NewMod();
        mod = mod.WithApiMatch(ApiResult());
        Assert.True(mod.IsMatched);

        mod = mod.MarkUnmatched();

        Assert.Equal(ModStatus.NoMatch, mod.Status);
        Assert.False(mod.IsMatched);
    }

    [Fact]
    public void Updatefromsafetoupdate_sets_version_link_and_status()
    {
        var mod = NewMod();
        var update = new SafeToUpdateMod(
            CurrentVersion: UpdateVersion("1.0.0"),
            RecommendedVersion: UpdateVersion("1.1.0", "https://sp-mod.com/mod/download/2471/cool-mod/1.1.0"),
            UpdateReason: "newer_version_available"
        );

        mod = mod.WithSafeToUpdate(update);

        Assert.Equal("1.1.0", mod.Update.LatestVersion);
        Assert.Equal("https://sp-mod.com/mod/download/2471/cool-mod/1.1.0", mod.Update.DownloadLink);
        Assert.Equal(UpdateStatus.UpdateAvailable, mod.Update.UpdateStatus);
    }

    [Fact]
    public void Updatefromsafetoupdate_handles_null_recommended_version()
    {
        var mod = NewMod();
        var update = new SafeToUpdateMod(UpdateVersion("1.0.0"), RecommendedVersion: null, UpdateReason: null);

        mod = mod.WithSafeToUpdate(update);

        Assert.Null(mod.Update.LatestVersion);
        Assert.Null(mod.Update.DownloadLink);
        Assert.Equal(UpdateStatus.UpdateAvailable, mod.Update.UpdateStatus);
    }

    [Fact]
    public void Updatefromblocked_sets_fields_and_status()
    {
        var mod = NewMod();
        var blocking = new BlockingModInfo(99, "com.other.mod", "Other Mod", "1.0.0", "<2.0.0", null);
        var blocked = new BlockedUpdateMod(
            CurrentVersion: UpdateVersion("1.0.0"),
            LatestVersion: UpdateVersion("2.0.0"),
            BlockReason: "dependency_constraint_violation",
            BlockingMods: [blocking]
        );

        mod = mod.WithBlocked(blocked);

        Assert.Equal("2.0.0", mod.Update.LatestVersion);
        Assert.Equal("dependency_constraint_violation", mod.Update.BlockReason);
        Assert.Equal(blocking, Assert.Single(mod.Update.BlockingMods!));
        Assert.Equal(UpdateStatus.UpdateBlocked, mod.Update.UpdateStatus);
    }

    [Fact]
    public void Updatefromblocked_handles_null_latest_version()
    {
        var mod = NewMod();
        var blocked = new BlockedUpdateMod(
            UpdateVersion("1.0.0"),
            LatestVersion: null,
            BlockReason: null,
            BlockingMods: null
        );

        mod = mod.WithBlocked(blocked);

        Assert.Null(mod.Update.LatestVersion);
        Assert.Equal(UpdateStatus.UpdateBlocked, mod.Update.UpdateStatus);
    }

    [Fact]
    public void Updatefromuptodate_sets_version_and_status()
    {
        var mod = NewMod();

        mod = mod.WithUpToDate(new UpToDateMod(null, 2471, "com.author.coolmod", "Cool Mod", "1.0.0", null), null);

        Assert.Equal("1.0.0", mod.Update.LatestVersion);
        Assert.Equal(UpdateStatus.UpToDate, mod.Update.UpdateStatus);
    }

    [Fact]
    public void Updatefromincompatible_sets_reason_and_status()
    {
        var mod = NewMod();

        mod = mod.WithIncompatible(
            new IncompatibleMod(null, 2471, "com.author.coolmod", "Cool Mod", "1.0.0", "no_version_for_spt", null),
            null
        );

        Assert.Equal("no_version_for_spt", mod.Update.IncompatibilityReason);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
    }

    [Fact]
    public void Setlocalsptincompatible_records_reason_and_compatible_version()
    {
        var mod = NewMod();

        mod = mod.WithLocalSptIncompatible("Version 1.0.0 requires SPT ~3.0.0", "1.2.0");

        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal("Version 1.0.0 requires SPT ~3.0.0", mod.Update.IncompatibilityReason);
        Assert.Equal("1.2.0", mod.Update.CompatibleVersionString);
    }

    [Fact]
    public void Setlocalsptincompatible_leaves_compatible_version_null_by_default()
    {
        var mod = NewMod();

        mod = mod.WithLocalSptIncompatible("No compatible version available");

        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Null(mod.Update.CompatibleVersionString);
    }

    [Fact]
    public void Ismatched_is_false_for_a_freshly_scanned_mod()
    {
        Assert.False(NewMod().IsMatched);
    }

    [Fact]
    public void Displayname_prefers_api_name_then_falls_back_to_local()
    {
        var mod = NewMod(name: "LocalName");
        Assert.Equal("LocalName", mod.DisplayName);

        mod = mod.WithApiMatch(ApiResult(name: "Forge Name"));
        Assert.Equal("Forge Name", mod.DisplayName);
    }

    [Fact]
    public void Displayauthor_falls_back_to_local_when_no_api_author()
    {
        var mod = NewMod(author: "LocalAuthor");
        Assert.Equal("LocalAuthor", mod.DisplayAuthor);

        mod = mod.WithApiMatch(ApiResult(owner: null));
        Assert.Equal("LocalAuthor", mod.DisplayAuthor);
    }

    [Fact]
    public void Displayauthor_prefers_api_author_when_present()
    {
        var mod = NewMod(author: "LocalAuthor");

        mod = mod.WithApiMatch(ApiResult(owner: new ModAuthor(7, "ForgeAuthor", null)));

        Assert.Equal("ForgeAuthor", mod.DisplayAuthor);
    }

    [Fact]
    public void Haswarnings_reflects_load_warnings()
    {
        var mod = NewMod();
        Assert.False(mod.HasWarnings);

        mod = mod with { LoadWarnings = ["alt"] };
        Assert.True(mod.HasWarnings);
    }

    [Fact]
    public void Withsafetoupdate_treats_equivalent_versions_as_up_to_date()
    {
        var mod = NewMod(version: "1.2.0.0");
        var update = new SafeToUpdateMod(
            CurrentVersion: UpdateVersion("1.2.0.0"),
            RecommendedVersion: UpdateVersion("1.2.0", "https://download/1.2.0"),
            UpdateReason: "newer_version_available"
        );

        mod = mod.WithSafeToUpdate(update);

        Assert.Equal(UpdateStatus.UpToDate, mod.Update.UpdateStatus);
        Assert.Equal("1.2.0", mod.Update.LatestVersion);
    }

    [Fact]
    public void Withsafetoupdate_sets_newer_installed_when_local_version_is_greater()
    {
        var mod = NewMod(version: "2.0.0");
        var update = new SafeToUpdateMod(
            CurrentVersion: UpdateVersion("2.0.0"),
            RecommendedVersion: UpdateVersion("1.5.0", "https://download/1.5.0"),
            UpdateReason: "downgrade_recommended"
        );

        mod = mod.WithSafeToUpdate(update);

        Assert.Equal(UpdateStatus.NewerInstalled, mod.Update.UpdateStatus);
        Assert.Equal("1.5.0", mod.Update.LatestVersion);
    }

    [Fact]
    public void Withincompatible_sets_incompatible_status_flags_and_compatible_version()
    {
        var mod = NewMod();
        var incompatible = new IncompatibleMod(
            Id: null,
            ModId: 2471,
            Guid: "com.author.coolmod",
            Name: "Cool Mod",
            Version: "1.0.0",
            Reason: "no_version_for_spt",
            LatestCompatibleVersion: UpdateVersion("1.1.0")
        );

        mod = mod.WithIncompatible(incompatible, "https://download/1.1.0");

        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal("1.1.0", mod.Update.CompatibleVersionString);
        Assert.Equal("1.1.0", mod.Update.LatestVersion);
        Assert.Equal("https://download/1.1.0", mod.Update.DownloadLink);
        Assert.Equal("no_version_for_spt", mod.Update.IncompatibilityReason);
    }

    [Fact]
    public void Withlocalsptincompatible_sets_all_status_fields_and_overrides()
    {
        var mod = NewMod();

        mod = mod.WithLocalSptIncompatible("Version 1.0.0 requires SPT ~3.8.0", "1.2.0", "https://download/1.2.0");

        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.Equal("Version 1.0.0 requires SPT ~3.8.0", mod.Update.IncompatibilityReason);
        Assert.Equal("1.2.0", mod.Update.CompatibleVersionString);
        Assert.Equal("1.2.0", mod.Update.LatestVersion);
        Assert.Equal("https://download/1.2.0", mod.Update.DownloadLink);
    }

    [Fact]
    public void Withsafetoupdate_marks_four_part_higher_revision_as_newer_installed()
    {
        var mod = NewMod(version: "1.0.4.1");
        var update = new SafeToUpdateMod(
            CurrentVersion: UpdateVersion("1.0.4"),
            RecommendedVersion: UpdateVersion("1.0.4", "https://download/1.0.4"),
            UpdateReason: "newer_version_available"
        );

        mod = mod.WithSafeToUpdate(update);

        Assert.Equal(UpdateStatus.NewerInstalled, mod.Update.UpdateStatus);
        Assert.Equal("1.0.4", mod.Update.LatestVersion);
    }
}
