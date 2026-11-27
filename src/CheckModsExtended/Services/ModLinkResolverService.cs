using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Services;

/// <summary>
/// Default <see cref="IModLinkResolverService"/> resolving download links from Forge API mod version records.
/// </summary>
public sealed class ModLinkResolverService : IModLinkResolverService
{
    /// <inheritdoc />
    public string? ResolveUpToDateLink(Mod mod, UpToDateMod upToDate)
    {
        return mod.Api.ApiVersions?.FirstOrDefault(v => SemVer.AreVersionsEquivalent(v.Version, upToDate.Version))?.Link
            ?? (mod.Api.ApiVersions?.Count > 0 ? mod.Api.ApiVersions[0].Link : null);
    }

    /// <inheritdoc />
    public string? ResolveIncompatibleLink(Mod mod, IncompatibleMod incompatible)
    {
        if (!string.IsNullOrWhiteSpace(incompatible.LatestCompatibleVersion?.Link))
        {
            return incompatible.LatestCompatibleVersion.Link;
        }

        var compatibleVersion = incompatible.LatestCompatibleVersion?.Version;
        if (!string.IsNullOrWhiteSpace(compatibleVersion))
        {
            return mod
                .Api.ApiVersions?.FirstOrDefault(v => SemVer.AreVersionsEquivalent(v.Version, compatibleVersion))
                ?.Link;
        }

        return null;
    }
}
