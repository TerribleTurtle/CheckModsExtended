using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Service responsible for reconciling server and client mod components. Matches components of the same mod and selects
/// the best version when duplicates exist.
/// </summary>
public sealed class ModReconciliationService(ILogger<ModReconciliationService> logger) : IModReconciliationService
{
    /// <summary>
    /// Reconciles server and client mods into a unified list, pairing matching components and selecting the optimal version.
    /// Heuristics applied:
    /// - Matches mods first by exact GUID.
    /// - Then matches remaining mods by normalized names (removing common component suffixes).
    /// - When pairing components, selects the component with a valid, newer version.
    /// - Defaults to the server component if versions are identical or cannot be determined.
    /// </summary>
    /// <param name="serverMods">The list of installed server mods.</param>
    /// <param name="clientMods">The list of installed client mods.</param>
    /// <returns>A result object containing the unified mod list and details of paired/unpaired mods.</returns>
    public ModReconciliationResult ReconcileMods(List<Mod> serverMods, List<Mod> clientMods)
    {
        logger.LogDebug(
            "Reconciling {ServerCount} server mods with {ClientCount} client mods",
            serverMods.Count,
            clientMods.Count
        );

        // Pass 1: Exact GUID pairs first using Join and Zip for duplicates.
        var guidPairs = clientMods
            .Where(c => !string.IsNullOrWhiteSpace(c.Local.Guid))
            .GroupBy(c => c.Local.Guid, StringComparer.OrdinalIgnoreCase)
            .Join(
                serverMods
                    .Where(s => !string.IsNullOrWhiteSpace(s.Local.Guid))
                    .GroupBy(s => s.Local.Guid, StringComparer.OrdinalIgnoreCase),
                cg => cg.Key,
                sg => sg.Key,
                (cg, sg) => cg.Zip(sg, (c, s) => new { Client = c, Server = s }),
                StringComparer.OrdinalIgnoreCase
            )
            .SelectMany(pairs => pairs)
            .ToList();

        var matchedClients = guidPairs.Select(p => p.Client).ToHashSet();
        var matchedServers = guidPairs.Select(p => p.Server).ToHashSet();

        var remainingClients = clientMods.Where(c => !matchedClients.Contains(c)).ToList();
        var remainingServers = serverMods.Where(s => !matchedServers.Contains(s)).ToList();

        // Pass 2: Pair the rest by any normalized name match using ToLookup.
        var serverByName = remainingServers
            .SelectMany(s => GetMatchableNames(s).Select(name => (Name: name, Mod: s)))
            .ToLookup(x => x.Name, x => x.Mod, StringComparer.Ordinal);

        var namePairs = new List<(Mod Client, Mod Server)>();
        var usedServers = new HashSet<Mod>();

        foreach (var client in remainingClients)
        {
            var matchedServer = GetMatchableNames(client)
                .SelectMany(name => serverByName[name])
                .FirstOrDefault(s => !usedServers.Contains(s));

            if (matchedServer != null)
            {
                namePairs.Add((client, matchedServer));
                usedServers.Add(matchedServer);
            }
        }

        matchedClients.UnionWith(namePairs.Select(p => p.Client));
        matchedServers.UnionWith(namePairs.Select(p => p.Server));

        var allPairs = guidPairs.Select(p => (p.Client, p.Server)).Concat(namePairs).ToList();

        var reconciledPairs = allPairs
            .Select(p =>
            {
                var updatedServer = p.Server with
                {
                    Local = p.Server.Local with { PairedComponentPath = p.Client.Local.FilePath },
                };
                var updatedClient = p.Client with
                {
                    Local = p.Client.Local with { PairedComponentPath = p.Server.Local.FilePath },
                };

                var (selectedMod, notes) = SelectBestMod(updatedServer, updatedClient);

                var alternateGuids = new[] { updatedServer.Local.Guid, updatedClient.Local.Guid }
                    .Concat(updatedServer.Local.AlternateGuids)
                    .Concat(updatedClient.Local.AlternateGuids)
                    .Where(g =>
                        !string.IsNullOrWhiteSpace(g)
                        && !string.Equals(g, selectedMod.Local.Guid, StringComparison.OrdinalIgnoreCase)
                    )
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var fallbackSourceUrl = !string.IsNullOrWhiteSpace(selectedMod.Api.ApiSourceCodeUrl)
                    ? selectedMod.Api.ApiSourceCodeUrl
                    : (
                        !string.IsNullOrWhiteSpace(updatedServer.Api.ApiSourceCodeUrl)
                            ? updatedServer.Api.ApiSourceCodeUrl
                            : updatedClient.Api.ApiSourceCodeUrl
                    );

                selectedMod = selectedMod with
                {
                    Local = selectedMod.Local with { AlternateGuids = alternateGuids },
                    Api = selectedMod.Api with { ApiSourceCodeUrl = fallbackSourceUrl },
                };

                return new ModPair
                {
                    ServerMod = updatedServer,
                    ClientMod = updatedClient,
                    SelectedMod = selectedMod,
                    Notes = notes,
                };
            })
            .ToList();

        var unmatchedClientMods = clientMods.Where(c => !matchedClients.Contains(c)).ToList();
        var unmatchedServerMods = serverMods.Where(s => !matchedServers.Contains(s)).ToList();

        var allMods = reconciledPairs
            .Select(p => p.SelectedMod)
            .Concat(unmatchedServerMods)
            .Concat(unmatchedClientMods)
            .ToList();

        logger.LogDebug(
            "Reconciliation complete. Pairs: {PairCount}, Unmatched server: {UnmatchedServer}, Unmatched client: {UnmatchedClient}",
            reconciledPairs.Count,
            unmatchedServerMods.Count,
            unmatchedClientMods.Count
        );

        return new ModReconciliationResult
        {
            Mods = allMods,
            ReconciledPairs = reconciledPairs,
            UnmatchedServerMods = unmatchedServerMods,
            UnmatchedClientMods = unmatchedClientMods,
        };
    }

    /// <summary>
    /// Generates matchable names for a mod using normalization heuristics.
    /// Heuristics applied:
    /// - Normalizes the local name by removing common suffixes.
    /// - Extracts a fallback name from the mod GUID if available.
    /// </summary>
    private static IEnumerable<string> GetMatchableNames(Mod mod)
    {
        var normName = ModNameNormalizer.Normalize(mod.Local.LocalName, removeComponentSuffixes: true);
        if (!string.IsNullOrEmpty(normName))
        {
            yield return normName;
        }

        var guidName = ModNameNormalizer.ExtractNameFromGuid(mod.Local.Guid);
        if (!string.IsNullOrEmpty(guidName))
        {
            var normGuidName = ModNameNormalizer.Normalize(guidName, removeComponentSuffixes: true);
            if (!string.IsNullOrEmpty(normGuidName) && normGuidName != normName)
            {
                yield return normGuidName;
            }
        }
    }

    /// <summary>
    /// Selects the best mod from a server/client pair based on version and completeness.
    /// Heuristics applied:
    /// - Fall back to server mod if client mod version is invalid or equal.
    /// - Fall back to client mod if server mod version is invalid.
    /// - Pick the newer version if both are valid and differ.
    /// </summary>
    private static (Mod SelectedMod, List<string> Notes) SelectBestMod(Mod serverMod, Mod clientMod)
    {
        List<string> notes = [];

        if (!string.Equals(serverMod.Local.Guid, clientMod.Local.Guid, StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"GUID mismatch: server '{serverMod.Local.Guid}' vs client '{clientMod.Local.Guid}'");
        }

        var serverVersionResult = SemVer.TryParse(
            SemVer.NormalizeForApiQuery(serverMod.Local.LocalVersion),
            "ModReconciliation_Server"
        );
        var clientVersionResult = SemVer.TryParse(
            SemVer.NormalizeForApiQuery(clientMod.Local.LocalVersion),
            "ModReconciliation_Client"
        );

        var hasServerVer = serverVersionResult.TryPickT0(out _, out _);
        var hasClientVer = clientVersionResult.TryPickT0(out _, out _);

        if (hasClientVer && !hasServerVer)
        {
            notes.Add($"Server mod has invalid version: '{serverMod.Local.LocalVersion}'");
            return (clientMod, notes);
        }

        if (hasServerVer && !hasClientVer)
        {
            notes.Add($"Client mod has invalid version: '{clientMod.Local.LocalVersion}'");
            return (serverMod, notes);
        }

        if (hasServerVer && hasClientVer)
        {
            var cmp = SemVer.CompareVersions(clientMod.Local.LocalVersion, serverMod.Local.LocalVersion);
            if (cmp != 0)
            {
                notes.Add(
                    $"Version mismatch: server '{serverMod.Local.LocalVersion}' vs client '{clientMod.Local.LocalVersion}'"
                );
            }

            if (cmp > 0)
            {
                return (clientMod, notes);
            }

            if (cmp < 0)
            {
                return (serverMod, notes);
            }
        }

        // Versions are equal or both invalid - prefer server mod
        return (serverMod, notes);
    }
}
