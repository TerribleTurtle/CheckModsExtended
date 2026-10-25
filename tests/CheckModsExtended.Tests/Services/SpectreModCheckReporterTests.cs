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
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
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
            SemanticVersioning.Version sptVersion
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
}
