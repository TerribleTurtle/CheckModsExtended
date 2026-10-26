using System;
using System.Collections.Generic;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using SemanticVersioning;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Services;

/// <inheritdoc />
public sealed class CompatibilityValidationService : ICompatibilityValidationService
{
    /// <inheritdoc />
    public (IReadOnlyList<Mod> UpdatedMods, IReadOnlyList<string> ValidationEvents) CheckModVersionCompatibility(
        IEnumerable<Mod> mods,
        Version sptVersion
    )
    {
        var updatedMods = new List<Mod>();
        var events = new List<string>();
        foreach (var mod in mods)
        {
            var updatedMod = mod;
            var isCompatible = IsCompatibleWithSpt(
                updatedMod,
                sptVersion,
                events,
                out var reason,
                out var compatibleVersion,
                out var compatibleLink
            );
            if (!isCompatible)
            {
                updatedMod = updatedMod.WithLocalSptIncompatible(reason, compatibleVersion, compatibleLink);
            }
            updatedMods.Add(updatedMod);
        }
        return (updatedMods, events);
    }

    /// <summary>
    /// Evaluates a single matched mod's installed version against the installed SPT version, flagging it when the
    /// constraint can't be parsed or isn't satisfied.
    /// </summary>
    private static bool IsCompatibleWithSpt(
        Mod mod,
        Version sptVersion,
        List<string> events,
        out string reason,
        out string? compatibleVersion,
        out string? compatibleLink
    )
    {
        reason = string.Empty;
        compatibleVersion = null;
        compatibleLink = null;

        if (mod.Update.UpdateSuppressed)
        {
            return true;
        }

        // Find the version that matches the installed local version.
        var installedApiVersion =
            mod.IsMatched && mod.Api.ApiVersions is { Count: > 0 }
                ? mod.Api.ApiVersions.FirstOrDefault(v =>
                    SemVer.AreVersionsEquivalent(v.Version, mod.Local.LocalVersion)
                )
                : null;

        if (installedApiVersion != null)
        {
            if (string.IsNullOrWhiteSpace(installedApiVersion.SptVersionConstraint))
            {
                return true;
            }

            if (!SemanticVersioning.Range.TryParse(installedApiVersion.SptVersionConstraint, out var range))
            {
                // The constraint from Forge can't be parsed; surface a warning.
                events.Add(
                    $"Could not verify SPT compatibility for {mod.DisplayName}: Forge reported an invalid version constraint ({installedApiVersion.SptVersionConstraint})."
                );
                return true;
            }

            if (SatisfiesRange(sptVersion, range))
            {
                // The installed version is compatible - no issue
                return true;
            }

            // The installed version is NOT compatible with the installed SPT version
            reason = $"Version {mod.Local.LocalVersion} requires SPT {installedApiVersion.SptVersionConstraint}";
            ResolveCompatibleVersion(mod, sptVersion, out compatibleVersion, out compatibleLink);
            return false;
        }

        // When installedApiVersion == null (or !mod.IsMatched):
        // Fall back to checking mod.Local.LocalSptVersion (from package.json) if non-empty
        if (!string.IsNullOrWhiteSpace(mod.Local.LocalSptVersion))
        {
            if (SemanticVersioning.Range.TryParse(mod.Local.LocalSptVersion, out var localRange))
            {
                if (!SemVer.SatisfiesRange(localRange, sptVersion))
                {
                    reason = $"Version {mod.Local.LocalVersion} requires SPT {mod.Local.LocalSptVersion}";
                    ResolveCompatibleVersion(mod, sptVersion, out compatibleVersion, out compatibleLink);
                    return false;
                }
            }
        }

        // When mod.IsMatched and mod.Api.ApiVersions is { Count: > 0 } and installedApiVersion == null
        // and zero ApiVersions satisfy sptVersion, flags incompatible
        if (mod.IsMatched && mod.Api.ApiVersions is { Count: > 0 })
        {
            var hasAnyCompatible = mod.Api.ApiVersions.Any(v => SatisfiesRange(sptVersion, v.SptVersionConstraint));
            if (!hasAnyCompatible)
            {
                reason = $"Version {mod.Local.LocalVersion} requires SPT {mod.Api.ApiVersions[0].SptVersionConstraint}";
                return false;
            }
        }

        return true;
    }

    private static void ResolveCompatibleVersion(
        Mod mod,
        Version sptVersion,
        out string? compatibleVersion,
        out string? compatibleLink
    )
    {
        compatibleVersion = null;
        compatibleLink = null;

        if (mod.IsMatched && mod.Api.ApiVersions is { Count: > 0 })
        {
            var latestCompatible = mod
                .Api.ApiVersions.Where(v => SatisfiesRange(sptVersion, v.SptVersionConstraint))
                .OrderByDescending(v => v.Version.ParseOrDefault())
                .FirstOrDefault();

            if (latestCompatible != null)
            {
                compatibleVersion = latestCompatible.Version;
                compatibleLink = latestCompatible.Link;
            }
        }
    }

    private static bool SatisfiesRange(Version sptVersion, string? constraint)
    {
        return SemVer.SatisfiesRange(constraint, sptVersion);
    }

    private static bool SatisfiesRange(Version sptVersion, Range range)
    {
        return SemVer.SatisfiesRange(range, sptVersion);
    }
}
