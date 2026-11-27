using System;
using System.Collections.Generic;
using System.Linq;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Utils;

/// <summary>
/// Shared filtering and deterministic target deduplication helpers for CLI commands and Web endpoints.
/// </summary>
public static class ModTargetSelector
{
    /// <summary>
    /// Filters candidate mods by a single user query matching Forge API ID, GUID, alternate GUID, or exact name
    /// first, falling back to case-insensitive substring matching on display/local names when no exact match exists.
    /// </summary>
    /// <param name="candidates">The candidate mods to filter.</param>
    /// <param name="filter">The user-supplied filter query, or <see langword="null"/>/whitespace to return all candidates.</param>
    /// <returns>The matching mods in original order.</returns>
    public static List<Mod> FilterByQuery(IEnumerable<Mod> candidates, string? filter)
    {
        var candidateList = candidates as List<Mod> ?? candidates.ToList();
        if (string.IsNullOrWhiteSpace(filter))
        {
            return candidateList;
        }

        var trimmed = filter.Trim();
        var isId = int.TryParse(trimmed, out var filterId);

        var exactMatches = candidateList
            .Where(mod =>
                (isId && mod.Api.ApiModId == filterId)
                || (
                    !string.IsNullOrWhiteSpace(mod.Local.Guid)
                    && string.Equals(mod.Local.Guid, trimmed, StringComparison.OrdinalIgnoreCase)
                )
                || mod.Local.AlternateGuids.Any(g => string.Equals(g, trimmed, StringComparison.OrdinalIgnoreCase))
                || string.Equals(mod.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(mod.Local.LocalName, trimmed, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();

        if (exactMatches.Count > 0)
        {
            return exactMatches;
        }

        return candidateList
            .Where(mod =>
                mod.DisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || mod.Local.LocalName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
    }

    /// <summary>
    /// Filters candidate mods by optional lists of Forge API IDs and/or exact mod names.
    /// Returns all candidates when both collections are empty or <see langword="null"/>.
    /// </summary>
    /// <param name="candidates">The candidate mods to filter.</param>
    /// <param name="modIds">Optional Forge API mod IDs to match.</param>
    /// <param name="modNames">Optional display or local mod names to match case-insensitively.</param>
    /// <returns>The matching mods in original order.</returns>
    public static List<Mod> FilterByIdsOrNames(
        IEnumerable<Mod> candidates,
        IReadOnlyCollection<int>? modIds,
        IReadOnlyCollection<string>? modNames
    )
    {
        var hasIdFilter = modIds is { Count: > 0 };
        var hasNameFilter = modNames is { Count: > 0 };
        if (!hasIdFilter && !hasNameFilter)
        {
            return candidates as List<Mod> ?? candidates.ToList();
        }

        return candidates
            .Where(mod =>
            {
                var idMatch = hasIdFilter && mod.Api.ApiModId.HasValue && modIds!.Contains(mod.Api.ApiModId.Value);
                var nameMatch =
                    hasNameFilter
                    && modNames!.Any(name =>
                        string.Equals(name, mod.DisplayName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, mod.Local.LocalName, StringComparison.OrdinalIgnoreCase)
                    );
                return idMatch || nameMatch;
            })
            .ToList();
    }

    /// <summary>
    /// Deduplicates mods using a deterministic structural identity derived from <c>(ApiModId, LocalGuid, NormalizedFilePath)</c>.
    /// </summary>
    /// <param name="mods">The mods to deduplicate.</param>
    /// <param name="collapseSharedApiModId">
    /// When <see langword="true"/>, multiple entries sharing the same non-null <see cref="ForgeApiMetadata.ApiModId"/>
    /// collapse to the first entry (suitable for update installs). When <see langword="false"/>, distinct local
    /// installations with different GUIDs or file paths are preserved.
    /// </param>
    /// <returns>The deduplicated list of mods in first-seen order.</returns>
    public static List<Mod> Deduplicate(IEnumerable<Mod> mods, bool collapseSharedApiModId = true)
    {
        var seenKeys = new HashSet<(int? ApiModId, string LocalGuid, string NormalizedFilePath)>();
        var result = new List<Mod>();

        foreach (var mod in mods)
        {
            var key = BuildKey(mod, collapseSharedApiModId);
            if (seenKeys.Add(key))
            {
                result.Add(mod);
            }
        }

        return result;
    }

    private static (int? ApiModId, string LocalGuid, string NormalizedFilePath) BuildKey(
        Mod mod,
        bool collapseSharedApiModId
    )
    {
        if (collapseSharedApiModId && mod.Api.ApiModId.HasValue)
        {
            return (mod.Api.ApiModId.Value, string.Empty, string.Empty);
        }

        var normalizedGuid = (mod.Local.Guid ?? string.Empty).Trim().ToLowerInvariant();
        var normalizedPath = NormalizeFilePath(mod.Local.FilePath);
        return (mod.Api.ApiModId, normalizedGuid, normalizedPath);
    }

    private static string NormalizeFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return string.Empty;
        }

        return filePath.Trim().Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
    }
}
