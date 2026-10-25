using CheckModsExtended.Models;
using OneOf;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Analyzes extracted archive contents in a staging directory and generates an execution plan for deployment.
/// </summary>
public interface IArchiveLayoutAnalyzer
{
    /// <summary>
    /// Analyzes the staging directory layout, normalizes paths for the target SPT installation,
    /// applies component filtering, and identifies configuration files.
    /// </summary>
    /// <param name="mod">The mod being updated.</param>
    /// <param name="sptPath">The root directory of the SPT installation.</param>
    /// <param name="stagingDirectory">The directory containing the extracted archive contents.</param>
    /// <param name="componentFilter">Filter specifying which components to keep: "all", "server", or "client".</param>
    /// <returns>
    /// A <see cref="OneOf{T0, T1, T2}"/> containing:
    /// <list type="bullet">
    ///   <item><see cref="ModUpdatePlan"/> on successful layout resolution.</item>
    ///   <item><see cref="AmbiguousArchiveLayout"/> if the archive structure is empty or unrecognizable.</item>
    ///   <item><see cref="CorruptArchive"/> if Zip-Slip path traversal is detected.</item>
    /// </list>
    /// </returns>
    OneOf<ModUpdatePlan, AmbiguousArchiveLayout, CorruptArchive> AnalyzeStagingDirectory(
        Mod mod,
        string sptPath,
        string stagingDirectory,
        string componentFilter = "all"
    );
}
