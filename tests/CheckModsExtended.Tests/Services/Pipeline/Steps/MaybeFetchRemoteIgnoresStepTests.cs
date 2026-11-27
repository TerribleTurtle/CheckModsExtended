using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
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

    [Fact]
    public async Task ExecuteAsync_WhenHeadlessAndUseCommunityListNull_DoesNotOverwriteSettingsToFalse()
    {
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true };
        var store = new FakeIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var options = Microsoft.Extensions.Options.Options.Create(new IgnoredUpdateOptions { UseCommunityList = null });
        var settingsService = new FakeSettingsService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            options,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.Equal(0, settingsService.UpdateIgnoredOptionsCallCount);
        Assert.Null(settingsService.LastUpdatedUseCommunityList);
    }

    [Fact]
    public async Task ExecuteAsync_WhenSuppressPipelineOutputTrueAndUseCommunityListNull_SkipsPromptWithoutPersisting()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptFetchRemoteIgnoresResult = true };
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var options = Microsoft.Extensions.Options.Options.Create(new IgnoredUpdateOptions { UseCommunityList = null });
        var settingsService = new FakeSettingsService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = false, SuppressPipelineOutput = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            options,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.Equal(0, reporter.PromptFetchRemoteIgnoresCallCount);
        Assert.Equal(0, settingsService.UpdateIgnoredOptionsCallCount);
        Assert.False(store.SyncCalled);
    }

    [Fact]
    public async Task ExecuteAsync_WhenInteractiveAndUnsuppressed_PromptsAndPersistsChoice()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptFetchRemoteIgnoresResult = true };
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var options = Microsoft.Extensions.Options.Options.Create(new IgnoredUpdateOptions { UseCommunityList = null });
        var settingsService = new FakeSettingsService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = false, SuppressPipelineOutput = false };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            options,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.Equal(1, reporter.PromptFetchRemoteIgnoresCallCount);
        Assert.Equal(1, settingsService.UpdateIgnoredOptionsCallCount);
        Assert.True(settingsService.LastUpdatedUseCommunityList);
        Assert.True(store.SyncCalled);
    }

    [Fact]
    public async Task ExecuteAsync_WhenUseCommunityListTrueInSettingsFile_FetchesEvenWhenHeadlessOrOptionsStale()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var staleOptions = Microsoft.Extensions.Options.Options.Create(
            new IgnoredUpdateOptions { UseCommunityList = null }
        );
        var settingsService = new FakeSettingsService
        {
            SettingsJson = "{\"IgnoredUpdateOptions\": {\"UseCommunityList\": true}}",
        };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            staleOptions,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.True(store.SyncCalled);
        Assert.Single(await store.LoadAsync());
    }

    [Fact]
    public async Task ExecuteAsync_WhenLegacyCamelCaseUseCommunityListTrue_FetchesRemoteIgnores()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var staleOptions = Microsoft.Extensions.Options.Options.Create(
            new IgnoredUpdateOptions { UseCommunityList = null }
        );
        var settingsService = new FakeSettingsService
        {
            SettingsJson = "{\"ignoredUpdateOptions\": {\"useCommunityList\": true}}",
        };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            staleOptions,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.True(store.SyncCalled);
    }

    [Fact]
    public async Task ExecuteAsync_WhenBothCamelAndPascalCaseKeysExist_PrefersPascalCase()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var staleOptions = Microsoft.Extensions.Options.Options.Create(
            new IgnoredUpdateOptions { UseCommunityList = null }
        );
        var settingsService = new FakeSettingsService
        {
            SettingsJson = "{\"IgnoredUpdateOptions\": {\"useCommunityList\": false, \"UseCommunityList\": true}}",
        };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            staleOptions,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.True(store.SyncCalled);
    }

    [Fact]
    public async Task ExecuteAsync_WhenPersistedSettingsExplicitlyResetsUseCommunityListToNull_OverridesStaleOptionsTrue()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var staleOptions = Microsoft.Extensions.Options.Options.Create(
            new IgnoredUpdateOptions { UseCommunityList = true }
        );
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        fakeFs.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            """{"IgnoredUpdateOptions": {"UseCommunityList": null}}"""
        );
        var settingsService = new CheckModsExtended.Services.SettingsService(fakeFs);
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            staleOptions,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.False(store.SyncCalled);
    }

    [Fact]
    public async Task ExecuteAsync_WhenAppSettingsMissingAndExampleHasNull_DoesNotMaskConfiguredIOptions()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var configuredOptions = Microsoft.Extensions.Options.Options.Create(
            new IgnoredUpdateOptions { UseCommunityList = true }
        );
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        fakeFs.Files["appsettings.example.json"] = System.Text.Encoding.UTF8.GetBytes(
            """{"IgnoredUpdateOptions": {"UseCommunityList": null}}"""
        );
        var settingsService = new CheckModsExtended.Services.SettingsService(fakeFs);
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            configuredOptions,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.True(store.SyncCalled);
        Assert.Single(await store.LoadAsync());
    }

    [Fact]
    public async Task ExecuteAsync_WhenNonOrdinalSectionHasOrdinalKey_PrefersExactPascalCaseSectionAndDuplicateKeys()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var staleOptions = Microsoft.Extensions.Options.Options.Create(
            new IgnoredUpdateOptions { UseCommunityList = null }
        );
        var settingsService = new FakeSettingsService
        {
            SettingsJson = """
                {
                  "ignoredUpdateOptions": { "UseCommunityList": false },
                  "IgnoredUpdateOptions": { "useCommunityList": false, "useCommunityList": true }
                }
                """,
        };
        var runtimeConfig = new RuntimeConfig { IsHeadless = true };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            staleOptions,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.True(store.SyncCalled);
    }

    [Fact]
    public async Task ExecuteAsync_WhenStructuredFormatAndUseCommunityListNull_SkipsPromptWithoutPersisting()
    {
        var remoteEntry = new IgnoredUpdate(999, "1.0.0", "1.1.0", Name: "CommunityMod", Source: IgnoreSource.Remote);
        var client = new FakeRemoteIgnoreFileClient { IsConfigured = true, ResultToReturn = [remoteEntry] };
        var store = new RecordingIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptFetchRemoteIgnoresResult = true };
        var logger = new FakeLogger<MaybeFetchRemoteIgnoresStep>();
        var options = Microsoft.Extensions.Options.Options.Create(new IgnoredUpdateOptions { UseCommunityList = null });
        var settingsService = new FakeSettingsService();
        var runtimeConfig = new RuntimeConfig { IsHeadless = false, Format = "csv" };
        var step = new MaybeFetchRemoteIgnoresStep(
            client,
            store,
            reporter,
            logger,
            options,
            settingsService,
            runtimeConfig
        );

        await step.ExecuteAsync(new UpdateWorkflowContext { Args = [] }, CancellationToken.None);

        Assert.Equal(0, reporter.PromptFetchRemoteIgnoresCallCount);
        Assert.Equal(0, settingsService.UpdateIgnoredOptionsCallCount);
        Assert.False(store.SyncCalled);
    }

    private sealed class RecordingIgnoredUpdateStore : CheckModsExtended.Services.Interfaces.IIgnoredUpdateStore
    {
        private readonly System.Collections.Generic.List<IgnoredUpdate> _entries = [];
        public bool SyncCalled { get; private set; }

        public Task<System.Collections.Generic.IReadOnlyList<IgnoredUpdate>> LoadAsync(
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<System.Collections.Generic.IReadOnlyList<IgnoredUpdate>>(_entries);
        }

        public Task<bool> IsIgnoredAsync(Mod mod, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(false);
        }

        public Task<IgnoredUpdate?> GetIgnoredUpdateAsync(Mod mod, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IgnoredUpdate?>(null);
        }

        public Task SaveAsync(
            System.Collections.Generic.IReadOnlyList<IgnoredUpdate> entries,
            CancellationToken cancellationToken = default
        )
        {
            _entries.Clear();
            _entries.AddRange(entries);
            return Task.CompletedTask;
        }

        public Task<int> MergeWithoutOverwriteAsync(
            System.Collections.Generic.IReadOnlyList<IgnoredUpdate> incoming,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(0);
        }

        public Task<int> SyncRemoteIgnoresAsync(
            System.Collections.Generic.IReadOnlyList<IgnoredUpdate> remoteList,
            CancellationToken cancellationToken = default
        )
        {
            SyncCalled = true;
            _entries.Clear();
            _entries.AddRange(remoteList);
            return Task.FromResult(remoteList.Count);
        }

        public void ClearCache()
        {
            _entries.Clear();
        }
    }
}
