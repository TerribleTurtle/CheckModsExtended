using System;
using System.Collections.Generic;
using CheckModsExtended.Models;
using CheckModsExtended.Services.UI;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using SemanticVersioning;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Services.UI;

[Collection("Sequential")]
public sealed class VersionTableUiRendererTests : IDisposable
{
    private readonly Spectre.Console.IAnsiConsole _originalConsole;

    public VersionTableUiRendererTests()
    {
        _originalConsole = AnsiConsole.Console;
    }

    public void Dispose()
    {
        AnsiConsole.Console = _originalConsole;
    }

    [Fact]
    public void Version_table_renders_table_with_mods()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new VersionTableUiRenderer(new FakeTextRenderer());

        var mod = ModFixture.CreateClientMod("test.mod", "Test Mod");
        mod = mod.WithUpToDate(new UpToDateMod(null, 123, null, null, "1.0.0", null), null);
        mod = mod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod", "test-mod", null, null, 0, null, null, null, null)
        );

        renderer.VersionTable(new List<Mod> { mod });

        var output = console.Output;
        Assert.Contains("Test Mod", output);
        Assert.Contains("Author", output);
        Assert.Contains("1.0.0", output);
    }

    [Fact]
    public void Version_table_renders_update_available()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new VersionTableUiRenderer(new FakeTextRenderer());

        var mod = ModFixture.CreateClientMod("test.mod", "Test Mod Update");
        mod = mod.WithSafeToUpdate(
            new SafeToUpdateMod(null, new ModUpdateVersion(null, 123, null, null, null, "2.0.0", null, null), null)
        );
        mod = mod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod Update", "test-mod", null, null, 0, null, null, null, null)
        );

        renderer.VersionTable(new List<Mod> { mod });

        var output = console.Output;
        Assert.Contains("Updates available", output);
        Assert.Contains("Test Mod Update", output);
        Assert.Contains("2.0.0", output);
    }

    [Fact]
    public void Version_compatibility_results_renders_incompatible()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new VersionTableUiRenderer(new FakeTextRenderer());

        var mod = ModFixture.CreateClientMod("test.mod", "Incompatible Mod");
        mod = mod.WithLocalSptIncompatible("Requires SPT 4.0.0", "1.1.0");

        renderer.VersionCompatibilityResults(new List<Mod> { mod }, new SemanticVersioning.Version(3, 9, 0));

        var output = console.Output;
        Assert.Contains("Incompatible mods", output);
        Assert.Contains("Incompatible Mod", output);
        Assert.Contains("Requires SPT 4.0.0", output);
    }

    [Fact]
    public void Version_table_renders_blocked_and_suppressed_updates_with_dependency_changes()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new VersionTableUiRenderer(new FakeTextRenderer());

        var mod = ModFixture.CreateClientMod("test.mod", "Test Mod Update");

        mod = mod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod Update", "test-mod", null, null, 0, null, null, null, null)
        );
        mod = mod.WithSafeToUpdate(
            new SafeToUpdateMod(
                new ModUpdateVersion(null, 123, null, null, null, "1.0.0", null, null),
                new ModUpdateVersion(null, 123, null, null, null, "2.0.0", null, null),
                "Major update"
            )
        );

        mod = mod with
        {
            Update = mod.Update with
            {
                UpdateStatus = UpdateStatus.UpdateBlocked,
                BlockReason = "Blocked by dependency",
                BlockingMods = [new BlockingModInfo(123, "dep", "dependency", "1.0.0", "1.0.0", null)],
                UpdateSuppressed = true,
            },
        };

        var depDelta = new UpdateDependencyDelta(
            new List<DependencyChange>
            {
                new DependencyChange
                {
                    Name = "New Dep",
                    Guid = "new.dep",
                    ModId = 1,
                    Slug = "new-dep",
                    RecommendedVersion = "1.0.0",
                    InstallState = DependencyInstallState.NotInstalled,
                },
            },
            new List<DependencyChange>
            {
                new DependencyChange
                {
                    Name = "Old Dep",
                    Guid = "old.dep",
                    ModId = 2,
                    Slug = "old-dep",
                    RecommendedVersion = "1.0.0",
                    InstallState = DependencyInstallState.NotInstalled,
                },
            }
        );
        mod = mod.WithUpdateDependencyChanges(depDelta);

        renderer.VersionTable(new List<Mod> { mod });

        var output = console.Output;
        Assert.Contains("Blocked by dependency", output);
        Assert.Contains("ignored", output);
        Assert.Contains("Dependency changes", output);
        Assert.Contains("New Dep", output);
        Assert.Contains("Old Dep no longer required", output);
    }

    [Fact]
    public void Format_version_display_returns_incompatible_when_incompatible_without_compatible_version()
    {
        var modWithStatus = ModFixture.CreateClientMod("test.mod", "Incompatible Mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.Incompatible, CompatibleVersionString = null },
        };
        var modWithFlag = ModFixture.CreateClientMod("test.mod2", "Incompatible Mod 2") with
        {
            Update = new ModUpdateState { IsLocalSptIncompatible = true, CompatibleVersionString = null },
        };

        var resultStatus = VersionTableUiRenderer.FormatVersionDisplay(modWithStatus);
        var resultFlag = VersionTableUiRenderer.FormatVersionDisplay(modWithFlag);

        Assert.Equal("[red]✗ Incompatible[/]", resultStatus);
        Assert.Equal("[red]✗ Incompatible[/]", resultFlag);
    }

    [Fact]
    public void Format_version_display_returns_version_with_incompatible_when_compatible_version_present()
    {
        var modWithStatus = ModFixture.CreateClientMod("test.mod", "Incompatible Mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.Incompatible, CompatibleVersionString = "1.3.0" },
        };
        var modWithFlag = ModFixture.CreateClientMod("test.mod2", "Incompatible Mod 2") with
        {
            Update = new ModUpdateState { IsLocalSptIncompatible = true, CompatibleVersionString = "1.3.0" },
        };

        var resultStatus = VersionTableUiRenderer.FormatVersionDisplay(modWithStatus);
        var resultFlag = VersionTableUiRenderer.FormatVersionDisplay(modWithFlag);

        Assert.Equal("[red]✗ 1.3.0 (Incompatible)[/]", resultStatus);
        Assert.Equal("[red]✗ 1.3.0 (Incompatible)[/]", resultFlag);
    }

    [Fact]
    public void Format_version_display_enforces_c1_semantic_colors_and_glyphs()
    {
        var upToDate = ModFixture.CreateClientMod("m.up", "Up") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate, LatestVersion = "1.0.0" },
        };
        var updateAvail = ModFixture.CreateClientMod("m.avail", "Avail") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateAvailable, LatestVersion = "2.0.0" },
        };
        var blocked = ModFixture.CreateClientMod("m.blocked", "Blocked") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateBlocked, LatestVersion = "2.0.0" },
        };
        var newer = ModFixture.CreateClientMod("m.newer", "Newer") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.NewerInstalled, LatestVersion = "1.0.0" },
        };
        var ignoredUser = ModFixture.CreateClientMod("m.ignored1", "Ignored1") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                UpdateSuppressed = true,
                UpdateSuppressedSource = IgnoreSource.User,
            },
        };
        var ignoredCommunity = ModFixture.CreateClientMod("m.ignored2", "Ignored2") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                UpdateSuppressed = true,
                UpdateSuppressedSource = IgnoreSource.Remote,
            },
        };

        Assert.Equal("[green]✓ 1.0.0[/]", VersionTableUiRenderer.FormatVersionDisplay(upToDate));
        var updateMarkup = VersionTableUiRenderer.FormatVersionDisplay(updateAvail);
        Assert.Equal("[yellow]↑ 2.0.0[/]", updateMarkup);
        Assert.DoesNotContain("[red]", updateMarkup);
        Assert.Equal("[darkorange]⊘ 2.0.0[/]", VersionTableUiRenderer.FormatVersionDisplay(blocked));
        Assert.Equal("[blue]1.0.0[/]", VersionTableUiRenderer.FormatVersionDisplay(newer));
        Assert.Equal("[grey]— 2.0.0 (Ignored by You)[/]", VersionTableUiRenderer.FormatVersionDisplay(ignoredUser));
        Assert.Equal(
            "[grey]— 2.0.0 (Ignored by Community)[/]",
            VersionTableUiRenderer.FormatVersionDisplay(ignoredCommunity)
        );
    }

    [Fact]
    public void Version_table_uses_rounded_border_compact_summary_and_short_osc8_links()
    {
        var console = new TestConsole();
        console.Profile.Capabilities.Unicode = true;
        console.Profile.Capabilities.Links = true;
        AnsiConsole.Console = console;
        var renderer = new VersionTableUiRenderer(new FakeTextRenderer());

        var mod = ModFixture.CreateClientMod("test.mod", "Test Mod Update");
        mod = mod.WithSafeToUpdate(
            new SafeToUpdateMod(
                null,
                new ModUpdateVersion(
                    null,
                    123,
                    null,
                    null,
                    null,
                    "2.0.0",
                    "https://example.com/test-mod-2.0.0.zip",
                    null
                ),
                null
            )
        );
        mod = mod.WithApiMatch(
            new ModSearchResult(123, null, "Test Mod Update", "test-mod", null, null, 0, null, null, null, null)
        );

        renderer.VersionTable(new List<Mod> { mod });

        var output = console.Output;
        Assert.Contains("╭", output);
        Assert.DoesNotContain("Scroll up to read details", output);
        Assert.Contains("Summary:", output);
        Assert.Contains("Download archive", output);
        Assert.DoesNotContain("https://example.com/test-mod-2.0.0.zip", output);
    }

    [Fact]
    public void Version_table_handles_null_latest_version_and_null_dto_strings_without_throwing()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new VersionTableUiRenderer(new FakeTextRenderer());

        var nullUpdateMod = ModFixture
            .CreateClientMod("null.update", "NullUpdateMod")
            .WithApiMatch(
                new ModSearchResult(10, null, "NullUpdateMod", "null-update", null, null, 0, null, null, null, null)
            )
            .WithSafeToUpdate(new SafeToUpdateMod(null, null, null));

        var nullBlockedMod = ModFixture
            .CreateClientMod("null.blocked", "NullBlockedMod")
            .WithApiMatch(
                new ModSearchResult(11, null, "NullBlockedMod", "null-blocked", null, null, 0, null, null, null, null)
            )
            .WithBlocked(
                new BlockedUpdateMod(
                    null,
                    null,
                    "dependency_constraint_violation",
                    [new BlockingModInfo(99, "blocker.guid", null!, "1.0.0", null!, null)]
                )
            );

        Assert.False(nullUpdateMod.HasUpdateCandidate());
        Assert.False(nullUpdateMod.IsEligibleForInstall());

        renderer.VersionTable([nullUpdateMod, nullBlockedMod]);

        Assert.Contains("NullUpdateMod", console.Output);
        Assert.Contains("NullBlockedMod", console.Output);
        Assert.Contains("Unknown", console.Output);
    }
}
