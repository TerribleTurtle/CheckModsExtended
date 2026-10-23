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

public class MatchModsWithApiStepTests
{
    [Fact]
    public async Task ExecuteAsync_UpdatesContextMods()
    {
        var service = new FakeModMatchingService();
        service.MatchModAction = m => m with { Status = ModStatus.Verified };
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MatchModsWithApiStep>();
        var step = new MatchModsWithApiStep(service, reporter, logger);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod>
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
            },
            SptVersion = new Version("3.9.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(ModStatus.Verified, context.Mods.First().Status);
    }

    [Fact]
    public async Task ExecuteAsync_sets_pending_confirmations_on_context()
    {
        var mod = new Mod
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
        };
        var pendingConfirmation = new PendingConfirmation(
            mod,
            new ModSearchResult(1, null, "Api Mod", "api-mod", null, null, 0, null, "url", null, null),
            50
        );

        var service = new FakeModMatchingService { PendingConfirmationsToReturn = { pendingConfirmation } };
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MatchModsWithApiStep>();
        var step = new MatchModsWithApiStep(service, reporter, logger);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod> { mod },
            SptVersion = new Version("3.9.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Single(context.PendingConfirmations);
    }
}
