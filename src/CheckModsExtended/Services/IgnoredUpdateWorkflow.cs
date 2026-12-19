using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Services;

/// <summary>
/// Default <see cref="IIgnoredUpdateWorkflow"/>. Presents the currently-flagged updates in a checklist (already-ignored
/// ones pre-checked), rewrites the visible decisions while preserving ignores for mods not evaluated this run, and
/// offers to contribute any entries the community list doesn't already have as a GitHub issue.
/// </summary>
public sealed class IgnoredUpdateWorkflow(
    IIgnoredUpdateStore store,
    IModCheckReporter reporter,
    IBrowserLauncher browserLauncher,
    IRemoteIgnoreFileClient remoteIgnoreFileClient
) : IIgnoredUpdateWorkflow
{
    /// <inheritdoc />
    public async Task<EndOfRunChoice> RunAsync(IReadOnlyList<Mod>? mods, CancellationToken cancellationToken = default)
    {
        var currentMods = (mods ?? []).ToList();

        while (true)
        {
            currentMods = await ApplyIgnoredUpdatesFromStoreAsync(currentMods, store, cancellationToken);

            // One row per Forge mod id (paired server/client mods share an id and a single table row).
            var candidates = currentMods
                .Where(m =>
                    m.Update.UpdateStatus == UpdateStatus.UpdateAvailable
                    && m.Api.ApiModId != null
                    && !string.IsNullOrWhiteSpace(m.Update.LatestVersion)
                )
                .GroupBy(m => m.Api.ApiModId!.Value)
                .Select(g => g.First())
                .ToList();

            // The mods actually shown as "Updates available"; dismissed false positives are excluded.
            var openable = candidates.Where(m => !m.Update.UpdateSuppressed).ToList();
            var openablePageCount = BuildUpdatePageUrls(openable).Count;
            var installableCount = ModTargetSelector
                .Deduplicate(currentMods.Where(m => m.IsEligibleForInstall()), collapseSharedApiModId: true)
                .Count;

            var choice = reporter.PromptEndOfRun(
                openablePageCount,
                canManageIgnoredUpdates: candidates.Count > 0,
                installableUpdateCount: installableCount
            );

            switch (choice)
            {
                case EndOfRunChoice.OpenUpdatePages:
                    OpenUpdatePages(openable);
                    break;

                case EndOfRunChoice.ManageIgnoredUpdates:
                    await ManageIgnoredUpdatesAsync(currentMods, candidates, cancellationToken);
                    break;

                case EndOfRunChoice.InstallSafeUpdates:
                case EndOfRunChoice.Rescan:
                case EndOfRunChoice.LaunchWebGui:
                case EndOfRunChoice.Exit:
                    return choice;

                default:
                    return EndOfRunChoice.Exit;
            }
        }
    }

    internal static async Task<List<Mod>> ApplyIgnoredUpdatesFromStoreAsync(
        IReadOnlyList<Mod> mods,
        IIgnoredUpdateStore store,
        CancellationToken cancellationToken = default
    )
    {
        var updated = new List<Mod>(mods.Count);
        foreach (var mod in mods)
        {
            if (mod.Update.UpdateStatus == UpdateStatus.UpdateAvailable)
            {
                var ignored = await store.GetIgnoredUpdateAsync(mod, cancellationToken);
                if (ignored is not null)
                {
                    updated.Add(mod.WithUpdateSuppressed(true, ignored.Source));
                }
                else if (mod.Update.UpdateSuppressed || mod.Update.UpdateSuppressedSource is not null)
                {
                    updated.Add(mod.WithUpdateSuppressed(false, null));
                }
                else
                {
                    updated.Add(mod);
                }
            }
            else if (mod.Update.UpdateSuppressed || mod.Update.UpdateSuppressedSource is not null)
            {
                updated.Add(mod.WithUpdateSuppressed(false, null));
            }
            else
            {
                updated.Add(mod);
            }
        }

        return updated;
    }

    /// <summary>
    /// Opens each updatable mod's Forge page in the browser, then reports how many opened.
    /// </summary>
    private void OpenUpdatePages(IReadOnlyList<Mod> openable)
    {
        var urls = BuildUpdatePageUrls(openable);

        var opened = 0;
        foreach (var url in urls)
        {
            if (browserLauncher.TryOpenUrl(url).IsT0)
            {
                opened++;
            }
        }

        reporter.UpdatePagesOpened(opened, urls.Count);
    }

    /// <summary>
    /// Builds the deduplicated list of Forge mod-page URLs to open for the given updatable mods. Prefers the mod's
    /// known detail URL, falling back to one constructed from its Forge id and slug.
    /// </summary>
    internal static IReadOnlyList<string> BuildUpdatePageUrls(IReadOnlyList<Mod> openable)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var mod in openable)
        {
            var url = SecurityHelper.TryGetSafeHttpUri(mod.Api.ApiUrl, out var safeDetailUri)
                ? safeDetailUri.AbsoluteUri
                : (mod.Api.ApiModId.HasValue ? ForgeUrls.ModPage(mod.Api.ApiModId.Value, mod.Api.ApiSlug) : null);

            if (!string.IsNullOrWhiteSpace(url) && seen.Add(url))
            {
                urls.Add(url);
            }
        }

        return urls;
    }

    /// <summary>
    /// Runs the ignore-management checklist for the available updates and persists the result, then offers to
    /// contribute the just-confirmed ignores.
    /// </summary>
    private async Task ManageIgnoredUpdatesAsync(
        IReadOnlyList<Mod> mods,
        IReadOnlyList<Mod> candidates,
        CancellationToken cancellationToken
    )
    {
        var existing = await store.LoadAsync(cancellationToken);
        var preIgnoredIds = candidates
            .Where(m => m.Update.UpdateSuppressed)
            .Select(m => m.Api.ApiModId!.Value)
            .ToHashSet();
        var selected = reporter.SelectUpdatesToIgnore(candidates, preIgnoredIds);
        var chosen = selected.Select(m => ToIgnoredUpdate(m, existing)).ToList();

        var evaluatedCandidates = candidates.Select(m => ToIgnoredUpdate(m, existing)).ToList();
        var newSet = BuildNewSet(existing, evaluatedCandidates, chosen);
        await store.SaveAsync(newSet, cancellationToken);

        await OfferReportAsync(chosen, cancellationToken);
    }

    /// <summary>
    /// Offers to contribute the just-confirmed ignores as a templated GitHub issue, opening the user's browser to a
    /// pre-filled new-issue form when they accept. Only entries the community list doesn't already have are offered.
    /// </summary>
    /// <param name="chosen">The entries the user confirmed as ignored this run.</param>
    /// <param name="cancellationToken">Token to cancel the community-list fetch.</param>
    private async Task OfferReportAsync(IReadOnlyList<IgnoredUpdate> chosen, CancellationToken cancellationToken)
    {
        var userChosen = chosen.Where(e => e.Source != IgnoreSource.Remote).ToList();
        if (userChosen.Count == 0)
        {
            return;
        }

        var community = await FetchCommunityIgnoresAsync(cancellationToken);
        var reportable = SelectReportableEntries(userChosen, community);

        // Nothing to contribute.
        if (reportable.Count == 0)
        {
            return;
        }

        if (!reporter.PromptReportIgnores())
        {
            return;
        }

        var url = IgnoreReportUrl.Build(reportable, out var prefilled);
        var opened = browserLauncher.TryOpenUrl(url).IsT0;
        reporter.IgnoreReportOpened(url, opened, prefilled);
    }

    /// <summary>
    /// Fetches the community (remote) ignore list for comparison only, returning an empty list when it isn't configured
    /// or can't be fetched.
    /// </summary>
    private async Task<IReadOnlyList<IgnoredUpdate>> FetchCommunityIgnoresAsync(CancellationToken cancellationToken)
    {
        if (!remoteIgnoreFileClient.IsConfigured)
        {
            return [];
        }

        return await remoteIgnoreFileClient.FetchAsync(cancellationToken) ?? [];
    }

    /// <summary>
    /// Returns the entries worth contributing: those from <paramref name="chosen"/> whose key isn't already present in
    /// the <paramref name="community"/> list. Matching uses <see cref="IgnoredUpdate.Key"/> compared case-insensitively.
    /// An empty result means the community already covers everything chosen.
    /// </summary>
    internal static IReadOnlyList<IgnoredUpdate> SelectReportableEntries(
        IReadOnlyList<IgnoredUpdate> chosen,
        IReadOnlyList<IgnoredUpdate> community
    )
    {
        var communityKeys = community.Select(e => e.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return chosen
            .Where(e =>
                e.Source != IgnoreSource.Remote
                && !communityKeys.Contains(e.Key)
                && !community.Any(c =>
                    c.ApiModId == e.ApiModId
                    && SemVer.AreVersionsEquivalent(c.LocalVersion, e.LocalVersion)
                    && SemVer.AreVersionsEquivalent(c.IgnoredLatestVersion, e.IgnoredLatestVersion)
                )
            )
            .ToList();
    }

    /// <summary>
    /// Builds the new ignore set. Preserves existing entries whose triple was not presented in
    /// <paramref name="evaluatedCandidates"/>, removes unchecked candidate triples (including unchecked remote
    /// candidates), and adds this run's selected entries while preserving remote source metadata.
    /// </summary>
    internal static List<IgnoredUpdate> BuildNewSet(
        IReadOnlyList<IgnoredUpdate> existing,
        IReadOnlyList<IgnoredUpdate> evaluatedCandidates,
        IReadOnlyList<IgnoredUpdate> selected
    )
    {
        var result = existing.Where(e => !evaluatedCandidates.Any(c => MatchesTriple(e, c))).ToList();
        return AppendSelectedEntries(result, existing, selected);
    }

    /// <summary>
    /// Builds the new ignore set. Keep existing entries for mods that weren't evaluated this run and preserve
    /// <see cref="IgnoreSource.Remote"/> entries, then add this run's selected entries.
    /// </summary>
    internal static List<IgnoredUpdate> BuildNewSet(
        IReadOnlyList<IgnoredUpdate> existing,
        ISet<int> evaluatedApiModIds,
        IReadOnlyList<IgnoredUpdate> selected
    )
    {
        var result = existing
            .Where(e => e.Source == IgnoreSource.Remote || !evaluatedApiModIds.Contains(e.ApiModId))
            .ToList();
        return AppendSelectedEntries(result, existing, selected);
    }

    private static List<IgnoredUpdate> AppendSelectedEntries(
        List<IgnoredUpdate> result,
        IReadOnlyList<IgnoredUpdate> existing,
        IReadOnlyList<IgnoredUpdate> selected
    )
    {
        var keys = result.Select(e => e.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in selected)
        {
            var existingMatch = FindExistingMatch(
                existing,
                entry.ApiModId,
                entry.LocalVersion,
                entry.IgnoredLatestVersion
            );
            var resolved = existingMatch is not null
                ? entry with
                {
                    Source = existingMatch.Source,
                    DismissedUtc = existingMatch.DismissedUtc ?? entry.DismissedUtc,
                }
                : entry;

            if (keys.Add(resolved.Key) && !result.Any(r => MatchesTriple(r, resolved)))
            {
                result.Add(resolved);
            }
        }

        return result;
    }

    private static bool MatchesTriple(IgnoredUpdate left, IgnoredUpdate right)
    {
        return left.ApiModId == right.ApiModId
            && SemVer.AreVersionsEquivalent(left.LocalVersion, right.LocalVersion)
            && SemVer.AreVersionsEquivalent(left.IgnoredLatestVersion, right.IgnoredLatestVersion);
    }

    private static IgnoredUpdate? FindExistingMatch(
        IReadOnlyList<IgnoredUpdate> existing,
        int apiModId,
        string localVersion,
        string latestVersion
    )
    {
        var candidateKey = $"{apiModId}|{localVersion}|{latestVersion}";
        var exact = existing.FirstOrDefault(e =>
            string.Equals(e.Key, candidateKey, StringComparison.OrdinalIgnoreCase)
        );
        if (exact is not null)
        {
            return exact;
        }

        return existing.FirstOrDefault(e =>
            e.ApiModId == apiModId
            && SemVer.AreVersionsEquivalent(e.LocalVersion, localVersion)
            && SemVer.AreVersionsEquivalent(e.IgnoredLatestVersion, latestVersion)
        );
    }

    private static IgnoredUpdate ToIgnoredUpdate(Mod mod, IReadOnlyList<IgnoredUpdate> existing)
    {
        var apiModId = mod.Api.ApiModId!.Value;
        var localVersion = mod.Local.LocalVersion;
        var latestVersion = mod.Update.LatestVersion ?? string.Empty;
        var existingMatch = FindExistingMatch(existing, apiModId, localVersion, latestVersion);

        return new IgnoredUpdate(
            ApiModId: apiModId,
            LocalVersion: localVersion,
            IgnoredLatestVersion: latestVersion,
            Name: mod.DisplayName,
            Guid: string.IsNullOrWhiteSpace(mod.Local.Guid) ? null : mod.Local.Guid,
            Source: existingMatch?.Source ?? IgnoreSource.User,
            DismissedUtc: existingMatch?.DismissedUtc ?? DateTimeOffset.UtcNow
        );
    }
}
