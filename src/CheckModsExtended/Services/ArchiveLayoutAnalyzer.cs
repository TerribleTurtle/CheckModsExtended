using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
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

        sptPath = ModPathUtils.TrimTrailingSeparators(sptPath);
        var clientRoot = ResolveClientRoot(sptPath);
        var isSptSubfolder = IsSptServerSubfolderName(
            Path.GetFileName(sptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        );

        var rawActions = new List<PlannedFileAction>();

        // Layout (a): Root-relative (BepInEx/..., user/mods/..., or SPT/...)
        bool hasBepInEx = HasSubdirectoryIgnoreCase(effectiveDir, "BepInEx");
        bool hasUser = HasSubdirectoryIgnoreCase(effectiveDir, "user");
        bool hasSpt = HasSptWrapperDirectory(effectiveDir);

        if (hasBepInEx || hasUser || hasSpt)
        {
            foreach (var stagedFile in allStagedFiles)
            {
                var relToEffective = Path.GetRelativePath(effectiveDir, stagedFile);
                var normalizedRel = relToEffective.Replace('\\', '/');

                if (normalizedRel.StartsWith("SPT/", StringComparison.OrdinalIgnoreCase))
                {
                    if (isSptSubfolder || !HasSubdirectoryIgnoreCase(sptPath, "SPT"))
                    {
                        normalizedRel = normalizedRel.Substring("SPT/".Length);
                    }
                }
                else if (normalizedRel.StartsWith("SPT_Runtime/", StringComparison.OrdinalIgnoreCase))
                {
                    if (isSptSubfolder || !HasSubdirectoryIgnoreCase(sptPath, "SPT_Runtime"))
                    {
                        normalizedRel = normalizedRel.Substring("SPT_Runtime/".Length);
                    }
                }

                bool isServerComponent;
                string targetAbsolutePath;

                if (normalizedRel.StartsWith("user/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = true;
                    var canonicalUserRel = CanonicalizeUserRelativePath(normalizedRel);
                    var serverSubPath = ResolveServerModsSubPath(sptPath);
                    string targetRel;
                    if (serverSubPath.StartsWith("SPT_Runtime", StringComparison.OrdinalIgnoreCase))
                    {
                        if (canonicalUserRel.StartsWith("user/mods/", StringComparison.OrdinalIgnoreCase))
                        {
                            targetRel = Path.Combine(
                                serverSubPath,
                                canonicalUserRel
                                    .Substring("user/mods/".Length)
                                    .Replace('/', Path.DirectorySeparatorChar)
                            );
                        }
                        else if (canonicalUserRel.Equals("user/mods", StringComparison.OrdinalIgnoreCase))
                        {
                            targetRel = serverSubPath;
                        }
                        else
                        {
                            targetRel = Path.Combine(
                                "SPT_Runtime",
                                canonicalUserRel.Replace('/', Path.DirectorySeparatorChar)
                            );
                        }
                    }
                    else
                    {
                        targetRel = canonicalUserRel.Replace('/', Path.DirectorySeparatorChar);
                    }

                    targetAbsolutePath = Path.GetFullPath(Path.Combine(sptPath, targetRel));
                }
                else if (normalizedRel.StartsWith("SPT/user/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = true;
                    var suffix = CanonicalizeUserRelativePath(normalizedRel.Substring("SPT/".Length));
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(sptPath, "SPT", suffix.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else if (normalizedRel.StartsWith("SPT/BepInEx/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = false;
                    var canonicalBep = CanonicalizeBepInExRelativePath(normalizedRel.Substring("SPT/".Length));
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(clientRoot, canonicalBep.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else if (normalizedRel.StartsWith("SPT_Runtime/user/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = true;
                    var suffix = CanonicalizeUserRelativePath(normalizedRel.Substring("SPT_Runtime/".Length));
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(sptPath, "SPT_Runtime", suffix.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else if (normalizedRel.StartsWith("SPT_Runtime/BepInEx/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = false;
                    var canonicalBep = CanonicalizeBepInExRelativePath(normalizedRel.Substring("SPT_Runtime/".Length));
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(clientRoot, canonicalBep.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else if (normalizedRel.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase))
                {
                    isServerComponent = false;
                    var canonicalBep = CanonicalizeBepInExRelativePath(normalizedRel);
                    targetAbsolutePath = Path.GetFullPath(
                        Path.Combine(clientRoot, canonicalBep.Replace('/', Path.DirectorySeparatorChar))
                    );
                }
                else
                {
                    if (!normalizedRel.Contains('/') && IsNoiseFile(normalizedRel))
                    {
                        continue;
                    }

                    return new AmbiguousArchiveLayout(
                        mod.DisplayName,
                        $"Archive contains unexpected file outside mod directories: {normalizedRel}"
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

            if (dirs.Length == 1)
            {
                var dirName = Path.GetFileName(dirs[0]);
                if (
                    dirName.Equals("BepInEx", StringComparison.OrdinalIgnoreCase)
                    || dirName.Equals("user", StringComparison.OrdinalIgnoreCase)
                    || IsSptServerSubfolderName(dirName)
                )
                {
                    break;
                }

                var significantFiles = files.Where(f => !IsNoiseFile(f)).ToArray();
                if (significantFiles.Length > 0)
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
        var trimmed = sptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var sptFolderName = Path.GetFileName(trimmed);

        if (IsSptServerSubfolderName(sptFolderName) || !Directory.Exists(Path.Combine(trimmed, "BepInEx")))
        {
            var parentDir = Path.GetDirectoryName(trimmed);

            if (
                !string.IsNullOrEmpty(parentDir)
                && (
                    Directory.Exists(Path.Combine(parentDir, "BepInEx"))
                    || File.Exists(Path.Combine(parentDir, "EscapeFromTarkov.exe"))
                )
            )
            {
                return parentDir;
            }
        }

        return sptPath;
    }

    /// <summary>
    /// Determines whether the specified directory name represents an SPT server subfolder (e.g. "SPT" or "SPT_Runtime").
    /// </summary>
    public static bool IsSptServerSubfolderName(string name)
    {
        return name.Equals("SPT", StringComparison.OrdinalIgnoreCase)
            || name.Equals("SPT_Runtime", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Determines whether a file is a non-mod root noise file (e.g. README, LICENSE, CHANGELOG, .DS_Store, Thumbs.db, *.md, *.txt).
    /// </summary>
    public static bool IsNoiseFile(string pathOrName)
    {
        var fileName = Path.GetFileName(pathOrName);
        if (string.IsNullOrEmpty(fileName))
        {
            return false;
        }

        if (
            fileName.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        if (
            fileName.StartsWith("README", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("CHANGELOG", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        var ext = Path.GetExtension(fileName);
        if (
            ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        return false;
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
            var normalized = mod
                .Local.FilePath.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            var fp = Path.IsPathRooted(normalized)
                ? Path.GetFullPath(normalized)
                : Path.GetFullPath(Path.Combine(sptPath, normalized));
            var dir = Path.GetDirectoryName(fp);
            if (!string.IsNullOrEmpty(dir) && IsServerModsSubdirectory(dir, sptPath))
            {
                return dir;
            }
        }

        if (!string.IsNullOrWhiteSpace(mod.Local.PairedComponentPath))
        {
            var normalized = mod
                .Local.PairedComponentPath.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            var pcp = Path.IsPathRooted(normalized)
                ? Path.GetFullPath(normalized)
                : Path.GetFullPath(Path.Combine(sptPath, normalized));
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

        return Path.Combine(sptPath, ResolveServerModsSubPath(sptPath), folderName);
    }

    /// <summary>
    /// Resolves the relative server mods directory ("SPT_Runtime/user/mods" or "user/mods") for the given SPT installation.
    /// </summary>
    public static string ResolveServerModsSubPath(string sptPath, IFileSystem? fileSystem = null)
    {
        var runtimeMods = Path.Combine(sptPath, "SPT_Runtime", "user", "mods");
        var userMods = Path.Combine(sptPath, "user", "mods");

        bool runtimeExists = fileSystem?.DirectoryExists(runtimeMods) ?? Directory.Exists(runtimeMods);
        bool userExists = fileSystem?.DirectoryExists(userMods) ?? Directory.Exists(userMods);

        if (runtimeExists && !userExists)
        {
            return Path.Combine("SPT_Runtime", "user", "mods");
        }

        return Path.Combine("user", "mods");
    }

    private static string ResolveClientPluginDirectory(Mod mod, string clientRoot)
    {
        if (!string.IsNullOrWhiteSpace(mod.Local.FilePath))
        {
            var normalized = mod
                .Local.FilePath.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            var fp = Path.IsPathRooted(normalized)
                ? Path.GetFullPath(normalized)
                : Path.GetFullPath(Path.Combine(clientRoot, normalized));
            var dir = Path.GetDirectoryName(fp);
            if (!string.IsNullOrEmpty(dir) && IsBepInExSubdirectory(dir, clientRoot))
            {
                return dir;
            }
        }

        if (!string.IsNullOrWhiteSpace(mod.Local.PairedComponentPath))
        {
            var normalized = mod
                .Local.PairedComponentPath.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            var pcp = Path.IsPathRooted(normalized)
                ? Path.GetFullPath(normalized)
                : Path.GetFullPath(Path.Combine(clientRoot, normalized));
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
        var sptServerModsRoot =
            Path.GetFullPath(Path.Combine(sptPath, "SPT", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var runtimeServerModsRoot =
            Path.GetFullPath(Path.Combine(sptPath, "SPT_Runtime", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullDir =
            Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return fullDir.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase)
            || fullDir.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase)
            || fullDir.StartsWith(runtimeServerModsRoot, StringComparison.OrdinalIgnoreCase);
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
        var sptServerModsRoot =
            Path.GetFullPath(Path.Combine(sptPath, "SPT", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var runtimeServerModsRoot =
            Path.GetFullPath(Path.Combine(sptPath, "SPT_Runtime", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var pluginsRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "plugins"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var patchersRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "patchers"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        bool allowServer = !string.Equals(componentFilter, "client", StringComparison.OrdinalIgnoreCase);
        bool allowClient = !string.Equals(componentFilter, "server", StringComparison.OrdinalIgnoreCase);
        bool hasServerActions = actions.Any(a => a.IsServerComponent);
        bool hasClientActions = actions.Any(a => !a.IsServerComponent);

        foreach (var action in actions)
        {
            var targetFull = Path.GetFullPath(action.TargetAbsolutePath);

            if (allowServer && action.IsServerComponent)
            {
                if (targetFull.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = targetFull.Substring(serverModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "user", "mods", segments[0]));
                    }
                }
                else if (targetFull.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = targetFull.Substring(sptServerModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "SPT", "user", "mods", segments[0]));
                    }
                }
                else if (targetFull.StartsWith(runtimeServerModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = targetFull.Substring(runtimeServerModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "SPT_Runtime", "user", "mods", segments[0]));
                    }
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

            if (
                allowClient
                && !action.IsServerComponent
                && targetFull.StartsWith(patchersRoot, StringComparison.OrdinalIgnoreCase)
            )
            {
                var rel = targetFull.Substring(patchersRoot.Length);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length > 1 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    cleanDirs.Add(Path.Combine(clientRoot, "BepInEx", "patchers", segments[0]));
                }
            }
        }

        if (allowServer && hasServerActions)
        {
            var serverPaths = new[] { mod.Local.FilePath, mod.Local.PairedComponentPath };
            foreach (var path in serverPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var normalized = path.Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                var fp = Path.IsPathRooted(normalized)
                    ? Path.GetFullPath(normalized)
                    : Path.GetFullPath(Path.Combine(sptPath, normalized));
                if (fp.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fp.Substring(serverModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "user", "mods", segments[0]));
                    }
                }
                else if (fp.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fp.Substring(sptServerModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "SPT", "user", "mods", segments[0]));
                    }
                }
                else if (fp.StartsWith(runtimeServerModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fp.Substring(runtimeServerModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        cleanDirs.Add(Path.Combine(sptPath, "SPT_Runtime", "user", "mods", segments[0]));
                    }
                }
            }
        }

        if (allowClient && hasClientActions)
        {
            var clientPaths = new[] { mod.Local.FilePath, mod.Local.PairedComponentPath };
            foreach (var path in clientPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var normalized = path.Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                var fp = Path.IsPathRooted(normalized)
                    ? Path.GetFullPath(normalized)
                    : Path.GetFullPath(Path.Combine(clientRoot, normalized));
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
        if (
            fileName.Equals("package.json", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".new", StringComparison.OrdinalIgnoreCase)
        )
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

    private static string? FindSubdirectoryIgnoreCase(string parentDir, string targetName)
    {
        if (!Directory.Exists(parentDir))
        {
            return null;
        }

        foreach (var dir in Directory.GetDirectories(parentDir))
        {
            if (string.Equals(Path.GetFileName(dir), targetName, StringComparison.OrdinalIgnoreCase))
            {
                return dir;
            }
        }

        return null;
    }

    private static bool HasSubdirectoryIgnoreCase(string parentDir, string targetName)
    {
        return FindSubdirectoryIgnoreCase(parentDir, targetName) is not null;
    }

    private static bool HasSptWrapperDirectory(string effectiveDir)
    {
        var sptSub = FindSubdirectoryIgnoreCase(effectiveDir, "SPT");
        if (
            sptSub is not null
            && (HasSubdirectoryIgnoreCase(sptSub, "user") || HasSubdirectoryIgnoreCase(sptSub, "BepInEx"))
        )
        {
            return true;
        }

        var runtimeSub = FindSubdirectoryIgnoreCase(effectiveDir, "SPT_Runtime");
        return runtimeSub is not null
            && (HasSubdirectoryIgnoreCase(runtimeSub, "user") || HasSubdirectoryIgnoreCase(runtimeSub, "BepInEx"));
    }

    private static string CanonicalizeBepInExRelativePath(string normalizedRel)
    {
        var remainder = normalizedRel.AsSpan("BepInEx/".Length);
        if (remainder.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase))
        {
            return string.Concat("BepInEx/plugins/", remainder.Slice("plugins/".Length));
        }

        if (remainder.StartsWith("patchers/", StringComparison.OrdinalIgnoreCase))
        {
            return string.Concat("BepInEx/patchers/", remainder.Slice("patchers/".Length));
        }

        if (remainder.StartsWith("config/", StringComparison.OrdinalIgnoreCase))
        {
            return string.Concat("BepInEx/config/", remainder.Slice("config/".Length));
        }

        return string.Concat("BepInEx/", remainder);
    }

    private static string CanonicalizeUserRelativePath(string normalizedRel)
    {
        var remainder = normalizedRel.AsSpan("user/".Length);
        if (remainder.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
        {
            return string.Concat("user/mods/", remainder.Slice("mods/".Length));
        }

        if (remainder.Equals("mods", StringComparison.OrdinalIgnoreCase))
        {
            return "user/mods";
        }

        return string.Concat("user/", remainder);
    }
}
