using System.Collections.Generic;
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
}
