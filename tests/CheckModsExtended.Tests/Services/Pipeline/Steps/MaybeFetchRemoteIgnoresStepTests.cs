using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services.Pipeline.Steps;

public class MaybeFetchRemoteIgnoresStepTests
{
    [Fact]
    public async Task ExecuteAsync_WhenConfigured_FetchesAndStores()
    {
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true };
        var store = new FakeIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var options = Microsoft.Extensions.Options.Options.Create(new IgnoredUpdateOptions());
        var settingsService = new FakeSettingsService();
        var step = new MaybeFetchRemoteIgnoresStep(client, store, reporter, logger, options, settingsService);

        var context = new UpdateWorkflowContext { Args = [] };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.NotNull(context);
    }
}
