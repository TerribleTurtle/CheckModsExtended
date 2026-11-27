using System.Collections.Generic;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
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
    /// constraint isn't satisfied or emitting a warning when a Forge constraint cannot be parsed.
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

        var installedApiVersion = SptCompatibilityEvaluator.FindInstalledApiVersion(mod);
        var constraintEval = SptCompatibilityEvaluator.EvaluateInstalledConstraint(
            mod,
            installedApiVersion,
            sptVersion
        );

        if (constraintEval.InvalidForgeConstraint is not null)
        {
            events.Add(
                $"Could not verify SPT compatibility for {mod.DisplayName}: Forge reported an invalid version constraint ({constraintEval.InvalidForgeConstraint})."
            );
            return true;
        }

        if (!constraintEval.IsCompatible)
        {
            reason = constraintEval.IncompatibilityReason!;
            var latestCompatible = SptCompatibilityEvaluator.FindLatestCompatibleApiVersion(mod, sptVersion);
            if (latestCompatible is not null)
            {
                compatibleVersion = latestCompatible.Version;
                compatibleLink = latestCompatible.Link;
            }
            return false;
        }

        // When installedApiVersion is absent and zero ApiVersions satisfy sptVersion, flag incompatible.
        if (
            installedApiVersion is null
            && mod.IsMatched
            && mod.Api.ApiVersions is { Count: > 0 }
            && SptCompatibilityEvaluator.FindLatestCompatibleApiVersion(mod, sptVersion) is null
        )
        {
            var constraint = mod.Api.ApiVersions[0].SptVersionConstraint;
            reason = !string.IsNullOrWhiteSpace(constraint)
                ? $"Version {mod.Local.LocalVersion} requires SPT {constraint}"
                : $"No version compatible with SPT {sptVersion}";
            return false;
        }

        return true;
    }
}
