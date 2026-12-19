using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

[Collection("Sequential")]
public sealed class UpdateModsCommandTests
{
    private static Mod CreateTestMod(
        string name = "TestMod",
        int? apiModId = 123,
        string guid = "com.author.testmod",
        string localVersion = "1.0.0",
        string latestVersion = "1.1.0",
        bool updateSuppressed = false,
        UpdateStatus status = UpdateStatus.UpdateAvailable
    )
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = guid,
                FilePath = $"user\\mods\\{name}\\package.json",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = localVersion,
            },
            Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = name },
            Update = new ModUpdateState
            {
                LatestVersion = latestVersion,
                DownloadLink = "https://example.com/download.zip",
                UpdateStatus = status,
                UpdateSuppressed = updateSuppressed,
            },
        };
    }

    [Fact]
    public void Di_resolves_all_registered_commands()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        CheckModsExtended.Extensions.ServiceCollectionExtensions.AddCheckModsExtendedServices(
            services,
            config,
            new RuntimeConfig()
        );
        var sp = services.BuildServiceProvider();
        var checkCmd =
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<CheckModsCommand>(
                sp
            );
        var updateCmd =
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<UpdateModsCommand>(
                sp
            );
        var rollbackCmd =
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<RollbackModsCommand>(
                sp
            );
        Assert.NotNull(checkCmd);
        Assert.NotNull(updateCmd);
        Assert.NotNull(rollbackCmd);
    }

    /// <summary>
    /// Verifies that when the SPT installation is invalid, InvalidPath exit code is returned.
    /// </summary>
    [Fact]
    public async Task Execute_async_when_spt_installation_invalid_returns_invalid_path()
    {
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                IsInvalidSptInstallation = true,
                Mods = [],
            },
        };
        var installer = new FakeModInstallerService();
        var command = new UpdateModsCommand(orchestrator, installer);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.InvalidPath, exitCode);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task Execute_async_when_path_invalid_returns_invalid_path()
    {
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext { Args = [], SptPath = null },
        };
        var installer = new FakeModInstallerService();
        var command = new UpdateModsCommand(orchestrator, installer);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = "invalid/path" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.InvalidPath, exitCode);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task Execute_async_when_path_or_spt_invalid_reports_error_in_table_mode_and_stays_silent_in_json()
    {
        var originalConsole = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        try
        {
            var missingPathConsole = new Spectre.Console.Testing.TestConsole();
            Spectre.Console.AnsiConsole.Console = missingPathConsole;
            var missingOrchestrator = new FakeUpdateWorkflowOrchestrator
            {
                ContextToReturn = new UpdateWorkflowContext { Args = [], SptPath = null },
            };
            var commandMissing = new UpdateModsCommand(
                missingOrchestrator,
                new FakeModInstallerService(),
                new RuntimeConfig { Format = "table" }
            );

            var missingExit = await commandMissing.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings { SptPath = "missing/spt" },
                CancellationToken.None
            );

            Assert.Equal(ExitCodes.InvalidPath, missingExit);
            Assert.Contains("missing/spt", missingPathConsole.Output);

            var invalidSptConsole = new Spectre.Console.Testing.TestConsole();
            Spectre.Console.AnsiConsole.Console = invalidSptConsole;
            var invalidSptOrchestrator = new FakeUpdateWorkflowOrchestrator
            {
                ContextToReturn = new UpdateWorkflowContext
                {
                    Args = [],
                    SptPath = @"C:\Games\BrokenSpt",
                    IsInvalidSptInstallation = true,
                    Mods = [],
                },
            };
            var commandInvalidSpt = new UpdateModsCommand(
                invalidSptOrchestrator,
                new FakeModInstallerService(),
                new RuntimeConfig { Format = "table" }
            );

            var invalidSptExit = await commandInvalidSpt.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings { SptPath = @"C:\Games\BrokenSpt" },
                CancellationToken.None
            );

            Assert.Equal(ExitCodes.InvalidPath, invalidSptExit);
            Assert.Contains(@"C:\Games\BrokenSpt", invalidSptConsole.Output);

            var jsonConsole = new Spectre.Console.Testing.TestConsole();
            Spectre.Console.AnsiConsole.Console = jsonConsole;
            using var jsonSw = new StringWriter();
            Console.SetOut(jsonSw);
            var commandJson = new UpdateModsCommand(
                invalidSptOrchestrator,
                new FakeModInstallerService(),
                new RuntimeConfig { Format = "json" }
            );

            var jsonExit = await commandJson.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings { SptPath = @"C:\Games\BrokenSpt", Format = "json" },
                CancellationToken.None
            );

            Assert.Equal(ExitCodes.InvalidPath, jsonExit);
            Assert.Equal(string.Empty, jsonConsole.Output);
        }
        finally
        {
            Console.SetOut(originalOut);
            Spectre.Console.AnsiConsole.Console = originalConsole;
        }
    }

    [Fact]
    public async Task Execute_async_when_all_updates_succeed_returns_success()
    {
        var mod = CreateTestMod();
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        Assert.Equal(@"C:\Games\SPT", installer.Calls[0].SptPath);
    }

    [Fact]
    public async Task Execute_async_when_any_update_fails_returns_error()
    {
        var mod = CreateTestMod();
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService
        {
            ResultFactory = m => new ModInstallResult(
                ModName: m.DisplayName,
                ApiModId: m.Api.ApiModId,
                OldVersion: m.Local.LocalVersion,
                NewVersion: m.Update.LatestVersion ?? "1.1.0",
                Success: false,
                RolledBack: true,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: "Failed to download",
                BackupPath: null,
                ConfigNotices: []
            ),
        };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Single(installer.Calls);
    }

    [Fact]
    public async Task Execute_async_filters_by_mod_id()
    {
        var mod1 = CreateTestMod("ModOne", apiModId: 101);
        var mod2 = CreateTestMod("ModTwo", apiModId: 102);
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod1, mod2],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "101" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        Assert.Equal(101, installer.Calls[0].Mod.Api.ApiModId);
    }

    [Fact]
    public async Task Execute_async_filters_by_guid()
    {
        var mod1 = CreateTestMod("ModOne", guid: "com.author.modone");
        var mod2 = CreateTestMod("ModTwo", guid: "com.author.modtwo");
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod1, mod2],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "com.author.modtwo" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        Assert.Equal("com.author.modtwo", installer.Calls[0].Mod.Local.Guid);
    }

    [Fact]
    public async Task Execute_async_filters_by_name()
    {
        var mod1 = CreateTestMod("AlphaMod");
        var mod2 = CreateTestMod("BetaMod");
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod1, mod2],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "BetaMod" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        Assert.Equal("BetaMod", installer.Calls[0].Mod.DisplayName);
    }

    [Fact]
    public async Task Execute_async_when_mod_filter_matches_no_candidates_returns_error()
    {
        var mod = CreateTestMod("AlphaMod");
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var command = new UpdateModsCommand(orchestrator, installer);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", ModFilter = "NonExistentMod" },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Error, exitCode);
        Assert.Empty(installer.Calls);
    }

    [Fact]
    public async Task Execute_async_suppressed_updates_are_excluded()
    {
        var suppressedMod = CreateTestMod("SuppressedMod", updateSuppressed: true);
        var activeMod = CreateTestMod("ActiveMod", updateSuppressed: false);
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [suppressedMod, activeMod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        Assert.Equal("ActiveMod", installer.Calls[0].Mod.DisplayName);
    }

    [Fact]
    public async Task Execute_async_deduplicates_by_mod_id()
    {
        var serverPart = CreateTestMod("SharedMod", apiModId: 999);
        var clientPart = CreateTestMod("SharedMod", apiModId: 999);
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [serverPart, clientPart],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
    }

    [Fact]
    public async Task Execute_async_dry_run_and_no_backup_passes_options_correctly()
    {
        var mod = CreateTestMod();
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                All = true,
                DryRun = true,
                NoBackup = true,
                KeepExtraFiles = true,
                Type = "server",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        var call = installer.Calls[0];
        Assert.True(call.Options.DryRun);
        Assert.False(call.Options.CreateBackup);
        Assert.True(call.Options.KeepExtraFiles);
        Assert.Equal("server", call.Options.ComponentFilter);
    }

    [Fact]
    public async Task Execute_async_json_format_outputs_json()
    {
        var mod = CreateTestMod();
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "json" };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    All = true,
                    Format = "json",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        var output = sw.ToString().Trim();
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Equal("TestMod", doc.RootElement[0].GetProperty("modName").GetString());
    }

    [Fact]
    public async Task Execute_async_csv_format_outputs_csv()
    {
        var mod = CreateTestMod();
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "csv" };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    All = true,
                    Format = "csv",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        var lines = sw.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("ModName,ApiModId,OldVersion,NewVersion,Success,RolledBack,ErrorMessage", lines[0]);
        Assert.Contains("TestMod", lines[1]);
    }

    [Fact]
    public async Task Execute_async_suppresses_pipeline_output_during_execution_and_resets_it()
    {
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        bool? suppressedDuringPipeline = null;
        var orchestrator = new CallbackUpdateWorkflowOrchestrator(() =>
        {
            suppressedDuringPipeline = runtimeConfig.SuppressPipelineOutput;
            return new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [],
            };
        });
        var installer = new FakeModInstallerService();
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.True(suppressedDuringPipeline);
        Assert.False(runtimeConfig.SuppressPipelineOutput);
    }

    [Fact]
    public async Task Execute_async_installs_locally_incompatible_mod_when_compatible_spt_version_and_download_link_exist()
    {
        var mod = CreateTestMod(
            "CompatMod",
            321,
            "com.author.compat",
            "1.0.0",
            "3.0.0",
            false,
            UpdateStatus.Incompatible
        ) with
        {
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = "2.2.0",
                LatestVersion = "3.0.0",
                DownloadLink = "https://example.com/compat-2.2.0.zip",
            },
        };
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = true },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Single(installer.Calls);
        Assert.Equal("CompatMod", installer.Calls[0].Mod.DisplayName);
    }

    [Fact]
    public async Task Execute_async_with_json_format_and_unmatched_mod_filter_outputs_valid_empty_json_array()
    {
        var mod = CreateTestMod("RealMod");
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true, Format = "json" };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    ModFilter = "nonexistent-mod",
                    Format = "json",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Error, exitCode);
        var output = sw.ToString().Trim();
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(0, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Execute_async_restores_component_filter_and_honors_settings_format_over_default_table()
    {
        var mod = CreateTestMod("FilterFormatMod");
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [mod],
            },
        };
        var installer = new FakeModInstallerService();
        var runtimeConfig = new RuntimeConfig
        {
            IsHeadless = true,
            Format = "table",
            ComponentFilter = "all",
        };
        var command = new UpdateModsCommand(orchestrator, installer, runtimeConfig);

        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        int exitCode;
        try
        {
            exitCode = await command.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    All = true,
                    Type = "server",
                    Format = "json",
                },
                CancellationToken.None
            );
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal("all", runtimeConfig.ComponentFilter);
        using var doc = JsonDocument.Parse(sw.ToString().Trim());
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Execute_async_interactive_renders_progress_and_structured_json_emits_zero_ansiconsole_output()
    {
        var originalConsole = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        try
        {
            var mod = CreateTestMod("ProgressMod");
            var orchestrator = new FakeUpdateWorkflowOrchestrator
            {
                ContextToReturn = new UpdateWorkflowContext
                {
                    Args = [],
                    SptPath = @"C:\Games\SPT",
                    Mods = [mod],
                },
            };
            var installer = new FakeModInstallerService();

            // 1. Structured JSON mode even with RuntimeConfig.IsHeadless = false and IsConsoleRedirected = false -> 0 AnsiConsole output
            var jsonTestConsole = new Spectre.Console.Testing.TestConsole();
            Spectre.Console.AnsiConsole.Console = jsonTestConsole;
            using var jsonOut = new StringWriter();
            Console.SetOut(jsonOut);
            var jsonCmd = new UpdateModsCommand(
                orchestrator,
                installer,
                new RuntimeConfig { IsHeadless = false, Format = "json" }
            )
            {
                IsConsoleRedirected = static () => false,
            };

            var jsonExit = await jsonCmd.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", Format = "json" },
                CancellationToken.None
            );

            Assert.Equal(ExitCodes.Success, jsonExit);
            Assert.Equal(string.Empty, jsonTestConsole.Output);
            using var doc = JsonDocument.Parse(jsonOut.ToString().Trim());
            Assert.Equal(1, doc.RootElement.GetArrayLength());

            // 2. Interactive table mode with --all -> renders progress & results on AnsiConsole
            Console.SetOut(originalOut);
            var interactiveConsole = new Spectre.Console.Testing.TestConsole();
            interactiveConsole.Interactive();
            Spectre.Console.AnsiConsole.Console = interactiveConsole;
            var interactiveCmd = new UpdateModsCommand(
                orchestrator,
                installer,
                new RuntimeConfig { IsHeadless = false, Format = "table" }
            )
            {
                IsConsoleRedirected = static () => false,
            };

            var interactiveExit = await interactiveCmd.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings
                {
                    SptPath = @"C:\Games\SPT",
                    All = true,
                    Format = "table",
                },
                CancellationToken.None
            );

            Assert.Equal(ExitCodes.Success, interactiveExit);
            Assert.Contains("Installed mod updates", interactiveConsole.Output);
        }
        finally
        {
            Console.SetOut(originalOut);
            Spectre.Console.AnsiConsole.Console = originalConsole;
        }
    }

    [Fact]
    public async Task Execute_async_syncs_scan_cache_after_successful_install_and_preserves_other_mods_on_filtered_run()
    {
        var serverMod = CreateTestMod(
            "ServerMod",
            apiModId: 101,
            guid: "com.test.server",
            localVersion: "1.0.0",
            latestVersion: "1.1.0"
        );
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = @"C:\Games\SPT",
                Mods = [serverMod],
            },
        };
        var installer = new FakeModInstallerService();
        var cache = new FakeScanCacheService();
        await cache.SaveCacheAsync(
            new ScanCacheRecord(
                DateTimeOffset.UtcNow.AddMinutes(-5),
                @"C:\Games\SPT",
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 101,
                            Name: "ServerMod",
                            LocalName: "ServerMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "1.1.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: "https://example.com/download.zip",
                            LocalGuid: "com.test.server"
                        ),
                        new ModDto(
                            Id: 202,
                            Name: "ClientMod",
                            LocalName: "ClientMod",
                            Author: "Author",
                            LocalVersion: "2.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpToDate",
                            IsServerMod: false,
                            ModUrl: null,
                            DownloadUrl: null,
                            LocalGuid: "com.test.client"
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );
        var command = new UpdateModsCommand(orchestrator, installer, new RuntimeConfig { IsHeadless = true }, cache);

        var exitCode = await command.ExecuteAsync(
            null!,
            new UpdateModsCommand.Settings
            {
                SptPath = @"C:\Games\SPT",
                All = true,
                Type = "server",
            },
            CancellationToken.None
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.NotNull(cache.SavedRecord);
        Assert.Equal(2, cache.SavedRecord!.Response.Mods.Count);
        var updatedServer = cache.SavedRecord.Response.Mods.Single(m => m.Id == 101);
        Assert.Equal("1.1.0", updatedServer.LocalVersion);
        Assert.Equal("UpToDate", updatedServer.Status);
        Assert.Contains(cache.SavedRecord.Response.Mods, m => m.Id == 202);
    }

    [Fact]
    public async Task Execute_async_interactive_routes_selection_through_user_prompt_service()
    {
        var originalConsole = Spectre.Console.AnsiConsole.Console;
        try
        {
            Spectre.Console.AnsiConsole.Console = new TestConsole();
            var mod1 = CreateTestMod("AlphaMod", apiModId: 101, guid: "com.test.alpha");
            var mod2 = CreateTestMod("BetaMod", apiModId: 102, guid: "com.test.beta");
            var orchestrator = new FakeUpdateWorkflowOrchestrator
            {
                ContextToReturn = new UpdateWorkflowContext
                {
                    Args = [],
                    SptPath = @"C:\Games\SPT",
                    Mods = [mod1, mod2],
                },
            };
            var installer = new FakeModInstallerService();
            var promptService = new FakeSelectUpdatesPromptService(mods => [mods[1]]);
            var command = new UpdateModsCommand(
                orchestrator,
                installer,
                new RuntimeConfig { IsHeadless = false },
                promptService: promptService
            )
            {
                IsConsoleRedirected = static () => false,
            };

            var exitCode = await command.ExecuteAsync(
                null!,
                new UpdateModsCommand.Settings { SptPath = @"C:\Games\SPT", All = false },
                CancellationToken.None
            );

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal(1, promptService.SelectCalls);
            var call = Assert.Single(installer.Calls);
            Assert.Equal("BetaMod", call.Mod.DisplayName);
        }
        finally
        {
            Spectre.Console.AnsiConsole.Console = originalConsole;
        }
    }

    private sealed class FakeSelectUpdatesPromptService(Func<IReadOnlyList<Mod>, IReadOnlyList<Mod>> selector)
        : IUserPromptService
    {
        public int SelectCalls { get; private set; }

        public IReadOnlyList<Mod> SelectUpdatesToInstall(IReadOnlyList<Mod> candidates)
        {
            SelectCalls++;
            return selector(candidates);
        }

        public bool PromptFetchRemoteIgnores()
        {
            return false;
        }

        public EndOfRunChoice PromptEndOfRun(
            int openableUpdateCount,
            bool canManageIgnoredUpdates,
            int installableUpdateCount = 0
        )
        {
            return EndOfRunChoice.Exit;
        }

        public bool PromptConfirmInstallUpdates(IReadOnlyList<Mod> targets)
        {
            return false;
        }

        public ModBackupEntry? SelectBackupToRestore(IReadOnlyList<ModBackupEntry> backups)
        {
            return null;
        }

        public bool PromptConfirmRollback(ModBackupEntry backup)
        {
            return false;
        }

        public IReadOnlyList<Mod> SelectUpdatesToIgnore(IReadOnlyList<Mod> candidates, ISet<int> preIgnoredApiModIds)
        {
            return [];
        }

        public bool PromptReportIgnores()
        {
            return false;
        }

        public Task<bool> PromptForConfirmationAsync(
            PendingConfirmation confirmation,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(false);
        }

        public bool PromptLoadFromCache(DateTimeOffset cacheTime)
        {
            return false;
        }
    }

    private sealed class CallbackUpdateWorkflowOrchestrator(Func<UpdateWorkflowContext> callback)
        : IUpdateWorkflowOrchestrator
    {
        public Task<UpdateWorkflowContext> RunPipelineAsync(
            string[] args,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(callback());
        }
    }

    private sealed class FakeModInstallerService : IModInstallerService
    {
        public List<(Mod Mod, string SptPath, ModInstallOptions Options)> Calls { get; } = [];
        public Func<Mod, ModInstallResult>? ResultFactory { get; set; }

        public Task<ModInstallResult> InstallModUpdateAsync(
            Mod mod,
            string sptPath,
            ModInstallOptions options,
            CancellationToken cancellationToken = default
        )
        {
            Calls.Add((mod, sptPath, options));
            if (ResultFactory is not null)
            {
                return Task.FromResult(ResultFactory(mod));
            }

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
                    BackupPath: "backups/test.zip",
                    ConfigNotices: []
                )
            );
        }
    }
}
