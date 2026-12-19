using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console.Cli;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="CleanCommand"/>.
/// </summary>
[Collection("Sequential")]
public class CleanCommandTests
{
    private sealed class FakeMaintenanceService : IMaintenanceService
    {
        public bool WasCleanCalled { get; private set; }

        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            WasCleanCalled = true;
            return Task.FromResult(true);
        }
    }

    private sealed class NonExistentMaintenanceService : IMaintenanceService
    {
        public bool WasCleanCalled { get; private set; }

        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            WasCleanCalled = true;
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// Verifies that ExecuteAsync calls CleanAppDataAsync and returns 0 when app data is cleared.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_CallsCleanAppDataAsync()
    {
        // Arrange
        var fakeService = new FakeMaintenanceService();
        var command = new CleanCommand(fakeService);
        var settings = new GlobalSettings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(0, result);
        Assert.True(fakeService.WasCleanCalled);
    }

    /// <summary>
    /// Verifies that ExecuteAsync handles when the app data directory does not exist (cleaned == false) and returns 0.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenDirectoryDoesNotExist_ReturnsSuccess()
    {
        // Arrange
        var fakeService = new NonExistentMaintenanceService();
        var command = new CleanCommand(fakeService);
        var settings = new GlobalSettings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(0, result);
        Assert.True(fakeService.WasCleanCalled);
    }

    [Fact]
    public async Task ExecuteAsync_interactive_when_declined_cancels_without_cleaning()
    {
        var fakeService = new FakeMaintenanceService();
        var runtimeConfig = new CheckModsExtended.Configuration.RuntimeConfig { IsHeadless = false };
        var promptCalls = 0;
        var command = new CleanCommand(fakeService, runtimeConfig)
        {
            ConfirmPromptOverride = () =>
            {
                promptCalls++;
                return false;
            },
        };

        var result = await command.ExecuteInternalAsync(null!, new GlobalSettings(), CancellationToken.None);

        Assert.Equal(0, result);
        Assert.Equal(1, promptCalls);
        Assert.False(fakeService.WasCleanCalled);
    }

    [Fact]
    public async Task ExecuteAsync_interactive_when_no_prompt_flag_set_skips_prompt_and_cleans()
    {
        var fakeService = new FakeMaintenanceService();
        var runtimeConfig = new CheckModsExtended.Configuration.RuntimeConfig { IsHeadless = false };
        var promptCalls = 0;
        var command = new CleanCommand(fakeService, runtimeConfig)
        {
            ConfirmPromptOverride = () =>
            {
                promptCalls++;
                return false;
            },
        };

        var result = await command.ExecuteInternalAsync(
            null!,
            new GlobalSettings { NoPrompt = true },
            CancellationToken.None
        );

        Assert.Equal(0, result);
        Assert.Equal(0, promptCalls);
        Assert.True(fakeService.WasCleanCalled);
    }

    [Fact]
    public async Task ExecuteAsync_with_json_and_csv_formats_outputs_structured_payloads()
    {
        var fakeService = new FakeMaintenanceService();
        var command = new CleanCommand(fakeService, new CheckModsExtended.Configuration.RuntimeConfig());
        var originalOut = System.Console.Out;
        var sw = new StringWriter();
        System.Console.SetOut(sw);

        try
        {
            var jsonResult = await command.ExecuteInternalAsync(
                null!,
                new GlobalSettings { Format = "json" },
                CancellationToken.None
            );
            Assert.Equal(0, jsonResult);

            var jsonOutput = sw.ToString().Trim();
            using var doc = System.Text.Json.JsonDocument.Parse(jsonOutput);
            Assert.True(doc.RootElement.GetProperty("cleaned").GetBoolean());
            Assert.False(doc.RootElement.GetProperty("cancelled").GetBoolean());

            sw.GetStringBuilder().Clear();
            var csvResult = await command.ExecuteInternalAsync(
                null!,
                new GlobalSettings { Format = "csv" },
                CancellationToken.None
            );
            Assert.Equal(0, csvResult);

            var lines = sw.ToString().Split(["\r\n", "\n"], System.StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("Cleaned,Cancelled,Message", lines[0]);
            Assert.StartsWith("true,false,", lines[1], System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            System.Console.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task ExecuteAsync_routes_prompt_through_user_prompt_service_and_skips_when_output_redirected()
    {
        var fakeServiceDecline = new FakeMaintenanceService();
        var promptService = new TrackingCleanPromptService { ConfirmResult = false };
        var cmdInteractive = new CleanCommand(
            fakeServiceDecline,
            new CheckModsExtended.Configuration.RuntimeConfig { IsHeadless = false },
            promptService
        )
        {
            IsConsoleRedirected = static () => false,
        };

        var declinedExit = await cmdInteractive.ExecuteInternalAsync(
            null!,
            new GlobalSettings(),
            CancellationToken.None
        );

        Assert.Equal(0, declinedExit);
        Assert.Equal(1, promptService.CleanConfirmCalls);
        Assert.False(fakeServiceDecline.WasCleanCalled);

        var fakeServiceRedirected = new FakeMaintenanceService();
        var promptServiceRedirected = new TrackingCleanPromptService { ConfirmResult = false };
        var cmdRedirected = new CleanCommand(
            fakeServiceRedirected,
            new CheckModsExtended.Configuration.RuntimeConfig { IsHeadless = false },
            promptServiceRedirected
        )
        {
            IsConsoleRedirected = static () => true,
        };

        var redirectedExit = await cmdRedirected.ExecuteInternalAsync(
            null!,
            new GlobalSettings(),
            CancellationToken.None
        );

        Assert.Equal(0, redirectedExit);
        Assert.Equal(0, promptServiceRedirected.CleanConfirmCalls);
        Assert.True(fakeServiceRedirected.WasCleanCalled);
    }

    private sealed class TrackingCleanPromptService : IUserPromptService
    {
        public bool ConfirmResult { get; set; }
        public int CleanConfirmCalls { get; private set; }

        public bool PromptConfirmCleanAppData()
        {
            CleanConfirmCalls++;
            return ConfirmResult;
        }

        public bool PromptFetchRemoteIgnores()
        {
            return false;
        }

        public CheckModsExtended.Models.EndOfRunChoice PromptEndOfRun(
            int openableUpdateCount,
            bool canManageIgnoredUpdates,
            int installableUpdateCount = 0
        )
        {
            return CheckModsExtended.Models.EndOfRunChoice.Exit;
        }

        public bool PromptConfirmInstallUpdates(
            System.Collections.Generic.IReadOnlyList<CheckModsExtended.Models.Mod> targets
        )
        {
            return false;
        }

        public CheckModsExtended.Models.ModBackupEntry? SelectBackupToRestore(
            System.Collections.Generic.IReadOnlyList<CheckModsExtended.Models.ModBackupEntry> backups
        )
        {
            return null;
        }

        public bool PromptConfirmRollback(CheckModsExtended.Models.ModBackupEntry backup)
        {
            return false;
        }

        public System.Collections.Generic.IReadOnlyList<CheckModsExtended.Models.Mod> SelectUpdatesToIgnore(
            System.Collections.Generic.IReadOnlyList<CheckModsExtended.Models.Mod> candidates,
            System.Collections.Generic.ISet<int> preIgnoredApiModIds
        )
        {
            return [];
        }

        public bool PromptReportIgnores()
        {
            return false;
        }

        public Task<bool> PromptForConfirmationAsync(
            CheckModsExtended.Models.PendingConfirmation confirmation,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(false);
        }

        public bool PromptLoadFromCache(System.DateTimeOffset cacheTime)
        {
            return false;
        }
    }
}
