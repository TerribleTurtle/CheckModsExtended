using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Services.Utils;

public static class ModPathUtils
{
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

    public static Dictionary<string, List<string>> GroupDllsByDirectory(List<string> dllFiles, string pluginsDir)
    {
        return dllFiles
            .GroupBy(dllPath => GetModDirectory(dllPath, pluginsDir), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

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
}
