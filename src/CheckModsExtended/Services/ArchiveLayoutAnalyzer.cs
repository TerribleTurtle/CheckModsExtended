using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OneOf;

namespace CheckModsExtended.Services;

/// <summary>
/// Analyzes extracted archive contents in a staging directory and generates an execution plan for deployment.
/// </summary>
public sealed class ArchiveLayoutAnalyzer(ILogger<ArchiveLayoutAnalyzer>? logger = null) : IArchiveLayoutAnalyzer
{
    private readonly ILogger<ArchiveLayoutAnalyzer> _logger = logger ?? NullLogger<ArchiveLayoutAnalyzer>.Instance;

    /// <inheritdoc />
    public OneOf<ModUpdatePlan, AmbiguousArchiveLayout, CorruptArchive> AnalyzeStagingDirectory(
        Mod mod,
        string sptPath,
        string stagingDirectory,
        string componentFilter = "all"
    )
    {
        if (!Directory.Exists(stagingDirectory))
        {
            return new AmbiguousArchiveLayout(mod.DisplayName, "Staging directory does not exist.");
        }

        var effectiveDir = UnwrapSingleWrapperFolders(stagingDirectory);

        var allStagedFiles = Directory.GetFiles(effectiveDir, "*", SearchOption.AllDirectories);
        if (allStagedFiles.Length == 0)
        {
            return new AmbiguousArchiveLayout(mod.DisplayName, "Archive contains no files.");
        }

        var clientRoot = ResolveClientRoot(sptPath);
        var isSptSubfolder = Path.GetFileName(
                sptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            )
            .Equals("SPT", StringComparison.OrdinalIgnoreCase);

        var rawActions = new List<PlannedFileAction>();

        // Layout (a): Root-relative (BepInEx/..., user/mods/..., or SPT/...)
        bool hasBepInEx = Directory.Exists(Path.Combine(effectiveDir, "BepInEx"));
        bool hasUser = Directory.Exists(Path.Combine(effectiveDir, "user"));
        bool hasSpt =
            Directory.Exists(Path.Combine(effectiveDir, "SPT"))
            && (
                Directory.Exists(Path.Combine(effectiveDir, "SPT", "user"))
                || Directory.Exists(Path.Combine(effectiveDir, "SPT", "BepInEx"))
            );

        if (hasBepInEx || hasUser || hasSpt)
        {
            foreach (var stagedFile in allStagedFiles)
            {
                var relToEffective = Path.GetRelativePath(effectiveDir, stagedFile);
                var normalizedRel = relToEffective.Replace('\\', '/');

                if (normalizedRel.StartsWith("SPT/", StringComparison.OrdinalIgnoreCase))
                {
                    if (isSptSubfolder || !Directory.Exists(Path.Combine(sptPath, "SPT")))
                    {
                        normalizedRel = normalizedRel.Substring(4);
                    }
                }

                bool isServerComponent;
                string targetAbsolutePath;

                if (normalizedRel.StartsWith("user/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = true;
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(sptPath, normalizedRel.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else if (normalizedRel.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = false;
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(clientRoot, normalizedRel.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else
                {
                    isServerComponent = mod.Local.IsServerMod;
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(sptPath, normalizedRel.Replace('/', Path.DirectorySeparatorChar))
                    );
                }

                var sourceRel = Path.GetRelativePath(stagingDirectory, stagedFile);
                var isConfig = IsConfigFile(targetAbsolutePath);
                var willWriteDotNew = isConfig && File.Exists(targetAbsolutePath);

                rawActions.Add(
                    new PlannedFileAction(sourceRel, targetAbsolutePath, isServerComponent, isConfig, willWriteDotNew)
                );
            }
        }
        else if (IsDirectServerModLayout(effectiveDir, mod, allStagedFiles))
        {
            // Layout (b): Direct server mod folder
            var targetServerModDir = ResolveServerModDirectory(mod, sptPath, effectiveDir, stagingDirectory);

            foreach (var stagedFile in allStagedFiles)
            {
                var relToEffective = Path.GetRelativePath(effectiveDir, stagedFile);
                var targetAbsolutePath = Path.GetFullPath(Path.Combine(targetServerModDir, relToEffective));
                var sourceRel = Path.GetRelativePath(stagingDirectory, stagedFile);
                var isConfig = IsConfigFile(targetAbsolutePath);
                var willWriteDotNew = isConfig && File.Exists(targetAbsolutePath);

                rawActions.Add(new PlannedFileAction(sourceRel, targetAbsolutePath, true, isConfig, willWriteDotNew));
            }
        }
        else if (IsDirectClientPluginLayout(mod, allStagedFiles))
        {
            // Layout (c): Direct client plugin
            var targetPluginDir = ResolveClientPluginDirectory(mod, clientRoot);

            foreach (var stagedFile in allStagedFiles)
            {
                var relToEffective = Path.GetRelativePath(effectiveDir, stagedFile);
                var targetAbsolutePath = Path.GetFullPath(Path.Combine(targetPluginDir, relToEffective));
                var sourceRel = Path.GetRelativePath(stagingDirectory, stagedFile);
                var isConfig = IsConfigFile(targetAbsolutePath);
                var willWriteDotNew = isConfig && File.Exists(targetAbsolutePath);

                rawActions.Add(new PlannedFileAction(sourceRel, targetAbsolutePath, false, isConfig, willWriteDotNew));
            }
        }
        else
        {
            // Layout (d): Unrecognizable layout
            return new AmbiguousArchiveLayout(
                mod.DisplayName,
                "Archive layout does not match any recognized SPT mod structure."
            );
        }

        // Verify Zip-Slip
        var sptFullPath =
            Path.GetFullPath(sptPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var clientFullPath =
            Path.GetFullPath(clientRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        foreach (var action in rawActions)
        {
            if (action.SourceRelativePath.Contains(".."))
            {
                return new CorruptArchive(
                    stagingDirectory,
                    $"Archive contains file with Zip-Slip path traversal: {action.SourceRelativePath}"
                );
            }

            var targetFull = Path.GetFullPath(action.TargetAbsolutePath);
            bool underSpt = targetFull.StartsWith(sptFullPath, StringComparison.OrdinalIgnoreCase);
            bool underClient = targetFull.StartsWith(clientFullPath, StringComparison.OrdinalIgnoreCase);

            if (!underSpt && !underClient)
            {
                return new CorruptArchive(
                    stagingDirectory,
                    $"Archive contains file with Zip-Slip path traversal: {action.SourceRelativePath} -> {action.TargetAbsolutePath}"
                );
            }
        }

        // Apply componentFilter
        var filteredActions = rawActions
            .Where(action =>
            {
                if (string.Equals(componentFilter, "server", StringComparison.OrdinalIgnoreCase))
                {
                    return action.IsServerComponent;
                }

                if (string.Equals(componentFilter, "client", StringComparison.OrdinalIgnoreCase))
                {
                    return !action.IsServerComponent;
                }

                return true;
            })
            .ToList();

        // Populate TargetDirectoriesToClean
        var targetDirectoriesToClean = ResolveTargetDirectoriesToClean(
            filteredActions,
            mod,
            sptPath,
            clientRoot,
            componentFilter
        );

        return new ModUpdatePlan(mod, sptPath, filteredActions, targetDirectoriesToClean);
    }

    private static string UnwrapSingleWrapperFolders(string stagingDirectory)
    {
        var effectiveDir = stagingDirectory;

        while (true)
        {
            var files = Directory.GetFiles(effectiveDir);
            var dirs = Directory.GetDirectories(effectiveDir);

            if (files.Length > 0)
            {
                break;
            }

            if (dirs.Length == 1)
            {
                var dirName = Path.GetFileName(dirs[0]);
                if (
                    dirName.Equals("BepInEx", StringComparison.OrdinalIgnoreCase)
                    || dirName.Equals("user", StringComparison.OrdinalIgnoreCase)
                    || dirName.Equals("SPT", StringComparison.OrdinalIgnoreCase)
                )
                {
                    break;
                }

                effectiveDir = dirs[0];
            }
            else
            {
                break;
            }
        }

        return effectiveDir;
    }

    private static string ResolveClientRoot(string sptPath)
    {
        var sptFolderName = Path.GetFileName(
            sptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        );

        if (sptFolderName.Equals("SPT", StringComparison.OrdinalIgnoreCase))
        {
            var parentDir = Path.GetDirectoryName(
                sptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            );

            if (parentDir != null && Directory.Exists(Path.Combine(parentDir, "BepInEx")))
            {
                return parentDir;
            }
        }

        return sptPath;
    }

    private static bool IsDirectServerModLayout(string effectiveDir, Mod mod, string[] allStagedFiles)
    {
        if (File.Exists(Path.Combine(effectiveDir, "package.json")))
        {
            return true;
        }

        if (mod.Local.IsServerMod)
        {
            bool hasPackage = allStagedFiles.Any(f =>
                Path.GetFileName(f).Equals("package.json", StringComparison.OrdinalIgnoreCase)
            );
            bool hasDll = allStagedFiles.Any(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
            return hasPackage || hasDll;
        }

        return false;
    }

    private static bool IsDirectClientPluginLayout(Mod mod, string[] allStagedFiles)
    {
        if (mod.Local.IsServerMod)
        {
            return false;
        }

        return allStagedFiles.Any(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveServerModDirectory(
        Mod mod,
        string sptPath,
        string effectiveDir,
        string stagingDirectory
    )
    {
        if (!string.IsNullOrWhiteSpace(mod.Local.FilePath))
        {
            var fp = Path.IsPathRooted(mod.Local.FilePath)
                ? Path.GetFullPath(mod.Local.FilePath)
                : Path.GetFullPath(Path.Combine(sptPath, mod.Local.FilePath));
            var dir = Path.GetDirectoryName(fp);
            if (!string.IsNullOrEmpty(dir) && IsServerModsSubdirectory(dir, sptPath))
            {
                return dir;
            }
        }

        if (!string.IsNullOrWhiteSpace(mod.Local.PairedComponentPath))
        {
            var pcp = Path.IsPathRooted(mod.Local.PairedComponentPath)
                ? Path.GetFullPath(mod.Local.PairedComponentPath)
                : Path.GetFullPath(Path.Combine(sptPath, mod.Local.PairedComponentPath));
            var dir = Path.GetDirectoryName(pcp);
            if (!string.IsNullOrEmpty(dir) && IsServerModsSubdirectory(dir, sptPath))
            {
                return dir;
            }
        }

        string folderName = "Mod";
        if (!string.IsNullOrWhiteSpace(mod.Local.LocalName))
        {
            folderName = SanitizeFolderName(mod.Local.LocalName);
        }
        else if (!string.IsNullOrWhiteSpace(mod.DisplayName))
        {
            folderName = SanitizeFolderName(mod.DisplayName);
        }
        else if (!string.Equals(effectiveDir, stagingDirectory, StringComparison.OrdinalIgnoreCase))
        {
            folderName = SanitizeFolderName(Path.GetFileName(effectiveDir));
        }

        return Path.Combine(sptPath, "user", "mods", folderName);
    }

    private static string ResolveClientPluginDirectory(Mod mod, string clientRoot)
    {
        if (!string.IsNullOrWhiteSpace(mod.Local.FilePath))
        {
            var fp = Path.IsPathRooted(mod.Local.FilePath)
                ? Path.GetFullPath(mod.Local.FilePath)
                : Path.GetFullPath(Path.Combine(clientRoot, mod.Local.FilePath));
            var dir = Path.GetDirectoryName(fp);
            if (!string.IsNullOrEmpty(dir) && IsBepInExSubdirectory(dir, clientRoot))
            {
                return dir;
            }
        }

        if (!string.IsNullOrWhiteSpace(mod.Local.PairedComponentPath))
        {
            var pcp = Path.IsPathRooted(mod.Local.PairedComponentPath)
                ? Path.GetFullPath(mod.Local.PairedComponentPath)
                : Path.GetFullPath(Path.Combine(clientRoot, mod.Local.PairedComponentPath));
            var dir = Path.GetDirectoryName(pcp);
            if (!string.IsNullOrEmpty(dir) && IsBepInExSubdirectory(dir, clientRoot))
            {
                return dir;
            }
        }

        return Path.Combine(clientRoot, "BepInEx", "plugins");
    }

    private static bool IsBepInExSubdirectory(string dir, string clientRoot)
    {
        var bepInExRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullDir =
            Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return fullDir.StartsWith(bepInExRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsServerModsSubdirectory(string dir, string sptPath)
    {
        var serverModsRoot =
            Path.GetFullPath(Path.Combine(sptPath, "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullDir =
            Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return fullDir.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<string> ResolveTargetDirectoriesToClean(
        List<PlannedFileAction> actions,
        Mod mod,
        string sptPath,
        string clientRoot,
        string componentFilter
    )
    {
        var cleanDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var serverModsRoot =
            Path.GetFullPath(Path.Combine(sptPath, "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var pluginsRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "plugins"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        bool allowServer = !string.Equals(componentFilter, "client", StringComparison.OrdinalIgnoreCase);
        bool allowClient = !string.Equals(componentFilter, "server", StringComparison.OrdinalIgnoreCase);

        foreach (var action in actions)
        {
            var targetFull = Path.GetFullPath(action.TargetAbsolutePath);

            if (
                allowServer
                && action.IsServerComponent
                && targetFull.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase)
            )
            {
                var rel = targetFull.Substring(serverModsRoot.Length);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    cleanDirs.Add(Path.Combine(sptPath, "user", "mods", segments[0]));
                }
            }

            if (
                allowClient
                && !action.IsServerComponent
                && targetFull.StartsWith(pluginsRoot, StringComparison.OrdinalIgnoreCase)
            )
            {
                var rel = targetFull.Substring(pluginsRoot.Length);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length > 1 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    cleanDirs.Add(Path.Combine(clientRoot, "BepInEx", "plugins", segments[0]));
                }
            }
        }

        if (allowServer)
        {
            var serverPaths = new[] { mod.Local.FilePath, mod.Local.PairedComponentPath };
            foreach (var path in serverPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var fp = Path.IsPathRooted(path)
                    ? Path.GetFullPath(path)
                    : Path.GetFullPath(Path.Combine(sptPath, path));
                if (fp.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fp.Substring(serverModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "user", "mods", segments[0]));
                    }
                }
            }
        }

        if (allowClient)
        {
            var clientPaths = new[] { mod.Local.FilePath, mod.Local.PairedComponentPath };
            foreach (var path in clientPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var fp = Path.IsPathRooted(path)
                    ? Path.GetFullPath(path)
                    : Path.GetFullPath(Path.Combine(clientRoot, path));
                if (fp.StartsWith(pluginsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fp.Substring(pluginsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 1 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(clientRoot, "BepInEx", "plugins", segments[0]));
                    }
                }
            }
        }

        return cleanDirs.ToList();
    }

    /// <summary>
    /// Determines whether a given file path corresponds to a user configuration file.
    /// </summary>
    /// <param name="relativeOrAbsolutePath">The relative or absolute file path to check.</param>
    /// <returns>True if the file is classified as a configuration file; otherwise, false.</returns>
    public static bool IsConfigFile(string relativeOrAbsolutePath)
    {
        var fileName = Path.GetFileName(relativeOrAbsolutePath);
        if (fileName.Equals("package.json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var normalized = relativeOrAbsolutePath.Replace('\\', '/');

        if (normalized.Contains("BepInEx/config/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (
            normalized.Contains("/config/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/configs/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("config/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        var ext = Path.GetExtension(relativeOrAbsolutePath);
        if (
            ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ini", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        if (
            (
                fileName.Contains("config", StringComparison.OrdinalIgnoreCase)
                || fileName.Contains("settings", StringComparison.OrdinalIgnoreCase)
            )
            && (
                fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".json5", StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            return true;
        }

        return false;
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars).Trim();
    }
}
