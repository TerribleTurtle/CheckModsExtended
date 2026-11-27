using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Utils;
using SemanticVersioning;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Services.Utils;

/// <summary>
/// Shared SPT SemVer constraint evaluation helpers used by both <see cref="ModEnrichmentService"/>
/// and <see cref="CompatibilityValidationService"/>.
/// </summary>
public static class SptCompatibilityEvaluator
{
    /// <summary>
    /// Finds the Forge API version entry matching the locally installed version of <paramref name="mod"/>.
    /// </summary>
    /// <param name="mod">The mod to inspect.</param>
    /// <returns>The matching <see cref="ModVersion"/>, or <see langword="null"/> if unmatched or absent.</returns>
    public static ModVersion? FindInstalledApiVersion(Mod mod)
    {
        if (!mod.IsMatched || mod.Api.ApiVersions is not { Count: > 0 })
        {
            return null;
        }

        return mod.Api.ApiVersions.FirstOrDefault(v => SemVer.AreVersionsEquivalent(v.Version, mod.Local.LocalVersion));
    }

    /// <summary>
    /// Finds the highest Forge API version of <paramref name="mod"/> whose SPT constraint satisfies <paramref name="sptVersion"/>.
    /// </summary>
    /// <param name="mod">The mod to inspect.</param>
    /// <param name="sptVersion">The installed SPT version.</param>
    /// <returns>The latest compatible <see cref="ModVersion"/>, or <see langword="null"/> if none satisfy <paramref name="sptVersion"/>.</returns>
    public static ModVersion? FindLatestCompatibleApiVersion(Mod mod, Version sptVersion)
    {
        if (!mod.IsMatched || mod.Api.ApiVersions is not { Count: > 0 })
        {
            return null;
        }

        return mod
            .Api.ApiVersions.Where(v => SemVer.SatisfiesRange(v.SptVersionConstraint, sptVersion))
            .OrderByDescending(v => v.Version.ParseOrDefault())
            .FirstOrDefault();
    }

    /// <summary>
    /// Evaluates whether the installed version of <paramref name="mod"/> satisfies <paramref name="sptVersion"/>
    /// using the matched Forge version's constraint first and falling back to <see cref="LocalModIdentity.LocalSptVersion"/>.
    /// Unparseable Forge constraints are returned via <c>InvalidForgeConstraint</c> without marking the mod incompatible.
    /// </summary>
    /// <param name="mod">The mod being evaluated.</param>
    /// <param name="installedApiVersion">The Forge API version matching the installed version, if any.</param>
    /// <param name="sptVersion">The installed SPT version.</param>
    /// <returns>
    /// A tuple indicating whether the installed constraint is satisfied (<c>IsCompatible</c>),
    /// an incompatibility reason when <c>IsCompatible</c> is <see langword="false"/>, and
    /// any unparseable Forge constraint string when Forge reported invalid SemVer syntax.
    /// </returns>
    public static (
        bool IsCompatible,
        string? IncompatibilityReason,
        string? InvalidForgeConstraint
    ) EvaluateInstalledConstraint(Mod mod, ModVersion? installedApiVersion, Version sptVersion)
    {
        if (installedApiVersion is not null)
        {
            if (string.IsNullOrWhiteSpace(installedApiVersion.SptVersionConstraint))
            {
                return (true, null, null);
            }

            if (!SemanticVersioning.Range.TryParse(installedApiVersion.SptVersionConstraint, out var range))
            {
                return (true, null, installedApiVersion.SptVersionConstraint);
            }

            if (SemVer.SatisfiesRange(range, sptVersion))
            {
                return (true, null, null);
            }

            return (
                false,
                $"Version {mod.Local.LocalVersion} requires SPT {installedApiVersion.SptVersionConstraint}",
                null
            );
        }

        if (!string.IsNullOrWhiteSpace(mod.Local.LocalSptVersion))
        {
            if (
                SemanticVersioning.Range.TryParse(mod.Local.LocalSptVersion, out var localRange)
                && !SemVer.SatisfiesRange(localRange, sptVersion)
            )
            {
                return (false, $"Version {mod.Local.LocalVersion} requires SPT {mod.Local.LocalSptVersion}", null);
            }
        }

        return (true, null, null);
    }
}
