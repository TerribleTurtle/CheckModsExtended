using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using SemanticVersioning;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Services;

/// <inheritdoc />
public sealed class ModResolutionService(IModLookupStrategy modLookupStrategy) : IModResolutionService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<Mod>> FetchSourceCodeUrlsForModsAsync(
        IEnumerable<Mod> mods,
        Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var modsList = mods.ToList();
        var modsWithNames = modsList.Where(m => !string.IsNullOrWhiteSpace(m.Local.LocalName)).ToList();

        if (modsWithNames.Count == 0)
        {
            return modsList;
        }

        var updatedMods = modsList.ToArray();

        await Parallel.ForEachAsync(
            Enumerable.Range(0, modsList.Count),
            new ParallelOptions { CancellationToken = cancellationToken },
            async (index, ct) =>
            {
                var mod = updatedMods[index];
                if (!string.IsNullOrWhiteSpace(mod.Local.LocalName))
                {
                    updatedMods[index] = await ResolveAndFetchUrlAsync(mod, sptVersion, ct);
                }
            }
        );

        return updatedMods.ToList();
    }

    /// <inheritdoc />
    public async Task<(
        IReadOnlyList<ModPair> UpdatedPairs,
        IReadOnlyList<Mod> UpdatedMods
    )> FetchSourceCodeUrlsForPairedModsAsync(
        IEnumerable<ModPair> pairs,
        Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        var pairsList = pairs.ToList();
        var validPairs = pairsList
            .Where(p =>
                !string.IsNullOrWhiteSpace(p.ServerMod?.Local.LocalName)
                || !string.IsNullOrWhiteSpace(p.ClientMod?.Local.LocalName)
            )
            .ToList();

        if (validPairs.Count == 0)
        {
            return (pairsList, []);
        }

        var updatedPairs = pairsList.ToArray();
        var allUpdatedMods = new ConcurrentBag<Mod>();

        await Parallel.ForEachAsync(
            Enumerable.Range(0, pairsList.Count),
            new ParallelOptions { CancellationToken = cancellationToken },
            async (index, ct) =>
            {
                var pair = updatedPairs[index];
                if (
                    !string.IsNullOrWhiteSpace(pair.ServerMod?.Local.LocalName)
                    || !string.IsNullOrWhiteSpace(pair.ClientMod?.Local.LocalName)
                )
                {
                    var (updatedPair, updatedMods) = await ResolveAndFetchUrlForPairAsync(pair, sptVersion, ct);
                    updatedPairs[index] = updatedPair;
                    foreach (var mod in updatedMods)
                    {
                        allUpdatedMods.Add(mod);
                    }
                }
            }
        );

        return (updatedPairs.ToList(), allUpdatedMods.ToList());
    }

    private async Task<Mod> ResolveAndFetchUrlAsync(
        Mod mod,
        Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        if (mod.Api.ApiSourceCodeUrl is not null || mod.Api.ApiUrl is not null)
        {
            return mod;
        }

        var lookupResult = await modLookupStrategy.LookupModAsync(mod, sptVersion, null, cancellationToken);

        if (lookupResult is null || lookupResult.Value.ConfidenceScore < MatchingConstants.NameSearchFuzzyThreshold)
        {
            return mod;
        }

        return mod.WithApiMatch(lookupResult.Value.Match);
    }

    private async Task<(ModPair UpdatedPair, List<Mod> UpdatedMods)> ResolveAndFetchUrlForPairAsync(
        ModPair pair,
        Version sptVersion,
        CancellationToken cancellationToken
    )
    {
        var selectedMod = pair.SelectedMod;

        if (selectedMod.Api.ApiSourceCodeUrl is not null || selectedMod.Api.ApiUrl is not null)
        {
            return (pair, []);
        }

        List<string> guidsToTry = [];
        if (!string.IsNullOrWhiteSpace(pair.ServerMod?.Local.Guid))
        {
            guidsToTry.Add(pair.ServerMod.Local.Guid);
        }

        if (
            !string.IsNullOrWhiteSpace(pair.ClientMod?.Local.Guid)
            && !guidsToTry.Contains(pair.ClientMod.Local.Guid, StringComparer.OrdinalIgnoreCase)
        )
        {
            guidsToTry.Add(pair.ClientMod.Local.Guid);
        }

        var lookupResult = await modLookupStrategy.LookupModAsync(
            selectedMod,
            sptVersion,
            guidsToTry,
            cancellationToken
        );

        if (lookupResult is null || lookupResult.Value.ConfidenceScore < MatchingConstants.NameSearchFuzzyThreshold)
        {
            return (pair, []);
        }

        var match = lookupResult.Value.Match;

        var finalUpdatedMods = new List<Mod>();
        var finalUpdatedServerMod = pair.ServerMod;
        var finalUpdatedClientMod = pair.ClientMod;

        if (finalUpdatedServerMod != null)
        {
            finalUpdatedServerMod = finalUpdatedServerMod.WithApiMatch(match);
            finalUpdatedMods.Add(finalUpdatedServerMod);
        }

        if (finalUpdatedClientMod != null)
        {
            finalUpdatedClientMod = finalUpdatedClientMod.WithApiMatch(match);
            finalUpdatedMods.Add(finalUpdatedClientMod);
        }

        var resolvedSelectedMod = pair.SelectedMod.Local.IsServerMod
            ? (finalUpdatedServerMod ?? pair.SelectedMod.WithApiMatch(match))
            : (finalUpdatedClientMod ?? pair.SelectedMod.WithApiMatch(match));

        resolvedSelectedMod = resolvedSelectedMod with
        {
            Local = resolvedSelectedMod.Local with
            {
                AlternateGuids = pair.SelectedMod.Local.AlternateGuids,
                PairedComponentPath =
                    pair.SelectedMod.Local.PairedComponentPath ?? resolvedSelectedMod.Local.PairedComponentPath,
            },
        };

        var finalUpdatedPair = new ModPair
        {
            ServerMod = finalUpdatedServerMod,
            ClientMod = finalUpdatedClientMod,
            SelectedMod = resolvedSelectedMod,
            Notes = pair.Notes,
        };

        return (finalUpdatedPair, finalUpdatedMods);
    }
}
