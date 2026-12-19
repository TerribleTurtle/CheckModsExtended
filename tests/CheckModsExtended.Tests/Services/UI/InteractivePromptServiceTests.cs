using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.UI;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Services.UI;

[Collection("Sequential")]
public sealed class InteractivePromptServiceTests
{
    private InteractivePromptService CreateService()
    {
        var config = new RuntimeConfig { IsHeadless = true };
        return new InteractivePromptService(config);
    }

    private LocalModIdentity CreateDummyLocal()
    {
        return new LocalModIdentity
        {
            Guid = Guid.NewGuid().ToString(),
            FilePath = "test.dll",
            IsServerMod = false,
            LocalName = "Test",
            LocalAuthor = "TestAuthor",
            LocalVersion = "1.0.0",
        };
    }

    [Fact]
    public void prompt_fetch_remote_ignores_returns_false_when_headless()
    {
        var service = CreateService();
        var result = service.PromptFetchRemoteIgnores();
        Assert.False(result);
    }

    [Fact]
    public void prompt_end_of_run_returns_exit_when_headless()
    {
        var service = CreateService();
        var result = service.PromptEndOfRun(5, true);
        Assert.Equal(EndOfRunChoice.Exit, result);
    }

    [Fact]
    public void select_updates_to_ignore_returns_pre_ignored_when_headless()
    {
        var service = CreateService();
        var candidates = new List<Mod>
        {
            new Mod
            {
                Local = CreateDummyLocal(),
                Api = new ForgeApiMetadata { ApiModId = 1 },
            },
            new Mod
            {
                Local = CreateDummyLocal(),
                Api = new ForgeApiMetadata { ApiModId = 2 },
            },
            new Mod
            {
                Local = CreateDummyLocal(),
                Api = new ForgeApiMetadata { ApiModId = 3 },
            },
        };
        var preIgnored = new HashSet<int> { 1, 3 };

        var result = service.SelectUpdatesToIgnore(candidates, preIgnored);

        Assert.Equal(2, result.Count);
        Assert.Equal(1, result[0].Api.ApiModId);
        Assert.Equal(3, result[1].Api.ApiModId);
    }

    [Fact]
    public void prompt_report_ignores_returns_false_when_headless()
    {
        var service = CreateService();
        var result = service.PromptReportIgnores();
        Assert.False(result);
    }

    [Fact]
    public void prompt_load_from_cache_returns_false_when_headless()
    {
        var service = CreateService();
        var result = service.PromptLoadFromCache(DateTimeOffset.Now);
        Assert.False(result);
    }

    [Fact]
    public async Task prompt_for_confirmation_throws_when_cancelled()
    {
        var service = CreateService();
        var confirmation = new PendingConfirmation(
            new Mod { Local = CreateDummyLocal() },
            new ModSearchResult(1, null, "Api Mod", "api-mod", null, null, 0, null, "url", null, null),
            50
        );
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.PromptForConfirmationAsync(confirmation, cts.Token)
        );
    }

    [Fact]
    public async Task prompt_for_confirmation_includes_candidate_forge_url_and_defaults_to_false()
    {
        var console = new TestConsole();
        console.Interactive();
        console.Input.PushKey(ConsoleKey.Enter);
        var service = new InteractivePromptService(new RuntimeConfig { IsHeadless = false }, console);

        var confirmation = new PendingConfirmation(
            new Mod { Local = CreateDummyLocal() },
            new ModSearchResult(70, null, "Knight Mask Fix", "knight-mask-fix", null, null, 0, null, null, null, null),
            65
        );

        var accepted = await service.PromptForConfirmationAsync(confirmation);

        Assert.False(accepted);
        Assert.Contains("https://sp-mod.com/mod/70/knight-mask-fix", console.Output);
    }

    [Fact]
    public async Task prompt_for_confirmation_renders_freetext_detail_url_plainly_when_links_supported()
    {
        var console = new TestConsole();
        console.Profile.Capabilities.Links = true;
        console.Interactive();
        console.Input.PushKey(ConsoleKey.Enter);
        var service = new InteractivePromptService(new RuntimeConfig { IsHeadless = false }, console);

        var confirmation = new PendingConfirmation(
            new Mod { Local = CreateDummyLocal() },
            new ModSearchResult(70, null, "Discord Mod", "discord-mod", null, null, 0, null, "See Discord", null, null),
            65
        );

        var accepted = await service.PromptForConfirmationAsync(confirmation);

        Assert.False(accepted);
        Assert.Contains("See Discord", console.Output);
    }

    [Fact]
    public void prompt_end_of_run_gates_install_on_installable_count_and_open_pages_on_openable_count()
    {
        // Case 1: installable = 1, openable = 0 -> first choice is InstallSafeUpdates, OpenUpdatePages omitted
        var consoleInstallOnly = new TestConsole();
        consoleInstallOnly.Interactive();
        consoleInstallOnly.Input.PushKey(ConsoleKey.Enter);
        var serviceInstallOnly = new InteractivePromptService(new RuntimeConfig(), consoleInstallOnly);

        var firstChoice = serviceInstallOnly.PromptEndOfRun(
            openableUpdateCount: 0,
            canManageIgnoredUpdates: false,
            installableUpdateCount: 1
        );

        Assert.Equal(EndOfRunChoice.InstallSafeUpdates, firstChoice);
        Assert.Contains("Install 1 safe mod update", consoleInstallOnly.Output);
        Assert.DoesNotContain("in your browser", consoleInstallOnly.Output);

        // Case 2: installable = 0, openable = 2 -> first choice is OpenUpdatePages, InstallSafeUpdates omitted
        var consoleOpenOnly = new TestConsole();
        consoleOpenOnly.Interactive();
        consoleOpenOnly.Input.PushKey(ConsoleKey.Enter);
        var serviceOpenOnly = new InteractivePromptService(new RuntimeConfig(), consoleOpenOnly);

        var openChoice = serviceOpenOnly.PromptEndOfRun(
            openableUpdateCount: 2,
            canManageIgnoredUpdates: true,
            installableUpdateCount: 0
        );

        Assert.Equal(EndOfRunChoice.OpenUpdatePages, openChoice);
        Assert.Contains("Open 2 mod pages", consoleOpenOnly.Output);
        Assert.DoesNotContain("Install ", consoleOpenOnly.Output);
    }

    [Fact]
    public void prompt_confirm_install_updates_and_rollback_default_to_false_and_suppress_under_c5()
    {
        var mod = new Mod
        {
            Local = CreateDummyLocal(),
            Update = new ModUpdateState { LatestVersion = "2.0.0", UpdateStatus = UpdateStatus.UpdateAvailable },
        };
        var backup = new ModBackupEntry(
            BackupZipPath: "backups/Test-1.0.0.zip",
            ApiModId: 10,
            ModName: "Test",
            Version: "1.0.0",
            CreatedAtUtc: DateTimeOffset.UtcNow,
            BackedUpRelativePaths: ["plugins/test.dll"]
        );

        // Default to false on Enter
        var consoleDefaultInstall = new TestConsole();
        consoleDefaultInstall.Interactive();
        consoleDefaultInstall.Input.PushKey(ConsoleKey.Enter);
        var svcInstall = new InteractivePromptService(new RuntimeConfig(), consoleDefaultInstall);
        Assert.False(svcInstall.PromptConfirmInstallUpdates([mod]));
        Assert.Contains("Test", consoleDefaultInstall.Output);

        var consoleDefaultRollback = new TestConsole();
        consoleDefaultRollback.Interactive();
        consoleDefaultRollback.Input.PushKey(ConsoleKey.Enter);
        var svcRollback = new InteractivePromptService(new RuntimeConfig(), consoleDefaultRollback);
        Assert.False(svcRollback.PromptConfirmRollback(backup));
        Assert.Contains("Test", consoleDefaultRollback.Output);

        // Select second backup interactively
        var backup2 = backup with
        {
            ModName = "SecondMod",
            Version = "2.0.0",
        };
        var consoleSelect = new TestConsole();
        consoleSelect.Interactive();
        consoleSelect.Input.PushKey(ConsoleKey.DownArrow);
        consoleSelect.Input.PushKey(ConsoleKey.Enter);
        var svcSelect = new InteractivePromptService(new RuntimeConfig(), consoleSelect);
        var picked = svcSelect.SelectBackupToRestore([backup, backup2]);
        Assert.Equal("SecondMod", picked?.ModName);

        // C5 suppression: structured json format and redirected IO
        var jsonConsole = new TestConsole();
        jsonConsole.Interactive();
        var jsonSvc = new InteractivePromptService(new RuntimeConfig { Format = "json" }, jsonConsole);
        Assert.False(jsonSvc.PromptConfirmInstallUpdates([mod]));
        Assert.Null(jsonSvc.SelectBackupToRestore([backup]));
        Assert.False(jsonSvc.PromptConfirmRollback(backup));
        Assert.Equal(string.Empty, jsonConsole.Output);

        var redirectedConsole = new TestConsole();
        redirectedConsole.Interactive();
        var redirectedSvc = new InteractivePromptService(
            new RuntimeConfig(),
            redirectedConsole,
            isConsoleRedirected: static () => true
        );
        Assert.False(redirectedSvc.PromptConfirmInstallUpdates([mod]));
        Assert.Null(redirectedSvc.SelectBackupToRestore([backup]));
        Assert.False(redirectedSvc.PromptConfirmRollback(backup));
        Assert.Equal(string.Empty, redirectedConsole.Output);
    }

    [Fact]
    public void prompt_confirm_clean_and_select_updates_to_install_respect_suppression_and_interactive_input()
    {
        var mod = new Mod
        {
            Local = CreateDummyLocal(),
            Update = new ModUpdateState { LatestVersion = "2.0.0", UpdateStatus = UpdateStatus.UpdateAvailable },
        };

        var redirectedConsole = new TestConsole();
        redirectedConsole.Interactive();
        var redirectedSvc = new InteractivePromptService(
            new RuntimeConfig(),
            redirectedConsole,
            isConsoleRedirected: static () => true
        );
        Assert.True(redirectedSvc.PromptConfirmCleanAppData());
        Assert.Single(redirectedSvc.SelectUpdatesToInstall([mod]));
        Assert.Equal(string.Empty, redirectedConsole.Output);

        var interactiveCleanConsole = new TestConsole();
        interactiveCleanConsole.Interactive();
        interactiveCleanConsole.Input.PushKey(ConsoleKey.Enter); // DefaultValue = false
        var interactiveCleanSvc = new InteractivePromptService(new RuntimeConfig(), interactiveCleanConsole);
        Assert.False(interactiveCleanSvc.PromptConfirmCleanAppData());
        Assert.Contains("Clear cached scan data", interactiveCleanConsole.Output);

        var interactiveSelectConsole = new TestConsole();
        interactiveSelectConsole.Interactive();
        interactiveSelectConsole.Input.PushKey(ConsoleKey.Enter); // Pre-selected candidate confirmed
        var interactiveSelectSvc = new InteractivePromptService(new RuntimeConfig(), interactiveSelectConsole);
        var selected = interactiveSelectSvc.SelectUpdatesToInstall([mod]);
        Assert.Single(selected);
        Assert.Contains("Select updates to install", interactiveSelectConsole.Output);
    }
}
