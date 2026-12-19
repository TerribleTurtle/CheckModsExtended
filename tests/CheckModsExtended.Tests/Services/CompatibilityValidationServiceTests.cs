using System.Collections.Generic;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using SemanticVersioning;
using Xunit;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Tests.Services;

public sealed class CompatibilityValidationServiceTests
{
    private readonly FakeModCheckReporter _reporter = new();
    private readonly CompatibilityValidationService _sut;

    public CompatibilityValidationServiceTests()
    {
        _sut = new CompatibilityValidationService();
    }

    [Fact]
    public void Checkmodversioncompatibility_when_compatible_does_not_flag_incompatibility()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");

        // Mod has to be matched to be checked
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
            [new ModVersion(1, null, "1.0.0", null, "url", ">=3.9.0", null, 0, null, null, null)]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        mod = _sut.CheckModVersionCompatibility([mod], sptVersion).UpdatedMods[0];

        // Assert
        Assert.False(mod.Update.IsLocalSptIncompatible);
    }

    [Fact]
    public void Checkmodversioncompatibility_when_incompatible_flags_incompatibility_and_suggests_version()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");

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
            [
                new ModVersion(1, null, "1.0.0", null, "url", "~3.8.0", null, 0, null, null, null), // Installed but incompatible
                new ModVersion(2, null, "2.0.0", null, "url", "~3.9.0", null, 0, null, null, null), // Latest compatible
            ]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        mod = _sut.CheckModVersionCompatibility([mod], sptVersion).UpdatedMods[0];

        // Assert
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal("2.0.0", mod.Update.CompatibleVersionString);
        Assert.Contains("requires SPT ~3.8.0", mod.Update.IncompatibilityReason);
    }

    [Fact]
    public void Checkmodversioncompatibility_warns_when_constraint_unparseable()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");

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
            [
                new ModVersion(
                    1,
                    null,
                    "1.0.0",
                    null,
                    "url",
                    "unparseable string that breaks semver",
                    null,
                    0,
                    null,
                    null,
                    null
                ),
            ]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.False(mod.Update.IsLocalSptIncompatible);
        Assert.Contains(result.ValidationEvents, w => w.Contains("invalid version constraint"));
    }

    [Fact]
    public void Checkmodversioncompatibility_when_spt_is_prerelease_satisfies_standard_range()
    {
        // Arrange
        var sptVersion = new Version("4.0.0-rc1");
        var mod = ModFixture.CreateServerMod("test", "TestMod");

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
            [new ModVersion(1, null, "1.0.0", null, "url", "~4.0.0", null, 0, null, null, null)]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.False(mod.Update.IsLocalSptIncompatible);
        Assert.Empty(result.ValidationEvents);
    }

    [Fact]
    public void Checkmodversioncompatibility_matches_semver_equivalent_installed_version()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");
        // Local version has leading 'v'
        mod = mod with
        {
            Local = mod.Local with { LocalVersion = "v1.0.0" },
        };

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
            [
                new ModVersion(1, null, "1.0.0", null, "url", "~3.8.0", null, 0, null, null, null),
                new ModVersion(2, null, "2.0.0", null, "url", "~3.9.0", null, 0, null, null, null),
            ]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal("2.0.0", mod.Update.CompatibleVersionString);
    }

    [Fact]
    public void Checkmodversioncompatibility_when_installed_incompatible_sets_incompatible_status_compatible_version_and_download_link()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");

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
            [
                new ModVersion(1, null, "1.0.0", null, "https://download/1.0.0", "~3.8.0", null, 0, null, null, null),
                new ModVersion(2, null, "2.0.0", null, "https://download/2.0.0", "~3.9.0", null, 0, null, null, null),
            ]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.Equal("2.0.0", mod.Update.CompatibleVersionString);
        Assert.Equal("2.0.0", mod.Update.LatestVersion);
        Assert.Equal("https://download/2.0.0", mod.Update.DownloadLink);
        Assert.Contains("requires SPT ~3.8.0", mod.Update.IncompatibilityReason);
    }

    [Fact]
    public void Checkmodversioncompatibility_when_installed_version_not_in_api_falls_back_to_local_spt_version_in_package_json()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");
        mod = mod with { Local = mod.Local with { LocalVersion = "1.0.0", LocalSptVersion = "~3.8.0" } };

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
            [new ModVersion(2, null, "2.0.0", null, "https://download/2.0.0", "~3.9.0", null, 0, null, null, null)]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.Equal("Version 1.0.0 requires SPT ~3.8.0", mod.Update.IncompatibilityReason);
        Assert.Equal("2.0.0", mod.Update.CompatibleVersionString);
        Assert.Equal("2.0.0", mod.Update.LatestVersion);
        Assert.Equal("https://download/2.0.0", mod.Update.DownloadLink);
    }

    [Fact]
    public void Checkmodversioncompatibility_when_unmatched_mod_has_incompatible_local_spt_version_flags_incompatible()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");
        mod = mod with { Local = mod.Local with { LocalVersion = "1.0.0", LocalSptVersion = "~3.8.0" } };

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.Equal("Version 1.0.0 requires SPT ~3.8.0", mod.Update.IncompatibilityReason);
        Assert.Null(mod.Update.CompatibleVersionString);
    }

    [Fact]
    public void Checkmodversioncompatibility_when_matched_and_installed_version_not_in_api_and_zero_api_versions_satisfy_spt_flags_incompatible()
    {
        // Arrange
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");
        mod = mod with { Local = mod.Local with { LocalVersion = "1.0.0", LocalSptVersion = null } };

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
            [new ModVersion(1, null, "0.9.0", null, "https://download/0.9.0", "~3.8.0", null, 0, null, null, null)]
        );
        mod = mod.WithApiMatch(apiResult);

        // Act
        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        // Assert
        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.Equal("Version 1.0.0 requires SPT ~3.8.0", mod.Update.IncompatibilityReason);
        Assert.Null(mod.Update.CompatibleVersionString);
    }

    [Fact]
    public void Checkmodversioncompatibility_when_installed_absent_and_api_version_constraint_blank_uses_fallback_message()
    {
        var sptVersion = new Version("3.9.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");
        mod = mod with { Local = mod.Local with { LocalVersion = "1.0.0", LocalSptVersion = null } };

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
            [new ModVersion(1, null, "0.9.0", null, "https://download/0.9.0", "   ", null, 0, null, null, null)]
        );
        mod = mod.WithApiMatch(apiResult);

        var result = _sut.CheckModVersionCompatibility([mod], sptVersion);
        mod = result.UpdatedMods[0];

        Assert.True(mod.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, mod.Update.UpdateStatus);
        Assert.Equal("No version compatible with SPT 3.9.0", mod.Update.IncompatibilityReason);
        Assert.Null(mod.Update.CompatibleVersionString);
    }

    [Fact]
    public void Iseligibleforinstall_excludes_blocked_incompatible_mods_and_allows_unblocked_compatible_ones()
    {
        var sptVersion = new Version("4.1.0");
        var mod = ModFixture.CreateServerMod("test", "TestMod");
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
            [
                new ModVersion(1, null, "1.0.0", null, "https://download/1.0.0", "~4.0.0", null, 0, null, null, null),
                new ModVersion(2, null, "2.0.0", null, "https://download/2.0.0", "~4.1.0", null, 0, null, null, null),
            ]
        );
        mod = mod.WithApiMatch(apiResult);
        var blocking = new BlockingModInfo(99, "com.other.mod", "Other Mod", "1.0.0", "<2.0.0", null);
        mod = mod.WithBlocked(
            new BlockedUpdateMod(
                new ModUpdateVersion(1, 1, "test", "Test Mod", "test-mod", "1.0.0", null, null),
                new ModUpdateVersion(2, 1, "test", "Test Mod", "test-mod", "2.0.0", "https://download/2.0.0", null),
                "dependency_constraint_violation",
                [blocking]
            )
        );

        var validated = _sut.CheckModVersionCompatibility([mod], sptVersion).UpdatedMods[0];

        Assert.Equal("dependency_constraint_violation", validated.Update.BlockReason);
        Assert.NotNull(validated.Update.BlockingMods);
        Assert.Single(validated.Update.BlockingMods!);
        Assert.False(validated.IsEligibleForInstall());

        var unblockedIncompatible = ModFixture
            .CreateServerMod("test2", "TestMod2")
            .WithApiMatch(apiResult)
            .WithLocalSptIncompatible("Requires ~4.0.0", "2.0.0", "https://download/2.0.0");

        Assert.True(unblockedIncompatible.IsEligibleForInstall());
    }

    [Fact]
    public void Checkmodversioncompatibility_flags_suppressed_mod_when_installed_version_is_incompatible()
    {
        var sptVersion = new Version("4.0.0");
        var mod = ModFixture.CreateServerMod("test.suppressed", "SuppressedMod");
        var apiResult = new ModSearchResult(
            1,
            null,
            "SuppressedMod",
            "suppressed-mod",
            null,
            null,
            0,
            null,
            "https://sp-mod.com/mod/1/suppressed-mod",
            new ModAuthor(1, "Author", null),
            [
                new ModVersion(1, null, "1.0.0", null, "https://download/1.0.0", "~3.9.0", null, 0, null, null, null),
                new ModVersion(2, null, "2.0.0", null, "https://download/2.0.0", "~4.0.0", null, 0, null, null, null),
            ]
        );
        mod = mod.WithApiMatch(apiResult).WithUpdateSuppressed(true, IgnoreSource.User);

        var validated = _sut.CheckModVersionCompatibility([mod], sptVersion).UpdatedMods[0];

        Assert.True(validated.Update.IsLocalSptIncompatible);
        Assert.Equal(UpdateStatus.Incompatible, validated.Update.UpdateStatus);
        Assert.Equal("2.0.0", validated.Update.CompatibleVersionString);
    }

    [Fact]
    public void Di_registers_compatibility_step_before_apply_ignored_updates_step()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        CheckModsExtended.Extensions.ServiceCollectionExtensions.AddCheckModsExtendedServices(
            services,
            config,
            new CheckModsExtended.Configuration.RuntimeConfig { IsHeadless = true }
        );
        var stepTypes = services
            .Where(d => d.ServiceType == typeof(CheckModsExtended.Services.Pipeline.IWorkflowStep))
            .Select(d => d.ImplementationType)
            .ToList();

        var compatIdx = stepTypes.IndexOf(
            typeof(CheckModsExtended.Services.Pipeline.Steps.CheckModVersionCompatibilityStep)
        );
        var ignoreIdx = stepTypes.IndexOf(typeof(CheckModsExtended.Services.Pipeline.Steps.ApplyIgnoredUpdatesStep));

        Assert.True(compatIdx >= 0);
        Assert.True(ignoreIdx >= 0);
        Assert.True(compatIdx < ignoreIdx);
    }
}
