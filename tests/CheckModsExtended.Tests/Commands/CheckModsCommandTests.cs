using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using Spectre.Console.Cli;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

[Collection("Sequential")]
public sealed class CheckModsCommandTests
{
    private Task<int> RunExecuteAsync(
        CheckModsCommand command,
        CommandContext context,
        CheckModsCommand.Settings settings,
        CancellationToken cancellationToken
    )
    {
        return command.ExecuteAsync(context, settings, cancellationToken);
    }

    [Fact]
    public async Task ExecuteAsync_WithSptPath_PassesArgsToOrchestrator()
    {
        // Arrange
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn.SptPath = "test/path";
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();

        var command = new CheckModsCommand(fakeOrchestrator, fakeWorkflow, fakeScanCache, fakeCacheManager);
        var settings = new CheckModsCommand.Settings { SptPath = "test/path" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.ExitRequested, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_RescanChoice_ClearsCachesAndLoops()
    {
        // Arrange
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = new List<Mod>(),
        };

        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();
        var customWorkflow = new StatefulFakeWorkflow();

        var command = new CheckModsCommand(fakeOrchestrator, customWorkflow, fakeScanCache, fakeCacheManager);
        var settings = new CheckModsCommand.Settings();

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(2, fakeOrchestrator.RunCallCount);
        Assert.Equal(2, customWorkflow.CallCount);
        Assert.True(fakeScanCache.ClearCallCount > 0);
        Assert.True(fakeCacheManager.ClearCallCount > 0);
    }

    [Fact]
    public async Task ExecuteAsync_LaunchWebGui_ReturnsWebGuiExitCode()
    {
        // Arrange
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = new List<Mod>(),
        };

        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.LaunchWebGui };
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();

        var command = new CheckModsCommand(fakeOrchestrator, fakeWorkflow, fakeScanCache, fakeCacheManager);
        var settings = new CheckModsCommand.Settings();

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.LaunchWebGui, exitCode);
    }

    /// <summary>
    /// Verifies that when the SPT installation is invalid, InvalidPath exit code is returned.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_When_IsInvalidSptInstallation_returns_invalid_path_exit_code()
    {
        // Arrange
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            IsInvalidSptInstallation = true,
            Mods = new List<Mod>(),
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow();
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();

        var command = new CheckModsCommand(fakeOrchestrator, fakeWorkflow, fakeScanCache, fakeCacheManager);
        var settings = new CheckModsCommand.Settings();

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.InvalidPath, exitCode);
    }

    /// <summary>
    /// Verifies that DetermineIsHeadless returns true when output is redirected.
    /// </summary>
    [Fact]
    public void DetermineIsHeadless_When_OutputRedirected_ReturnsTrue()
    {
        var originalOut = Console.Out;
        try
        {
            using var sw = new System.IO.StringWriter();
            Console.SetOut(sw);
            Assert.True(Console.IsOutputRedirected);

            var isHeadless = Program.DetermineIsHeadless(new RuntimeConfig(), []);
            Assert.True(isHeadless);
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    /// <summary>
    /// Verifies that DetermineIsHeadless returns true when args contain --no-prompt or -y.
    /// </summary>
    [Fact]
    public void DetermineIsHeadless_When_NoPromptArg_ReturnsTrue()
    {
        Assert.True(Program.DetermineIsHeadless(new RuntimeConfig(), ["--no-prompt"]));
        Assert.True(Program.DetermineIsHeadless(new RuntimeConfig(), ["-y"]));
    }

    /// <summary>
    /// Verifies that DetermineIsHeadless returns true when RuntimeConfig.IsHeadless is set.
    /// </summary>
    [Fact]
    public void DetermineIsHeadless_When_RuntimeConfigIsHeadless_ReturnsTrue()
    {
        var config = new RuntimeConfig { IsHeadless = true };
        Assert.True(Program.DetermineIsHeadless(config, []));
    }

    /// <summary>
    /// Verifies that CheckModsInterceptor copies Debug setting to RuntimeConfig.
    /// </summary>
    [Fact]
    public void CheckModsInterceptor_Sets_IsDebug_FromGlobalSettings()
    {
        var runtimeConfig = new RuntimeConfig();
        var interceptor = new CheckModsInterceptor(runtimeConfig);
        var settings = new GlobalSettings { Debug = true };

        interceptor.Intercept(null!, settings);

        Assert.True(runtimeConfig.IsDebug);
    }

    /// <summary>
    /// Verifies that CheckModsInterceptor sets IsHeadless for non-table format.
    /// </summary>
    [Fact]
    public void CheckModsInterceptor_Sets_IsHeadless_ForNonTableFormat()
    {
        var runtimeConfig = new RuntimeConfig();
        var interceptor = new CheckModsInterceptor(runtimeConfig);
        var settings = new GlobalSettings { Format = "json" };

        interceptor.Intercept(null!, settings);

        Assert.True(runtimeConfig.IsHeadless);
    }

    [Fact]
    public async Task ExecuteAsync_When_spt_path_is_null_returns_invalid_path_exit_code()
    {
        // Arrange
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = null,
            Mods = new List<Mod>(),
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow();
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();

        var command = new CheckModsCommand(fakeOrchestrator, fakeWorkflow, fakeScanCache, fakeCacheManager);
        var settings = new CheckModsCommand.Settings();

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.InvalidPath, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_incompatible_when_incompatible_mod_returns_incompatible_exit_code()
    {
        // Arrange
        var mod = ModFixture.CreateServerMod("test.guid") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.Incompatible },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [mod],
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "incompatible" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.IncompatibleMods, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_incompatible_when_missing_dependency_returns_incompatible_exit_code()
    {
        // Arrange
        var mod = ModFixture.CreateServerMod("test.guid") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [mod],
            DependencyAnalysis = new DependencyAnalysisResult
            {
                MissingDependencies =
                [
                    new MissingDependency
                    {
                        Name = "MissingMod",
                        Guid = "missing.mod",
                        ModId = 123,
                        Slug = "missing-mod",
                        RecommendedVersion = "1.0.0",
                    },
                ],
            },
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "incompatible" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.IncompatibleMods, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_incompatible_when_conflicting_dependency_returns_incompatible_exit_code()
    {
        // Arrange
        var mod = ModFixture.CreateServerMod("test.guid") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [mod],
            DependencyAnalysis = new DependencyAnalysisResult
            {
                Conflicts =
                [
                    new DependencyConflict
                    {
                        ModName = "ConflictMod",
                        ModGuid = "conflict.mod",
                        Description = "Version constraint conflict detected",
                        DependencyInfo = new ModDependency(
                            456,
                            "conflict.mod",
                            "ConflictMod",
                            "conflict-mod",
                            null,
                            true,
                            null
                        ),
                    },
                ],
            },
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "incompatible" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.IncompatibleMods, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_incompatible_does_not_fail_on_optional_future_update_dependency_delta()
    {
        // Arrange: installed loadout is healthy (no DependencyAnalysis issues), only an optional update adds a dep
        var futureDep = new DependencyChange
        {
            Name = "FutureDep",
            Guid = "future.dep",
            ModId = 789,
            Slug = "future-dep",
            RecommendedVersion = "1.0.0",
            InstallState = DependencyInstallState.NotInstalled,
            Conflict = false,
        };
        var mod = ModFixture.CreateServerMod("test.guid") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                UpdateDependencyChanges = new UpdateDependencyDelta([futureDep], []),
            },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = Array.Empty<string>(),
                SptPath = "test/path",
                Mods = [mod],
                DependencyAnalysis = new DependencyAnalysisResult(),
            },
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "incompatible" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.ExitRequested, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_outdated_when_incompatible_mod_returns_incompatible_exit_code()
    {
        // Arrange
        var incompatibleMod = ModFixture.CreateServerMod("incompatible.mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.Incompatible },
        };
        var outdatedMod = ModFixture.CreateServerMod("outdated.mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateAvailable },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [incompatibleMod, outdatedMod],
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "outdated" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert: Incompatible takes precedence over outdated
        Assert.Equal(ExitCodes.IncompatibleMods, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_outdated_when_update_available_returns_updates_available_exit_code()
    {
        // Arrange
        var outdatedMod = ModFixture.CreateServerMod("outdated.mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateAvailable },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [outdatedMod],
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "outdated" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.UpdatesAvailable, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_outdated_when_no_issues_returns_exit_requested()
    {
        // Arrange
        var upToDateMod = ModFixture.CreateServerMod("uptodate.mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [upToDateMod],
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "outdated" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.ExitRequested, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_With_type_filter_sets_runtime_config_component_filter()
    {
        // Arrange
        var runtimeConfig = new RuntimeConfig();
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [],
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager(),
            runtimeConfig
        );
        var settings = new CheckModsCommand.Settings { Type = "server" };

        // Act
        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal("server", runtimeConfig.ComponentFilter);
    }

    [Fact]
    public async Task ExecuteAsync_When_InstallSafeUpdates_InstallsUpdates_RendersResults_AndClearsCaches()
    {
        var mod = ModFixture.CreateServerMod("safe.mod", name: "SafeMod") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/mod.zip",
            },
        };

        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = [],
            SptPath = "test/path",
            Mods = [mod],
        };

        var customWorkflow = new ChoiceSequenceWorkflow([EndOfRunChoice.InstallSafeUpdates, EndOfRunChoice.Exit]);
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();
        var fakeInstaller = new RecordingModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };

        var command = new CheckModsCommand(
            fakeOrchestrator,
            customWorkflow,
            fakeScanCache,
            fakeCacheManager,
            runtimeConfig,
            fakeInstaller
        );

        var exitCode = await RunExecuteAsync(command, null!, new CheckModsCommand.Settings(), CancellationToken.None);

        Assert.Equal(ExitCodes.ExitRequested, exitCode);
        Assert.Equal(2, fakeOrchestrator.RunCallCount);
        Assert.Single(fakeInstaller.InstalledMods);
        Assert.Equal("SafeMod", fakeInstaller.InstalledMods[0].DisplayName);
        Assert.True(fakeScanCache.ClearCallCount > 0);
        Assert.True(fakeCacheManager.ClearCallCount > 0);
    }

    [Fact]
    public async Task ExecuteAsync_With_fail_on_outdated_ignores_suppressed_updates()
    {
        var suppressedOutdatedMod = ModFixture.CreateServerMod("suppressed.mod") with
        {
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpdateAvailable, UpdateSuppressed = true },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator();
        fakeOrchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = Array.Empty<string>(),
            SptPath = "test/path",
            Mods = [suppressedOutdatedMod],
        };
        var fakeWorkflow = new FakeIgnoredUpdateWorkflow { ChoiceToReturn = EndOfRunChoice.Exit };
        var command = new CheckModsCommand(
            fakeOrchestrator,
            fakeWorkflow,
            new FakePluginScanCache(),
            new FakeCacheManager()
        );
        var settings = new CheckModsCommand.Settings { FailOn = "outdated" };

        var exitCode = await RunExecuteAsync(command, null!, settings, CancellationToken.None);

        Assert.Equal(ExitCodes.ExitRequested, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_When_InstallSafeUpdates_ForwardsComponentTypeFilter_AndInstallsSptCompatibleUpdates()
    {
        var compatMod = ModFixture.CreateServerMod("compat.mod", name: "CompatMod") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = "2.1.0",
                LatestVersion = "3.0.0",
                DownloadLink = "https://example.com/compat-2.1.0.zip",
            },
        };

        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = "test/path",
                Mods = [compatMod],
            },
        };

        var customWorkflow = new ChoiceSequenceWorkflow([EndOfRunChoice.InstallSafeUpdates, EndOfRunChoice.Exit]);
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();
        var fakeInstaller = new RecordingModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };

        var command = new CheckModsCommand(
            fakeOrchestrator,
            customWorkflow,
            fakeScanCache,
            fakeCacheManager,
            runtimeConfig,
            fakeInstaller
        );

        var exitCode = await RunExecuteAsync(
            command,
            null!,
            new CheckModsCommand.Settings { Type = "server" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.ExitRequested, exitCode);
        Assert.Single(fakeInstaller.Calls);
        Assert.Equal("CompatMod", fakeInstaller.Calls[0].Mod.DisplayName);
        Assert.Equal("server", fakeInstaller.Calls[0].Options.ComponentFilter);
    }

    private sealed class ChoiceSequenceWorkflow(IReadOnlyList<EndOfRunChoice> choices)
        : CheckModsExtended.Services.Interfaces.IIgnoredUpdateWorkflow
    {
        private int _index;

        public Task<EndOfRunChoice> RunAsync(IReadOnlyList<Mod>? mods, CancellationToken cancellationToken = default)
        {
            var choice = _index < choices.Count ? choices[_index++] : EndOfRunChoice.Exit;
            return Task.FromResult(choice);
        }
    }

    private sealed class RecordingModInstallerService : IModInstallerService
    {
        public List<Mod> InstalledMods { get; } = [];
        public List<(Mod Mod, ModInstallOptions Options)> Calls { get; } = [];

        public Task<ModInstallResult> InstallModUpdateAsync(
            Mod mod,
            string sptPath,
            ModInstallOptions options,
            CancellationToken cancellationToken = default
        )
        {
            InstalledMods.Add(mod);
            Calls.Add((mod, options));
            return Task.FromResult(
                new ModInstallResult(
                    ModName: mod.DisplayName,
                    ApiModId: mod.Api.ApiModId,
                    OldVersion: mod.Local.LocalVersion,
                    NewVersion: mod.Update.LatestVersion ?? "1.1.0",
                    Success: true,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: null,
                    BackupPath: null,
                    ConfigNotices: []
                )
            );
        }
    }

    private sealed class StatefulFakeWorkflow : CheckModsExtended.Services.Interfaces.IIgnoredUpdateWorkflow
    {
        public int CallCount { get; private set; }

        public Task<EndOfRunChoice> RunAsync(IReadOnlyList<Mod>? mods, CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (CallCount == 1)
            {
                return Task.FromResult(EndOfRunChoice.Rescan);
            }

            return Task.FromResult(EndOfRunChoice.Exit);
        }
    }

    private sealed class MutatingStoreWorkflow(Func<Task> mutation, EndOfRunChoice choice) : IIgnoredUpdateWorkflow
    {
        public async Task<EndOfRunChoice> RunAsync(
            IReadOnlyList<Mod>? mods,
            CancellationToken cancellationToken = default
        )
        {
            await mutation();
            return choice;
        }
    }

    [Fact]
    public async Task ExecuteAsync_resyncs_mods_from_ignore_store_and_persists_scan_cache_before_exit_and_gui_launch()
    {
        var outdatedMod = ModFixture.CreateServerMod("outdated.mod", "OutdatedMod", "1.0.0") with
        {
            Status = ModStatus.Verified,
            Api = new ForgeApiMetadata { ApiModId = 77, ApiName = "OutdatedMod" },
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/outdated.zip",
                UpdateSuppressed = false,
            },
        };

        var ignoreStore = new FakeIgnoredUpdateStore();
        var scanCache = new FakeScanCacheService();
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = "test/path",
                Mods = [outdatedMod],
            },
        };

        // User ignores mod 77 inside RunAsync, then exits with --fail-on outdated
        var workflowIgnore = new MutatingStoreWorkflow(
            () =>
                ignoreStore.SaveAsync([
                    new IgnoredUpdate(77, "1.0.0", "2.0.0", "OutdatedMod", Source: IgnoreSource.User),
                ]),
            EndOfRunChoice.Exit
        );

        var cmdIgnore = new CheckModsCommand(
            orchestrator,
            workflowIgnore,
            new FakePluginScanCache(),
            new FakeCacheManager(),
            new RuntimeConfig { IsHeadless = true },
            null,
            ignoreStore,
            scanCache
        );

        var exitAfterIgnore = await RunExecuteAsync(
            cmdIgnore,
            null!,
            new CheckModsCommand.Settings { FailOn = "outdated" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.ExitRequested, exitAfterIgnore);
        Assert.NotNull(scanCache.SavedRecord);
        Assert.True(Assert.Single(scanCache.SavedRecord!.Response.Mods).IsIgnored);

        // Now user unchecks mod 77 inside RunAsync on a pre-suppressed mod, then exits with --fail-on outdated
        var preSuppressedMod = outdatedMod.WithUpdateSuppressed(true, IgnoreSource.User);
        orchestrator.ContextToReturn = new UpdateWorkflowContext
        {
            Args = [],
            SptPath = "test/path",
            Mods = [preSuppressedMod],
        };
        var workflowUnignore = new MutatingStoreWorkflow(() => ignoreStore.SaveAsync([]), EndOfRunChoice.Exit);
        var cmdUnignore = new CheckModsCommand(
            orchestrator,
            workflowUnignore,
            new FakePluginScanCache(),
            new FakeCacheManager(),
            new RuntimeConfig { IsHeadless = true },
            null,
            ignoreStore,
            scanCache
        );

        var exitAfterUnignore = await RunExecuteAsync(
            cmdUnignore,
            null!,
            new CheckModsCommand.Settings { FailOn = "outdated" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.UpdatesAvailable, exitAfterUnignore);
        Assert.False(Assert.Single(scanCache.SavedRecord!.Response.Mods).IsIgnored);
    }

    [Fact]
    public async Task ExecuteAsync_When_InstallSafeUpdates_ConfirmsViaPromptService_AndSkipsWhenDeclined()
    {
        var mod = ModFixture.CreateServerMod("safe.mod", name: "SafeMod") with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = "https://example.com/mod.zip",
            },
        };

        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = "test/path",
                Mods = [mod],
            },
        };

        var fakePromptDecline = new FakeModCheckReporter { PromptConfirmInstallUpdatesResult = false };
        var fakeInstallerDecline = new RecordingModInstallerService();
        var fakeScanCache = new FakePluginScanCache();
        var fakeCacheManager = new FakeCacheManager();
        var workflowChoices = new StatefulSequenceWorkflow([EndOfRunChoice.InstallSafeUpdates, EndOfRunChoice.Exit]);
        var cmdDecline = new CheckModsCommand(
            fakeOrchestrator,
            workflowChoices,
            fakeScanCache,
            fakeCacheManager,
            new RuntimeConfig { IsHeadless = false },
            fakeInstallerDecline,
            promptService: fakePromptDecline
        )
        {
            IsConsoleRedirected = static () => false,
        };

        var declineExit = await RunExecuteAsync(
            cmdDecline,
            null!,
            new CheckModsCommand.Settings(),
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.ExitRequested, declineExit);
        Assert.Equal(1, fakeOrchestrator.RunCallCount);
        Assert.Equal(2, workflowChoices.CallCount);
        Assert.Equal(0, fakeScanCache.ClearCallCount);
        Assert.Equal(0, fakeCacheManager.ClearCallCount);
        Assert.Single(fakePromptDecline.ConfirmInstallCalls);
        Assert.Empty(fakeInstallerDecline.InstalledMods);
    }

    [Fact]
    public async Task ExecuteAsync_clears_ignore_store_cache_on_rescan_and_skips_full_cache_save_on_filtered_scan()
    {
        var mod = ModFixture.CreateServerMod("test.mod", "TestMod", "1.0.0") with
        {
            Status = ModStatus.Verified,
            Api = new ForgeApiMetadata { ApiModId = 55, ApiName = "TestMod" },
        };
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = "test/path",
                Mods = [mod],
            },
        };
        var trackingIgnoreStore = new ClearTrackingIgnoredUpdateStore();
        var scanCache = new FakeScanCacheService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var workflow = new StatefulSequenceWorkflow([EndOfRunChoice.Rescan, EndOfRunChoice.Exit]);
        var command = new CheckModsCommand(
            fakeOrchestrator,
            workflow,
            new FakePluginScanCache(),
            new FakeCacheManager(),
            runtimeConfig,
            ignoredUpdateStore: trackingIgnoreStore,
            scanCacheService: scanCache
        );

        var exitCode = await RunExecuteAsync(
            command,
            null!,
            new CheckModsCommand.Settings { Type = "server" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.ExitRequested, exitCode);
        Assert.Equal(1, trackingIgnoreStore.ClearCacheCalls);
        Assert.Null(scanCache.SavedRecord);
    }

    [Fact]
    public async Task ExecuteAsync_skips_ignored_workflow_on_zero_mod_structured_run()
    {
        var fakeOrchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = "test/path",
                Mods = [],
                NoModsFound = true,
            },
        };
        var workflow = new StatefulSequenceWorkflow([EndOfRunChoice.Exit]);
        var command = new CheckModsCommand(
            fakeOrchestrator,
            workflow,
            new FakePluginScanCache(),
            new FakeCacheManager(),
            new RuntimeConfig { Format = "json", IsHeadless = true }
        );

        var exitCode = await RunExecuteAsync(
            command,
            null!,
            new CheckModsCommand.Settings { Format = "json" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(0, workflow.CallCount);
    }

    [Fact]
    public void Program_preparses_structured_format_enables_headless_and_writes_errors_to_stderr()
    {
        Assert.Equal("json", Program.ResolveFormatFromArgs(["cli", "-f", "json"]));
        Assert.Equal("csv", Program.ResolveFormatFromArgs(["cli", "--format", "csv"]));
        Assert.Equal("json", Program.ResolveFormatFromArgs(["cli", "--format=json"]));
        Assert.Equal("csv", Program.ResolveFormatFromArgs(["cli", "-f=csv"]));
        Assert.Equal("table", Program.ResolveFormatFromArgs(["cli"]));

        Assert.True(Program.DetermineIsHeadless(new RuntimeConfig(), ["-f", "json"]));
        Assert.True(Program.DetermineIsHeadless(new RuntimeConfig(), ["--format=csv"]));

        using var errWriter = new System.IO.StringWriter();
        Program.WriteStructuredFatalError(new InvalidOperationException("boom"), false, "logs/app.log", errWriter);
        Program.WriteCancellationMessage(true, errWriter);

        var stderr = errWriter.ToString();
        Assert.Contains("boom", stderr);
        Assert.Contains("logs/app.log", stderr);
        Assert.Contains("Cancellation requested", stderr);
    }

    private sealed class ClearTrackingIgnoredUpdateStore : IIgnoredUpdateStore
    {
        public int ClearCacheCalls { get; private set; }

        public Task<IReadOnlyList<IgnoredUpdate>> LoadAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<IgnoredUpdate>>([]);
        }

        public Task<bool> IsIgnoredAsync(Mod mod, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(false);
        }

        public Task<IgnoredUpdate?> GetIgnoredUpdateAsync(Mod mod, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IgnoredUpdate?>(null);
        }

        public Task SaveAsync(IReadOnlyList<IgnoredUpdate> entries, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task<int> SyncRemoteIgnoresAsync(
            IReadOnlyList<IgnoredUpdate> incoming,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(0);
        }

        public Task<int> MergeWithoutOverwriteAsync(
            IReadOnlyList<IgnoredUpdate> incoming,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(0);
        }

        public void ClearCache()
        {
            ClearCacheCalls++;
        }
    }

    private sealed class StatefulSequenceWorkflow(IReadOnlyList<EndOfRunChoice> choices) : IIgnoredUpdateWorkflow
    {
        public int CallCount { get; private set; }

        public Task<EndOfRunChoice> RunAsync(IReadOnlyList<Mod>? mods, CancellationToken cancellationToken = default)
        {
            var choice = CallCount < choices.Count ? choices[CallCount] : EndOfRunChoice.Exit;
            CallCount++;
            return Task.FromResult(choice);
        }
    }
}
