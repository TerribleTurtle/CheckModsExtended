using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Pipeline;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckModsExtended.Tests.Services.Pipeline;

[Collection("Sequential")]
public sealed class UpdateWorkflowOrchestratorTests
{
    [Fact]
    public async Task Run_pipeline_async_executes_all_steps_in_order_and_returns_mods()
    {
        // Arrange
        var step1 = new FakeWorkflowStep();
        var step2 = new FakeWorkflowStep
        {
            ExecuteAction = context => context.Mods.Add(ModFixture.CreateClientMod("test-guid")),
        };

        var orchestrator = new UpdateWorkflowOrchestrator(
            [step1, step2],
            NullLogger<UpdateWorkflowOrchestrator>.Instance
        );

        string[] args = [];

        // Act
        var result = await orchestrator.RunPipelineAsync(args, CancellationToken.None);

        // Assert
        Assert.True(step1.WasExecuted);
        Assert.True(step2.WasExecuted);
        Assert.Single(result.Mods);
        Assert.Equal("test-guid", result.Mods[0].Local.Guid);
    }

    [Fact]
    public async Task Run_pipeline_async_short_circuits_if_context_is_cancelled()
    {
        // Arrange
        var step1 = new FakeWorkflowStep { ExecuteAction = context => context.IsCancelled = true };
        var step2 = new FakeWorkflowStep();

        var orchestrator = new UpdateWorkflowOrchestrator(
            [step1, step2],
            NullLogger<UpdateWorkflowOrchestrator>.Instance
        );

        string[] args = [];

        // Act
        var result = await orchestrator.RunPipelineAsync(args, CancellationToken.None);

        // Assert
        Assert.True(step1.WasExecuted);
        Assert.False(step2.WasExecuted);
        Assert.Empty(result.Mods);
    }

    [Fact]
    public async Task Run_pipeline_async_bubbles_up_exceptions()
    {
        // Arrange
        var expectedException = new InvalidOperationException("Test exception");
        var step1 = new FakeWorkflowStep { ExecuteAction = context => throw expectedException };
        var step2 = new FakeWorkflowStep();

        var orchestrator = new UpdateWorkflowOrchestrator(
            [step1, step2],
            NullLogger<UpdateWorkflowOrchestrator>.Instance
        );

        string[] args = [];

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.RunPipelineAsync(args, CancellationToken.None)
        );

        Assert.Same(expectedException, exception);
        Assert.True(step1.WasExecuted);
        Assert.False(step2.WasExecuted);
    }

    [Fact]
    public async Task Run_pipeline_async_when_no_mods_found_skips_forge_steps_and_runs_cache_and_display_steps()
    {
        var scanStep = new FakeWorkflowStep
        {
            ExecuteAction = ctx =>
            {
                ctx.SptPath = "C:\\SPT";
                ctx.NoModsFound = true;
                ctx.Mods = [];
            },
        };
        var forgeStep = new FakeWorkflowStep();
        var cacheService = new FakeScanCacheService();
        var cacheStep = new CheckModsExtended.Services.Pipeline.Steps.CacheResultsStep(cacheService);
        var displayStep = new CheckModsExtended.Services.Pipeline.Steps.DisplayResultsStep(
            new FakeModCheckReporter(),
            new FakeLogger<CheckModsExtended.Services.Pipeline.Steps.DisplayResultsStep>(),
            new CheckModsExtended.Configuration.RuntimeConfig { Format = "json" }
        );

        var orchestrator = new UpdateWorkflowOrchestrator(
            [scanStep, forgeStep, cacheStep, displayStep],
            NullLogger<UpdateWorkflowOrchestrator>.Instance
        );

        var originalOut = Console.Out;
        using var sw = new System.IO.StringWriter();
        Console.SetOut(sw);
        UpdateWorkflowContext result;
        try
        {
            result = await orchestrator.RunPipelineAsync([], CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.True(result.NoModsFound);
        Assert.False(result.IsCancelled);
        Assert.False(forgeStep.WasExecuted);
        Assert.NotNull(cacheService.SavedRecord);
        Assert.Empty(cacheService.SavedRecord!.Response.Mods);
        Assert.Equal("[]", sw.ToString().Trim());
    }
}
