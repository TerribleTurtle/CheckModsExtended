using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Tests.Fakes;
using Xunit;

namespace CheckModsExtended.Tests.Services.Pipeline.Steps;

public class ScanAndReconcileModsStepTests
{
    [Fact]
    public async Task ExecuteAsync_WithMods_PopulatesContextMods()
    {
        var modScannerService = new FakeModScannerService();
        var modResolutionService = new FakeModResolutionService();
        var modReconciliationService = new FakeModReconciliationService();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<ScanAndReconcileModsStep>();

        var returnedMods = new List<Mod>
        {
            new Mod
            {
                Local = new LocalModIdentity
                {
                    Guid = "test",
                    FilePath = "t",
                    IsServerMod = false,
                    LocalName = "t",
                    LocalAuthor = "t",
                    LocalVersion = "1",
                },
            },
        };
        modScannerService.ServerModsToReturn = returnedMods;
        modReconciliationService.ResultToReturn = new CheckModsExtended.Services.Interfaces.ModReconciliationResult
        {
            Mods = returnedMods,
            ReconciledPairs = [],
            UnmatchedServerMods = [],
            UnmatchedClientMods = [],
        };

        var step = new ScanAndReconcileModsStep(
            modScannerService,
            modResolutionService,
            modReconciliationService,
            reporter,
            logger,
            new CheckModsExtended.Services.MisplacedModAnalyzerService()
        );

        var context = new UpdateWorkflowContext { Args = [], SptPath = "C:\\SPT" };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.False(context.IsCancelled);
        Assert.Equal(returnedMods.First().Local.Guid, context.Mods.First().Local.Guid);
    }

    [Fact]
    public async Task ExecuteAsync_with_component_filter_reconciles_pairs_first_and_preserves_paired_state()
    {
        var serverPaired = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.pair.mod",
                FilePath = "SPT/user/mods/PairMod/package.json",
                IsServerMod = true,
                LocalName = "PairMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        var clientPaired = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.pair.mod",
                FilePath = "BepInEx/plugins/PairMod.dll",
                IsServerMod = false,
                LocalName = "PairMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        var clientOnly = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.client.only",
                FilePath = "BepInEx/plugins/ClientOnly.dll",
                IsServerMod = false,
                LocalName = "ClientOnly",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
        };
        var reconciledPaired = serverPaired with
        {
            Local = serverPaired.Local with { PairedComponentPath = clientPaired.Local.FilePath },
        };

        var modScannerService = new FakeModScannerService
        {
            ServerModsToReturn = [serverPaired],
            ClientModsToReturn = [clientPaired, clientOnly],
        };
        var modReconciliationService = new FakeModReconciliationService
        {
            ResultToReturn = new CheckModsExtended.Services.Interfaces.ModReconciliationResult
            {
                Mods = [reconciledPaired, clientOnly],
                ReconciledPairs =
                [
                    new CheckModsExtended.Services.Interfaces.ModPair
                    {
                        ServerMod = serverPaired,
                        ClientMod = clientPaired,
                        SelectedMod = reconciledPaired,
                        Notes = [],
                    },
                ],
                UnmatchedServerMods = [],
                UnmatchedClientMods = [clientOnly],
            },
        };

        var step = new ScanAndReconcileModsStep(
            modScannerService,
            new FakeModResolutionService(),
            modReconciliationService,
            new FakeModCheckReporter(),
            new FakeLogger<ScanAndReconcileModsStep>(),
            new CheckModsExtended.Services.MisplacedModAnalyzerService(),
            new CheckModsExtended.Configuration.RuntimeConfig { ComponentFilter = "server" }
        );

        var context = new UpdateWorkflowContext { Args = [], SptPath = "C:\\SPT" };
        await step.ExecuteAsync(context, CancellationToken.None);

        var onlyMod = Assert.Single(context.Mods);
        Assert.Equal("com.pair.mod", onlyMod.Local.Guid);
        Assert.Equal("BepInEx/plugins/PairMod.dll", onlyMod.Local.PairedComponentPath);
    }

    [Fact]
    public async Task ExecuteAsync_when_zero_mods_found_sets_no_mods_found_without_cancelling()
    {
        var modScannerService = new FakeModScannerService { ServerModsToReturn = [], ClientModsToReturn = [] };
        var step = new ScanAndReconcileModsStep(
            modScannerService,
            new FakeModResolutionService(),
            new FakeModReconciliationService(),
            new FakeModCheckReporter(),
            new FakeLogger<ScanAndReconcileModsStep>(),
            new CheckModsExtended.Services.MisplacedModAnalyzerService()
        );

        var context = new UpdateWorkflowContext { Args = [], SptPath = "C:\\SPT" };
        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.True(context.NoModsFound);
        Assert.False(context.IsCancelled);
        Assert.Empty(context.Mods);
    }
}
