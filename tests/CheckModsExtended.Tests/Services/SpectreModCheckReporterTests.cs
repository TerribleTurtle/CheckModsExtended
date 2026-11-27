using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Services;

[Collection("Sequential")]
public class SpectreModCheckReporterTests
{
    private sealed class DummyTextRenderer : ITextRenderer
    {
        public void Banner() { }

        public void Rule() { }

        public void Blank() { }

        public void Heading(string text) { }

        public void Status(string text) { }

        public void Success(string text) { }

        public void Warning(string text) { }

        public void Error(string text) { }

        public void Exception(Exception ex) { }

        public void ApiError(CheckModsExtended.Models.ApiError error) { }

        public void CouldNotReadModDll(string fileName, string reason) { }

        public void CouldNotReadSptVersion(string reason) { }

        public void PluginsDirectoryNotFound(string path) { }

        public void UsingPath(string path) { }

        public void DirectoryDoesNotExist(string path) { }

        public void ValidatingSptVersion(string version) { }

        public void SptVersionValidated(string version) { }

        public void SptUpdateAvailable(CheckModsExtended.Models.SptVersionResult latest) { }

        public void CheckModsExtendedUpdate(
            CheckModsExtended.Models.CheckModsExtendedUpdateResult result,
            SemanticVersioning.Version? sptVersion = null
        ) { }

        public void NoModsFound() { }

        public void RemoteIgnoresMerged(int added) { }

        public void RemoteIgnoresUnavailable() { }

        public void UpdatePagesOpened(int opened, int total) { }

        public void IgnoreReportOpened(string url, bool browserOpened, bool prefilled) { }

        public void ApplicationFooter(string version, string hash, string logFilePath) { }

        public void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion) { }

        public void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion) { }

        public void IgnoreRemoveNotFound(int apiModId) { }

        public void IgnoreRemoveSuccess(int removedCount, int apiModId) { }
    }

    private sealed class DummyProgressRenderer : IProgressRenderer
    {
        public Task RunForgeQueryProgressAsync(
            int total,
            Func<Action<int>, Task> work,
            CancellationToken cancellationToken = default
        ) => work(_ => { });

        public Task<T> RunForgeQueryProgressAsync<T>(
            int total,
            Func<Action<int>, Task<T>> work,
            CancellationToken cancellationToken = default
        ) => work(_ => { });
    }

    [Fact]
    public void Heading_CallsWebProgressTracker()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { Format = "table" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        reporter.Heading("Test Heading");

        Assert.Equal(1, tracker.ReportStatusCallCount);
        Assert.Equal("Test Heading", tracker.LastReportedStatus);
    }

    [Fact]
    public void Status_CallsWebProgressTracker()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { Format = "table" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        reporter.Status("Test Status");

        Assert.Equal(1, tracker.ReportStatusCallCount);
        Assert.Equal("Test Status", tracker.LastReportedStatus);
    }

    [Fact]
    public void InstalledModsList_when_format_is_json_writes_valid_json()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { Format = "json" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            new MiscTableUiRenderer(),
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        var serverMods = new List<Mod> { ModFixture.CreateServerMod("com.test.server", "ServerMod", "1.0.0", "DevA") };
        var clientMods = new List<Mod> { ModFixture.CreateClientMod("com.test.client", "ClientMod", "2.0.0", "DevB") };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);
        try
        {
            reporter.InstalledModsList(serverMods, clientMods, new ListFilterOptions { Type = "server" });
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var output = stringWriter.ToString().Trim();
        Assert.False(string.IsNullOrWhiteSpace(output));
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Contains("ServerMod", output);
        Assert.DoesNotContain("ClientMod", output);
    }

    [Fact]
    public void InstalledModsList_when_format_is_csv_writes_headers_and_rows()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { Format = "csv" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            new MiscTableUiRenderer(),
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        var serverMods = new List<Mod>
        {
            ModFixture.CreateServerMod("com.test.server", "Server, Mod", "1.0.0", "DevA"),
        };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);
        try
        {
            reporter.InstalledModsList(serverMods, []);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var lines = stringWriter.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Name,Author,Version,Type", lines[0]);
        Assert.Equal("\"Server, Mod\",DevA,1.0.0,Server", lines[1]);
    }

    [Fact]
    public void IgnoredUpdatesList_when_format_is_json_writes_valid_json()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { Format = "json" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            new MiscTableUiRenderer(),
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        var ignores = new List<IgnoredUpdate>
        {
            new(42, "1.0.0", "1.0.1", Name: "TestIgnore", Source: IgnoreSource.User),
        };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);
        try
        {
            reporter.IgnoredUpdatesList(ignores);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var output = stringWriter.ToString().Trim();
        Assert.False(string.IsNullOrWhiteSpace(output));
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Contains("TestIgnore", output);
    }

    [Fact]
    public void IgnoredUpdatesList_when_format_is_csv_writes_headers_and_rows()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { Format = "csv" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            new MiscTableUiRenderer(),
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        var ignores = new List<IgnoredUpdate>
        {
            new(42, "1.0.0", "1.0.1", Name: "Test, Ignore", Source: IgnoreSource.User),
        };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);
        try
        {
            reporter.IgnoredUpdatesList(ignores);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var lines = stringWriter.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("ApiModId,Name,LocalVersion,IgnoredLatestVersion,Source", lines[0]);
        Assert.Equal("42,\"Test, Ignore\",1.0.0,1.0.1,User", lines[1]);
    }

    [Fact]
    public async Task Suppressed_pipeline_emits_zero_ansiconsole_output_while_forwarding_structured_phases_to_web_tracker()
    {
        var originalConsole = AnsiConsole.Console;
        var testConsole = new TestConsole();
        AnsiConsole.Console = testConsole;
        try
        {
            var tracker = new FakeWebProgressTracker();
            var config = new RuntimeConfig
            {
                IsHeadless = true,
                SuppressPipelineOutput = true,
                Format = "table",
            };
            var textRenderer = new TextRenderer(config);
            var reporter = new SpectreModCheckReporter(
                textRenderer,
                new VersionTableUiRenderer(textRenderer),
                new ReconciliationUiRenderer(textRenderer),
                new MisplacedModUiRenderer(textRenderer),
                new DependencyUiRenderer(textRenderer),
                new MiscTableUiRenderer(),
                new InteractivePromptService(config),
                new ProgressRenderer(),
                tracker,
                config
            );

            reporter.Banner();
            reporter.Heading("Arbitrary label without keyword", WebScanPhase.Verifying);
            reporter.Status("Working...");
            reporter.Success("Done");
            reporter.VersionTable([ModFixture.CreateServerMod("com.test.mod", "TestMod")]);
            await reporter.RunForgeQueryProgressAsync(
                2,
                setValue =>
                {
                    setValue(1);
                    setValue(2);
                    return Task.CompletedTask;
                },
                WebScanPhase.Dependencies,
                "Checking mod dependencies for 2 mods..."
            );

            Assert.Equal(string.Empty, testConsole.Output);
            Assert.Equal(WebScanPhase.Dependencies, tracker.LastReportedPhase);
            Assert.Equal("Checking mod dependencies for 2 mods (2/2)...", tracker.LastReportedStatus);
            Assert.Equal(100.0, tracker.LastReportedProgress);
        }
        finally
        {
            AnsiConsole.Console = originalConsole;
        }
    }

    [Fact]
    public void Headless_cli_with_table_format_and_unsuppressed_output_still_renders_tables()
    {
        var originalConsole = AnsiConsole.Console;
        var testConsole = new TestConsole();
        AnsiConsole.Console = testConsole;
        try
        {
            var tracker = new FakeWebProgressTracker();
            var config = new RuntimeConfig
            {
                IsHeadless = true,
                SuppressPipelineOutput = false,
                Format = "table",
            };
            var textRenderer = new TextRenderer(config);
            var reporter = new SpectreModCheckReporter(
                textRenderer,
                new VersionTableUiRenderer(textRenderer),
                new ReconciliationUiRenderer(textRenderer),
                new MisplacedModUiRenderer(textRenderer),
                new DependencyUiRenderer(textRenderer),
                new MiscTableUiRenderer(),
                new InteractivePromptService(config),
                new ProgressRenderer(),
                tracker,
                config
            );

            var mod = ModFixture
                .CreateServerMod("com.test.mod", "TestMod", "1.0.0")
                .WithApiMatch(
                    new ModSearchResult(1, null, "TestMod", "test-mod", null, null, 0, null, null, null, null)
                )
                .WithSafeToUpdate(
                    new SafeToUpdateMod(
                        null,
                        new ModUpdateVersion(
                            2,
                            1,
                            "com.test.mod",
                            "TestMod",
                            "test-mod",
                            "2.0.0",
                            "https://dl/2.zip",
                            null
                        ),
                        null
                    )
                );

            reporter.Heading("Loading mods...", WebScanPhase.Loading);
            reporter.VersionTable([mod]);

            Assert.Contains("Loading mods...", testConsole.Output);
            Assert.Contains("TestMod", testConsole.Output);
            Assert.Equal(WebScanPhase.Loading, tracker.LastReportedPhase);
        }
        finally
        {
            AnsiConsole.Console = originalConsole;
        }
    }

    [Fact]
    public async Task WebManagerHost_BuildApp_sets_SuppressPipelineOutput_and_IsHeadless_true()
    {
        await using var app = WebManagerHost.BuildApp(["--port", "0"]);
        var runtimeConfig = app.Services.GetRequiredService<RuntimeConfig>();

        Assert.True(runtimeConfig.IsHeadless);
        Assert.True(runtimeConfig.SuppressPipelineOutput);
    }

    [Fact]
    public async Task RunForgeQueryProgressAsync_ThrowsWhenCancelledOnSuppressedFastPath()
    {
        var tracker = new FakeWebProgressTracker();
        var config = new RuntimeConfig { SuppressPipelineOutput = true, Format = "table" };
        var reporter = new SpectreModCheckReporter(
            new DummyTextRenderer(),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            new DummyProgressRenderer(),
            tracker,
            config
        );

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var workInvoked = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reporter.RunForgeQueryProgressAsync(
                1,
                _ =>
                {
                    workInvoked = true;
                    return Task.CompletedTask;
                },
                WebScanPhase.Verifying,
                "Verifying...",
                cts.Token
            )
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reporter.RunForgeQueryProgressAsync(
                1,
                _ =>
                {
                    workInvoked = true;
                    return Task.FromResult(42);
                },
                WebScanPhase.Verifying,
                "Verifying...",
                cts.Token
            )
        );

        Assert.False(workInvoked);
    }
}
