using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Services;

/// <inheritdoc />
public sealed class MisplacedModAnalyzerService : IMisplacedModAnalyzerService
{
    /// <inheritdoc />
    public IReadOnlyList<string> GetExcludedFilePaths(MisplacedModReport report)
    {
        return report
            .WrongFolder.Select(mod => mod.FilePath)
            .Concat(
                report
                    .CrossInstalled.Where(directory => !directory.Ambiguous)
                    .SelectMany(directory => directory.Misplaced)
                    .Select(mod => mod.FilePath)
            )
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetExcludedDirectories(MisplacedModReport report)
    {
        return report
            .CrossInstalled.Where(directory => directory.Ambiguous)
            .Select(directory => directory.Directory)
            .ToList();
    }

    /// <inheritdoc />
    public List<Mod> ExcludeMisplacedMods(IReadOnlyList<Mod> mods, MisplacedModReport report)
    {
        var excludedFiles = new HashSet<string>(GetExcludedFilePaths(report), StringComparer.OrdinalIgnoreCase);
        var excludedDirectories = GetExcludedDirectories(report);

        return mods.Where(mod =>
                !excludedFiles.Contains(mod.Local.FilePath)
                && !excludedDirectories.Any(directory => IsWithinDirectory(mod.Local.FilePath, directory))
            )
            .ToList();
    }

    /// <inheritdoc />
    public async Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAndExcludeMisplacedAsync(
        IModScannerService modScannerService,
        string sptPath,
        MisplacedModReport? misplacedReport,
        CancellationToken cancellationToken = default
    )
    {
        var (serverMods, clientMods) = await modScannerService.ScanAllModsAsync(sptPath, cancellationToken);
        if (misplacedReport is not null && misplacedReport.Any)
        {
            serverMods = ExcludeMisplacedMods(serverMods, misplacedReport);
            clientMods = ExcludeMisplacedMods(clientMods, misplacedReport);
        }

        return (serverMods, clientMods);
    }

    private static bool IsWithinDirectory(string filePath, string directory)
    {
        var fullFile = Path.GetFullPath(filePath);
        var fullDirectory = Path.GetFullPath(directory);

        if (string.Equals(fullFile, fullDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = fullDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? fullDirectory
            : fullDirectory + Path.DirectorySeparatorChar;

        return fullFile.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
