using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services.Pipeline.Steps;

/// <summary>
/// Workflow step that offers to fetch remote ignores.
/// </summary>
public sealed class MaybeFetchRemoteIgnoresStep(
    IRemoteIgnoreFileClient remoteIgnoreFileClient,
    IIgnoredUpdateStore ignoredUpdateStore,
    IModCheckReporter reporter,
    ILogger<MaybeFetchRemoteIgnoresStep> logger,
    IOptions<IgnoredUpdateOptions> options,
    ISettingsService settingsService,
    RuntimeConfig? runtimeConfig = null
) : IWorkflowStep
{
    /// <inheritdoc />
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken = default)
    {
        logger.LogDebug("Offering remote ignore list refresh");

        if (!remoteIgnoreFileClient.IsConfigured)
        {
            return;
        }

        var useCommunityList = await ResolveUseCommunityListAsync(cancellationToken);

        if (useCommunityList == false)
        {
            return;
        }

        if (useCommunityList == true)
        {
            var remoteSilent = await remoteIgnoreFileClient.FetchAsync(cancellationToken);
            if (remoteSilent is not null)
            {
                await ignoredUpdateStore.SyncRemoteIgnoresAsync(remoteSilent, cancellationToken);
            }
            return;
        }

        if (
            runtimeConfig?.SuppressPipelineOutput == true
            || runtimeConfig?.IsHeadless == true
            || CliOutputFormatter.IsStructured(runtimeConfig?.Format)
            || !reporter.IsInteractive
        )
        {
            return;
        }

        reporter.Blank();
        reporter.Heading("Community ignore list...", WebScanPhase.CommunityIgnores);

        if (reporter.PromptFetchRemoteIgnores())
        {
            await settingsService.UpdateIgnoredUpdateOptionsAsync(o => o.UseCommunityList = true, cancellationToken);
            var remote = await remoteIgnoreFileClient.FetchAsync(cancellationToken);
            if (remote is null)
            {
                reporter.RemoteIgnoresUnavailable();
            }
            else
            {
                reporter.RemoteIgnoresMerged(
                    await ignoredUpdateStore.SyncRemoteIgnoresAsync(remote, cancellationToken)
                );
            }
        }
        else
        {
            await settingsService.UpdateIgnoredUpdateOptionsAsync(o => o.UseCommunityList = false, cancellationToken);
        }

        reporter.Blank();
        reporter.Rule();
    }

    private async Task<bool?> ResolveUseCommunityListAsync(CancellationToken cancellationToken)
    {
        var persistedJson = await settingsService.GetPersistedSettingsAsync(cancellationToken);
        if (
            SettingsService.TryReadIgnoredUpdateOptions(
                persistedJson,
                out var persistedOptions,
                out var hasExplicitUseCommunityList
            ) && hasExplicitUseCommunityList
        )
        {
            return persistedOptions.UseCommunityList;
        }

        return options.Value.UseCommunityList;
    }
}
