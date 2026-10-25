using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Tests.Fakes;
using SemanticVersioning;
using Xunit;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Tests.Services.Pipeline.Steps;

public class EnrichModsWithVersionDataStepTests
{
    [Fact]
    public async Task ExecuteAsync_WithMatchedMods_UpdatesContext()
    {
        var service = new FakeModEnrichmentService();
        var mod2 = new Mod
        {
            Status = ModStatus.Verified,
            Local = new LocalModIdentity
            {
                Guid = "test",
                FilePath = "t",
                IsServerMod = false,
                LocalName = "test2",
                LocalAuthor = "t",
                LocalVersion = "1",
            },
            Api = new ForgeApiMetadata { ApiModId = 123 },
        };
        service.EnrichedModsToReturn = new List<Mod> { mod2 };
        var logger = new FakeLogger<EnrichModsWithVersionDataStep>();
        var step = new EnrichModsWithVersionDataStep(new FakeModCheckReporter(), service, logger);

        var mod = new Mod
        {
            Status = ModStatus.Verified,
            Local = new LocalModIdentity
            {
                Guid = "test",
                FilePath = "t",
                IsServerMod = false,
                LocalName = "t",
                LocalAuthor = "t",
                LocalVersion = "1",
            },
            Api = new ForgeApiMetadata { ApiModId = 123 },
        };
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod> { mod },
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal("test2", context.Mods.First().Local.LocalName);
    }

    [Fact]
    public async Task ExecuteAsync_WithDuplicateModGuids_DoesNotThrowArgumentException()
    {
        var service = new FakeModEnrichmentService();
        var dupNew = new Mod
        {
            Status = ModStatus.Verified,
            IsDuplicate = true,
            Local = new LocalModIdentity
            {
                Guid = "com.lacyway.ch",
                FilePath = "BepInEx\\plugins\\ContinuousHealing\\ContinuousHealing.dll",
                IsServerMod = false,
                LocalName = "ContinuousHealing",
                LocalAuthor = "lacyway",
                LocalVersion = "1.5.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 1884 },
        };
        var dupOld = dupNew with
        {
            Local = dupNew.Local with { FilePath = "BepInEx\\plugins\\ContinuousHealing.dll", LocalVersion = "1.4.0" },
        };

        service.EnrichedModsToReturn = [dupNew, dupOld];
        var logger = new FakeLogger<EnrichModsWithVersionDataStep>();
        var step = new EnrichModsWithVersionDataStep(new FakeModCheckReporter(), service, logger);

        var context = new UpdateWorkflowContext { Args = [], Mods = [dupNew, dupOld] };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(2, context.Mods.Count);
        Assert.Equal("1.5.0", context.Mods[0].Local.LocalVersion);
        Assert.Equal("1.4.0", context.Mods[1].Local.LocalVersion);
    }
}
