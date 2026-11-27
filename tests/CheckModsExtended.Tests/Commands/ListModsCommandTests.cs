using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Utils;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

[Collection("Sequential")]
public class ListModsCommandTests
{
    [Fact]
    public async Task ExecuteAsync_WhenPathValid_ExecutesCorrectly()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = "C:\\SPT" };
        var scannerService = new FakeModScannerService();
        var reporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<IInitializationService>(initService);
        services.AddSingleton<IModScannerService>(scannerService);
        services.AddSingleton<IModCheckReporter>(reporter);
        services.AddSingleton<IMisplacedModAnalyzerService>(new MisplacedModAnalyzerService());
        var app = new CommandApp<ListModsCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(new string[0]);

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task ExecuteAsync_WhenPathInvalid_ReturnsError()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var scannerService = new FakeModScannerService();
        var reporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<IInitializationService>(initService);
        services.AddSingleton<IModScannerService>(scannerService);
        services.AddSingleton<IModCheckReporter>(reporter);
        services.AddSingleton<IMisplacedModAnalyzerService>(new MisplacedModAnalyzerService());
        var app = new CommandApp<ListModsCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(new[] { "invalid" });

        Assert.Equal(1, exitCode);
    }

    private sealed class FakeMisplacedModAnalyzer : IMisplacedModAnalyzerService
    {
        public bool ExcludeMisplacedModsCalled { get; private set; }

        public IReadOnlyList<string> GetExcludedFilePaths(CheckModsExtended.Models.MisplacedModReport report)
        {
            return [];
        }

        public IReadOnlyList<string> GetExcludedDirectories(CheckModsExtended.Models.MisplacedModReport report)
        {
            return [];
        }

        public List<CheckModsExtended.Models.Mod> ExcludeMisplacedMods(
            IReadOnlyList<CheckModsExtended.Models.Mod> mods,
            CheckModsExtended.Models.MisplacedModReport report
        )
        {
            ExcludeMisplacedModsCalled = true;
            return [];
        }

        public async Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAndExcludeMisplacedAsync(
            IModScannerService modScannerService,
            string sptPath,
            MisplacedModReport? misplacedReport,
            CancellationToken cancellationToken = default
        )
        {
            var (serverMods, clientMods) = await modScannerService.ScanAllModsAsync(sptPath, cancellationToken);
            if (misplacedReport is not null && misplacedReport.Any)
            {
                serverMods = ExcludeMisplacedMods(serverMods, misplacedReport);
                clientMods = ExcludeMisplacedMods(clientMods, misplacedReport);
            }

            return (serverMods, clientMods);
        }
    }

    [Fact]
    public async Task ExecuteAsync_ExcludesMisplacedMods()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = "C:\\SPT" };
        var misplacedReport = new MisplacedModReport(
            [new MisplacedMod(true, "guid", "name", "1.0", "C:\\SPT\\BepInEx\\plugins\\mod.dll")],
            []
        );
        var scannerService = new FakeModScannerService { MisplacedModReportToReturn = misplacedReport };
        var reporter = new FakeModCheckReporter();
        var analyzer = new FakeMisplacedModAnalyzer();

        var services = new ServiceCollection();
        services.AddSingleton<IInitializationService>(initService);
        services.AddSingleton<IModScannerService>(scannerService);
        services.AddSingleton<IModCheckReporter>(reporter);
        services.AddSingleton<IMisplacedModAnalyzerService>(analyzer);
        var app = new CommandApp<ListModsCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync([]);

        Assert.Equal(0, exitCode);
        Assert.True(analyzer.ExcludeMisplacedModsCalled);
    }
}
