using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Resolves download links for up-to-date and incompatible mods using Forge API version metadata.
/// </summary>
public interface IModLinkResolverService
{
    /// <summary>
    /// Resolves a download link for a mod reported as up-to-date.
    /// </summary>
    /// <param name="mod">The local mod with Forge API metadata.</param>
    /// <param name="upToDate">The up-to-date entry returned by the Forge API.</param>
    /// <returns>The resolved download link, or <see langword="null"/> if none is available.</returns>
    string? ResolveUpToDateLink(Mod mod, UpToDateMod upToDate);

    /// <summary>
    /// Resolves a download link for a mod reported as incompatible with the current SPT version.
    /// </summary>
    /// <param name="mod">The local mod with Forge API metadata.</param>
    /// <param name="incompatible">The incompatibility entry returned by the Forge API.</param>
    /// <returns>The resolved download link, or <see langword="null"/> if none is available.</returns>
    string? ResolveIncompatibleLink(Mod mod, IncompatibleMod incompatible);
}
