using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Services.Utils;

/// <summary>
/// Shared filesystem path resolution and normalization helpers for SPT server and client mod layouts.
/// </summary>
public static class ModPathUtils
{
    /// <summary>
    /// Core SPT server executable and DLL names checked when validating an SPT installation directory.
    /// </summary>
    public static readonly IReadOnlyList<string> SptServerExecutables =
    [
        "SPT.Server.exe",
        "SPTarkov.Server.Core.dll",
        "SPT.Server.Linux",
        "SPT.Server",
        "Aki.Server.exe",
        "Aki.Server",
    ];

    /// <summary>
    /// Nested SPT server subfolder names used in split SPT 4.x installations.
    /// </summary>
    public static readonly IReadOnlyList<string> SptServerSubfolderNames = ["SPT", "SPT_Runtime"];

    /// <summary>
    /// Determines whether the specified directory name represents an SPT server subfolder (e.g. <c>SPT</c> or <c>SPT_Runtime</c>).
    /// </summary>
    public static bool IsSptServerSubfolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        foreach (var candidate in SptServerSubfolderNames)
        {
            if (name.Equals(candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the full path to the first recognized SPT server executable or core DLL present in <paramref name="directory"/>,
    /// or <c>null</c> when none is found.
    /// </summary>
    public static string? FindFirstSptServerExecutable(string directory, IFileSystem fileSystem)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        foreach (var exe in SptServerExecutables)
        {
            var candidate = Path.Combine(directory, exe);
            if (fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Determines whether <paramref name="directory"/> contains any recognized SPT server executable or core DLL.
    /// </summary>
    public static bool ContainsSptServerExecutable(string directory, IFileSystem fileSystem)
    {
        return FindFirstSptServerExecutable(directory, fileSystem) is not null;
    }

    /// <summary>
    /// Resolves the client game root directory for standard and split SPT installations.
    /// Returns the parent directory when <paramref name="sptPath"/> is a nested server subfolder (or lacks a local <c>BepInEx/plugins</c>)
    /// and its parent contains <c>BepInEx</c> or <c>EscapeFromTarkov.exe</c>; otherwise returns the trimmed <paramref name="sptPath"/>.
    /// </summary>
    public static string ResolveClientRoot(string sptPath, IFileSystem fileSystem)
    {
        var trimmed = TrimTrailingSeparators(sptPath);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return trimmed;
        }

        var folderName = Path.GetFileName(trimmed);
        var localPluginsDir = Path.Combine(trimmed, "BepInEx", "plugins");
        if (IsSptServerSubfolderName(folderName) || !fileSystem.DirectoryExists(localPluginsDir))
        {
            var parentDir = Path.GetDirectoryName(trimmed);
            if (
                !string.IsNullOrEmpty(parentDir)
                && (
                    fileSystem.DirectoryExists(Path.Combine(parentDir, "BepInEx"))
                    || fileSystem.FileExists(Path.Combine(parentDir, "EscapeFromTarkov.exe"))
                )
            )
            {
                return parentDir;
            }
        }

        return trimmed;
    }

    /// <summary>
    /// Resolves the client <c>BepInEx/plugins</c> directory for standard and split SPT installations.
    /// </summary>
    public static string ResolveClientPluginsDirectory(string sptPath, IFileSystem fileSystem)
    {
        var clientRoot = ResolveClientRoot(sptPath, fileSystem);
        return Path.Combine(clientRoot, "BepInEx", "plugins");
    }

    /// <summary>
    /// Resolves the existing <c>BepInEx</c> root directory for standard and split SPT installations,
    /// returning <c>null</c> if no <c>BepInEx</c> directory exists at the resolved client root or <paramref name="sptPath"/>.
    /// </summary>
    public static string? TryResolveClientBepInExRoot(string sptPath, IFileSystem fileSystem)
    {
        var trimmed = TrimTrailingSeparators(sptPath);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        var clientRoot = ResolveClientRoot(trimmed, fileSystem);
        var clientBepInEx = Path.Combine(clientRoot, "BepInEx");
        if (fileSystem.DirectoryExists(clientBepInEx))
        {
            return clientBepInEx;
        }

        var localBepInEx = Path.Combine(trimmed, "BepInEx");
        if (fileSystem.DirectoryExists(localBepInEx))
        {
            return localBepInEx;
        }

        return null;
    }

    /// <summary>
    /// Trims trailing directory separators while preserving filesystem roots (e.g. <c>C:\</c> or <c>/</c>).
    /// </summary>
    public static string TrimTrailingSeparators(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        return Path.TrimEndingDirectorySeparator(path);
    }

    /// <summary>
    /// Normalizes a filesystem path for cross-platform case-insensitive comparison.
    /// </summary>
    public static string NormalizeForComparison(string path)
    {
        var trimmed = path.Trim();
        var resolved = trimmed;
        if (Path.IsPathRooted(trimmed))
        {
            try
            {
                resolved = Path.GetFullPath(trimmed);
            }
            catch (ArgumentException)
            {
                resolved = trimmed;
            }
        }

        return resolved.Replace('\\', '/').TrimEnd('/');
    }

    /// <summary>
    /// Returns true when two paths refer to the same normalized location.
    /// </summary>
    public static bool ArePathsEquivalent(string? pathA, string? pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
        {
            return false;
        }

        return string.Equals(
            NormalizeForComparison(pathA),
            NormalizeForComparison(pathB),
            StringComparison.OrdinalIgnoreCase
        );
    }

    /// <summary>
    /// Resolves the server mods directory for an SPT installation, falling back to <c>SPT_Runtime/user/mods</c>
    /// when <c>user/mods</c> does not exist at the root.
    /// </summary>
    public static string ResolveServerModsDirectory(string sptPath, IFileSystem fileSystem)
    {
        var trimmed = TrimTrailingSeparators(sptPath);
        var userMods = Path.Combine(trimmed, "user", "mods");
        if (fileSystem.DirectoryExists(userMods))
        {
            return userMods;
        }

        var runtimeUserMods = Path.Combine(trimmed, "SPT_Runtime", "user", "mods");
        if (fileSystem.DirectoryExists(runtimeUserMods))
        {
            return runtimeUserMods;
        }

        return userMods;
    }

    /// <summary>
    /// Groups client plugin DLL paths by their top-level mod directory under <paramref name="pluginsDir"/>.
    /// </summary>
    /// <param name="dllFiles">The list of plugin DLL file paths to group.</param>
    /// <param name="pluginsDir">The <c>BepInEx/plugins</c> root directory.</param>
    /// <returns>A case-insensitive dictionary mapping each mod directory path to its contained DLL paths.</returns>
    public static Dictionary<string, List<string>> GroupDllsByDirectory(List<string> dllFiles, string pluginsDir)
    {
        return dllFiles
            .GroupBy(dllPath => GetModDirectory(dllPath, pluginsDir), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves the immediate child directory under <paramref name="pluginsDir"/> containing <paramref name="dllPath"/>,
    /// or <paramref name="pluginsDir"/> itself when the DLL sits directly in the plugins root.
    /// </summary>
    /// <param name="dllPath">The absolute path to the plugin DLL.</param>
    /// <param name="pluginsDir">The <c>BepInEx/plugins</c> root directory.</param>
    /// <returns>The resolved mod directory path.</returns>
    public static string GetModDirectory(string dllPath, string pluginsDir)
    {
        var directory = Path.GetDirectoryName(dllPath);

        if (directory is null || directory.Equals(pluginsDir, StringComparison.OrdinalIgnoreCase))
        {
            return pluginsDir;
        }

        while (true)
        {
            var parent = Path.GetDirectoryName(directory);
            if (parent is null || parent.Equals(pluginsDir, StringComparison.OrdinalIgnoreCase))
            {
                return directory;
            }

            directory = parent;
        }
    }

    /// <summary>
    /// Recursively enumerates all files under <paramref name="rootDirectory"/> without traversing into
    /// symbolic links or NTFS directory reparse points (junctions).
    /// </summary>
    /// <param name="rootDirectory">The root directory to enumerate.</param>
    /// <param name="fileSystem">The file system abstraction.</param>
    /// <returns>All non-reparse-point descendant file paths under <paramref name="rootDirectory"/>.</returns>
    public static List<string> GetFilesSkippingReparsePoints(string rootDirectory, IFileSystem fileSystem)
    {
        var files = new List<string>();
        if (
            string.IsNullOrWhiteSpace(rootDirectory)
            || !fileSystem.DirectoryExists(rootDirectory)
            || fileSystem.IsDirectoryReparsePoint(rootDirectory)
        )
        {
            return files;
        }

        var pending = new Queue<string>();
        pending.Enqueue(rootDirectory);

        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            foreach (var file in fileSystem.GetFiles(current, "*", SearchOption.TopDirectoryOnly))
            {
                files.Add(file);
            }

            foreach (var subDir in fileSystem.GetDirectories(current))
            {
                if (!fileSystem.IsDirectoryReparsePoint(subDir))
                {
                    pending.Enqueue(subDir);
                }
            }
        }

        return files;
    }
}
