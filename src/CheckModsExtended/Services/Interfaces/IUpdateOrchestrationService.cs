using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using SemanticVersioning;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Orchestrates the process of checking for SPT and CheckModsExtended updates,
/// and applying user update suppressions.
/// </summary>
public interface IUpdateOrchestrationService
{
    /// <summary>
    /// Checks for available SPT updates and displays them to the user.
    /// </summary>
    /// <param name="currentVersion">The current SPT version.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task CheckForSptUpdatesAsync(Version currentVersion, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether a newer version of CheckModsExtended is available on GitHub Releases and displays the result.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task CheckForCheckModsExtendedUpdateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Flags any mod whose available update matches a stored suppression so it renders as ignored.
    /// </summary>
    /// <param name="mods">The list of mods to process.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The list of mods with matching update suppressions applied.</returns>
    Task<IReadOnlyList<Mod>> ApplyIgnoredUpdatesAsync(
        IEnumerable<Mod> mods,
        CancellationToken cancellationToken = default
    );
}
