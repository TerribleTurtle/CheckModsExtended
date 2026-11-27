using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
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
    public async Task ExecuteAsync(UpdateWorkflowContext context, CancellationToken cancellationToken)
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

        if (Console.IsInputRedirected || runtimeConfig?.IsHeadless == true || !reporter.IsInteractive)
        {
            return;
        }

        reporter.Blank();
        reporter.Heading("Community ignore list...");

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
        var liveValue = await TryReadLiveUseCommunityListAsync(cancellationToken);
        return liveValue ?? options.Value.UseCommunityList;
    }

    private async Task<bool?> TryReadLiveUseCommunityListAsync(CancellationToken cancellationToken)
    {
        try
        {
            var rawJson = await settingsService.GetSettingsAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(
                rawJson,
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }
            );

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            bool? fallbackValue = null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (
                    string.Equals(prop.Name, "IgnoredUpdateOptions", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Object
                )
                {
                    bool? sectionFallback = null;
                    foreach (var child in prop.Value.EnumerateObject())
                    {
                        if (string.Equals(child.Name, "UseCommunityList", StringComparison.Ordinal))
                        {
                            if (child.Value.ValueKind == JsonValueKind.True)
                            {
                                return true;
                            }

                            if (child.Value.ValueKind == JsonValueKind.False)
                            {
                                return false;
                            }
                        }
                        else if (string.Equals(child.Name, "UseCommunityList", StringComparison.OrdinalIgnoreCase))
                        {
                            if (child.Value.ValueKind == JsonValueKind.True)
                            {
                                sectionFallback = true;
                            }
                            else if (child.Value.ValueKind == JsonValueKind.False)
                            {
                                sectionFallback = false;
                            }
                        }
                    }

                    if (sectionFallback.HasValue)
                    {
                        fallbackValue = sectionFallback;
                    }
                }
            }

            return fallbackValue;
        }
        catch (JsonException)
        {
            // Fall back to IOptions when persisted settings JSON is malformed
        }

        return null;
    }
}
