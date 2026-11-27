using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Analyzes a <see cref="MisplacedModReport"/> to determine which files and directories should be excluded from scans.
/// </summary>
public interface IMisplacedModAnalyzerService
{
    /// <summary>
    /// Gets the file paths that should be excluded from mod scanning.
    /// </summary>
    /// <param name="report">The misplaced mod report.</param>
    /// <returns>A read-only list of excluded file paths.</returns>
    IReadOnlyList<string> GetExcludedFilePaths(MisplacedModReport report);

    /// <summary>
    /// Gets the directories that should be excluded from mod scanning.
    /// </summary>
    /// <param name="report">The misplaced mod report.</param>
    /// <returns>A read-only list of excluded directory paths.</returns>
    IReadOnlyList<string> GetExcludedDirectories(MisplacedModReport report);

    /// <summary>
    /// Filters out mods that reside in excluded files or directories according to the report.
    /// </summary>
    /// <param name="mods">The mods to filter.</param>
    /// <param name="report">The misplaced mod report.</param>
    /// <returns>A filtered list of mods with misplaced entries removed.</returns>
    List<Mod> ExcludeMisplacedMods(IReadOnlyList<Mod> mods, MisplacedModReport report);

    /// <summary>
    /// Scans all server and client mods in <paramref name="sptPath"/> and excludes entries reported as misplaced.
    /// </summary>
    /// <param name="modScannerService">The scanner service used to discover installed mods.</param>
    /// <param name="sptPath">The root path of the SPT installation.</param>
    /// <param name="misplacedReport">The misplaced mod report, or <see langword="null"/> if none was generated.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The filtered server and client mod lists.</returns>
    Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAndExcludeMisplacedAsync(
        IModScannerService modScannerService,
        string sptPath,
        MisplacedModReport? misplacedReport,
        CancellationToken cancellationToken = default
    );
}
