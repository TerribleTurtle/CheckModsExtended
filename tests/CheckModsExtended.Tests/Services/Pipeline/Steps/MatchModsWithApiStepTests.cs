using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SemanticVersioning;
using Xunit;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Tests.Services.Pipeline.Steps;

public sealed class MatchModsWithApiStepTests
{
    private static ModSearchResult Match(int id, string name, string slug)
    {
        return new ModSearchResult(
            Id: id,
            HubId: null,
            Name: name,
            Slug: slug,
            Teaser: null,
            Thumbnail: null,
            Downloads: 0,
            SourceCodeLinks: null,
            DetailUrl: $"https://sp-mod.com/mod/{id}/{slug}",
            Owner: null,
            Versions: null
        );
    }

    private static Mod ClientMod(string guid, string name)
    {
        var mod = ModFixture.CreateClientMod(guid, name, "1.0.0", "Author");
        return mod with { Local = mod.Local with { FilePath = $"plugins/{name}.dll" } };
    }

    [Fact]
    public async Task ExecuteAsync_UpdatesContextMods()
    {
        var service = new FakeModMatchingService();
        service.MatchModAction = m => m with { Status = ModStatus.Verified };
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<MatchModsWithApiStep>();
        var step = new MatchModsWithApiStep(
            service,
            reporter,
            new RuntimeConfig(),
            new FakeConfirmedMatchStore(),
            logger
        );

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
        var step = new MatchModsWithApiStep(
            service,
            reporter,
            new RuntimeConfig { IsHeadless = true },
            new FakeConfirmedMatchStore(),
            logger
        );

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod> { mod },
            SptVersion = new Version("3.9.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Single(context.PendingConfirmations);
    }

    [Fact]
    public async Task Resolves_correct_index_when_duplicate_local_names_exist()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod1 = ClientMod("com.x.mod1", "Face the Knight - Mask Fix");
        var mod2 = ClientMod("com.x.mod2", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        var reporter = new FakeModCheckReporter
        {
            IsInteractive = true,
            OnPromptForConfirmation = confirmation => confirmation.OriginalMod.Local.Guid == "com.x.mod2",
        };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod1, mod2],
            SptVersion = new Version("3.0.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(2, reporter.PromptForConfirmationCallCount);
        Assert.Empty(context.PendingConfirmations);
        Assert.Equal(2, context.Mods.Count);
        Assert.Equal(ModStatus.NoMatch, context.Mods[0].Status);
        Assert.Equal(ModStatus.Verified, context.Mods[1].Status);
        Assert.Equal(70, context.Mods[1].Api.ApiModId);
        Assert.False(store.Matches.ContainsKey("com.x.mod1"));
        Assert.True(store.Matches.ContainsKey("com.x.mod2"));
    }

    [Fact]
    public async Task Suppress_pipeline_output_skips_confirmation_prompts_and_preserves_pending_confirmations()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod = ClientMod("com.x.face", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptForConfirmationResult = true };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false, SuppressPipelineOutput = true },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod],
            SptVersion = new Version("3.0.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(0, reporter.PromptForConfirmationCallCount);
        Assert.Single(context.PendingConfirmations);
        Assert.Equal(ModStatus.NeedsConfirmation, context.Mods[0].Status);
        Assert.False(store.Matches.ContainsKey("com.x.face"));
    }

    [Fact]
    public async Task Interactive_mode_preserves_confirmations_when_reporter_not_interactive()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod = ClientMod("com.x.face", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        var reporter = new FakeModCheckReporter { IsInteractive = false };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod],
            SptVersion = new Version("3.0.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Single(context.PendingConfirmations);
        Assert.Equal(ModStatus.NeedsConfirmation, context.Mods[0].Status);
    }

    [Fact]
    public async Task Interactive_mode_accepts_confirmation()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod = ClientMod("com.x.face", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptForConfirmationResult = true };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod],
            SptVersion = new Version("3.0.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Empty(context.PendingConfirmations);
        Assert.Equal(ModStatus.Verified, context.Mods[0].Status);
        Assert.True(store.Matches.ContainsKey("com.x.face"));
    }

    [Fact]
    public async Task Interactive_mode_consumes_confirmations_and_returns_empty()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod = ClientMod("com.x.face", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptForConfirmationResult = false };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod],
            SptVersion = new Version("3.0.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Empty(context.PendingConfirmations);
        Assert.Equal(ModStatus.NoMatch, context.Mods[0].Status);
    }

    [Fact]
    public async Task Interactive_mode_forwards_cancellation_token_to_confirmation_prompt()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod1 = ClientMod("com.x.mod1", "Face the Knight - Mask Fix");
        var mod2 = ClientMod("com.x.mod2", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        using var cts = new CancellationTokenSource();
        var reporter = new FakeModCheckReporter
        {
            IsInteractive = true,
            OnPromptForConfirmation = _ =>
            {
                cts.Cancel();
                return false;
            },
        };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod1, mod2],
            SptVersion = new Version("3.0.0"),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => step.ExecuteAsync(context, cts.Token));

        Assert.Equal(1, reporter.PromptForConfirmationCallCount);
        Assert.Equal(cts.Token, reporter.LastPromptForConfirmationToken);
        Assert.Empty(store.Matches);
    }

    [Fact]
    public async Task Structured_format_skips_confirmation_prompts_and_preserves_pending_confirmations()
    {
        var api = new FakeModSearchClient
        {
            OnGetModByGuid = _ => new NotFound(),
            OnSearch = _ => new List<ModSearchResult> { Match(70, "Knight Mask Fix", "zzz") },
        };
        var mod = ClientMod("com.x.face", "Face the Knight - Mask Fix");
        var store = new FakeConfirmedMatchStore();
        var matchingService = new ModMatchingService(
            new ModLookupStrategy(api),
            Options.Create(new ModMatchingOptions()),
            NullLogger<ModMatchingService>.Instance,
            store,
            api
        );
        var reporter = new FakeModCheckReporter { IsInteractive = true, PromptForConfirmationResult = true };
        var step = new MatchModsWithApiStep(
            matchingService,
            reporter,
            new RuntimeConfig { IsHeadless = false, Format = "json" },
            store,
            new FakeLogger<MatchModsWithApiStep>()
        );
        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [mod],
            SptVersion = new Version("3.0.0"),
        };

        await step.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(0, reporter.PromptForConfirmationCallCount);
        Assert.Single(context.PendingConfirmations);
        Assert.Equal(ModStatus.NeedsConfirmation, context.Mods[0].Status);
    }
}
