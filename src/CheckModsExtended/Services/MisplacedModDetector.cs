using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Detects mods installed in the wrong folder or cross-installed into shared directories.
/// </summary>
public sealed class MisplacedModDetector(
    IPluginScanCache pluginScanCache,
    IModPartitioner partitioner,
    IPluginMetadataExtractor pluginExtractor,
    IServerModExtractor serverExtractor,
    ILogger<MisplacedModDetector> logger,
    CheckModsExtended.Utils.IFileSystem fileSystem
) : IMisplacedModDetector
{
    /// <inheritdoc />
    public async Task<MisplacedModReport> DetectMisplacedModsAsync(
        string sptPath,
        CancellationToken cancellationToken = default
    )
    {
        sptPath = ModPathUtils.TrimTrailingSeparators(sptPath);
        var serverModsDir = ModPathUtils.ResolveServerModsDirectory(sptPath, fileSystem);
        var clientModsInServerTask = CheckClientModsInServerDirAsync(serverModsDir, cancellationToken);

        var pluginsDir = Path.Combine(sptPath, "BepInEx", "plugins");

        // Parent-directory fallback for split installations where the SPT server is
        // nested inside the game directory.
        if (!fileSystem.DirectoryExists(pluginsDir))
        {
            var parentDir = Path.GetDirectoryName(sptPath);
            if (parentDir is not null)
            {
                var isGameRoot =
                    fileSystem.FileExists(Path.Combine(parentDir, "EscapeFromTarkov.exe"))
                    || fileSystem.DirectoryExists(Path.Combine(parentDir, "BepInEx"));

                if (isGameRoot)
                {
                    var parentPluginsDir = Path.Combine(parentDir, "BepInEx", "plugins");
                    if (fileSystem.DirectoryExists(parentPluginsDir))
                    {
                        pluginsDir = parentPluginsDir;
                    }
                }
            }
        }

        var crossInstalled = await CheckCrossInstalledDirectoriesAsync(pluginsDir, cancellationToken);
        var serverModsInClient = await CheckServerModsInClientDirAsync(pluginsDir, sptPath, cancellationToken);
        var clientModsInServer = await clientModsInServerTask;

        List<MisplacedMod> wrongFolder = [.. clientModsInServer, .. serverModsInClient];

        logger.LogDebug(
            "Detected {WrongFolder} misplaced mods and {CrossInstalled} cross-installed directories",
            wrongFolder.Count,
            crossInstalled.Count
        );

        return new MisplacedModReport(wrongFolder, crossInstalled);
    }

    /// <summary>
    /// Checks for client mods erroneously placed in the server mods directory.
    /// </summary>
    private async Task<List<MisplacedMod>> CheckClientModsInServerDirAsync(
        string serverModsDir,
        CancellationToken cancellationToken
    )
    {
        if (!fileSystem.DirectoryExists(serverModsDir))
        {
            return [];
        }

        string[] dllFiles;
        try
        {
            dllFiles = fileSystem.GetFiles(serverModsDir, "*.dll", SearchOption.AllDirectories);
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            logger.LogWarning(ex, "Could not scan server mods directory {ServerModsDir}", serverModsDir);
            return [];
        }
        var wrongFolder = new ConcurrentBag<MisplacedMod>();

        await Parallel.ForEachAsync(
            dllFiles,
            cancellationToken,
            async (dllPath, ct) =>
            {
                var clientMod = await pluginExtractor.TryDetectClientModAsync(dllPath, ct);
                if (clientMod is not null)
                {
                    wrongFolder.Add(
                        new MisplacedMod(
                            false,
                            clientMod.Local.Guid,
                            clientMod.Local.LocalName,
                            clientMod.Local.LocalVersion,
                            dllPath
                        )
                    );
                }
            }
        );

        return wrongFolder.ToList();
    }

    /// <summary>
    /// Detects directories inside BepInEx/plugins that contain multiple unrelated mods installed together.
    /// </summary>
    private async Task<List<CrossInstalledDirectory>> CheckCrossInstalledDirectoriesAsync(
        string pluginsDir,
        CancellationToken cancellationToken
    )
    {
        if (!fileSystem.DirectoryExists(pluginsDir))
        {
            return [];
        }

        var dllsByDirectory = ModPathUtils.GroupDllsByDirectory(
            pluginExtractor.GetValidClientDllFiles(pluginsDir),
            pluginsDir
        );

        // Cache loose client plugins directly in BepInEx/plugins
        if (dllsByDirectory.TryGetValue(pluginsDir, out var looseDlls))
        {
            if (!pluginScanCache.TryGetPlugins(pluginsDir, out _))
            {
                var loosePlugins = await pluginExtractor.ReadPluginDllsAsync(looseDlls, cancellationToken);
                pluginScanCache.AddPlugins(pluginsDir, loosePlugins);
            }

            dllsByDirectory.Remove(pluginsDir);
        }

        var crossInstalled = new ConcurrentBag<CrossInstalledDirectory>();

        await Parallel.ForEachAsync(
            dllsByDirectory,
            cancellationToken,
            async (kvp, ct) =>
            {
                var directory = kvp.Key;
                var directoryDlls = kvp.Value;

                if (!pluginScanCache.TryGetPlugins(directory, out var pluginsAsReadOnly))
                {
                    var p = await pluginExtractor.ReadPluginDllsAsync(directoryDlls, ct);
                    pluginScanCache.AddPlugins(directory, p);
                    pluginsAsReadOnly = p;
                }

                var plugins = pluginsAsReadOnly!.ToList();
                if (plugins.Count < 2)
                {
                    return;
                }

                var components = partitioner.PartitionByRelatedness(plugins);
                if (components.Count < 2)
                {
                    return;
                }

                crossInstalled.Add(AttributeCrossInstall(directory, components));
            }
        );

        return crossInstalled.ToList();
    }

    /// <summary>
    /// Checks for server mods erroneously placed in the client plugins directory.
    /// </summary>
    private async Task<List<MisplacedMod>> CheckServerModsInClientDirAsync(
        string pluginsDir,
        string sptPath,
        CancellationToken cancellationToken
    )
    {
        if (!fileSystem.DirectoryExists(pluginsDir))
        {
            return [];
        }

        var dllFiles = pluginExtractor.GetValidClientDllFiles(pluginsDir);
        var wrongFolder = new ConcurrentBag<MisplacedMod>();

        await Parallel.ForEachAsync(
            dllFiles,
            cancellationToken,
            async (dllPath, ct) =>
            {
                // OPTIMIZATION: Check cache first to avoid double Mono.Cecil parses
                var directory = ModPathUtils.GetModDirectory(dllPath, pluginsDir);
                if (
                    pluginScanCache.TryGetPlugins(directory, out var cachedPlugins)
                    && cachedPlugins!.Any(p => string.Equals(p.DllPath, dllPath, StringComparison.OrdinalIgnoreCase))
                )
                {
                    return; // Already a verified client mod
                }

                var serverMod = await serverExtractor.ExtractServerModMetadataAsync(dllPath, sptPath, ct);
                if (serverMod is not null)
                {
                    wrongFolder.Add(
                        new MisplacedMod(
                            true,
                            serverMod.Local.Guid,
                            serverMod.Local.LocalName,
                            serverMod.Local.LocalVersion,
                            dllPath
                        )
                    );
                }
            }
        );

        return wrongFolder.ToList();
    }

    /// <summary>
    /// Determines which mod is legitimately installed in the directory and which ones are cross-installed.
    /// </summary>
    private CrossInstalledDirectory AttributeCrossInstall(string directory, List<List<PluginDll>> components)
    {
        var directoryName = Path.GetFileName(directory);
        var allMods = components.Select(group => pluginExtractor.ToMisplacedMod(group, directoryName)).ToList();

        int? legitimateIndex = null;

        var exactFolderMatches = components
            .Select((group, index) => (group, index))
            .Where(item =>
                item.group.Any(plugin =>
                    ExactMatchesFolderName(Path.GetFileNameWithoutExtension(plugin.DllPath), directoryName)
                )
            )
            .Select(item => item.index)
            .ToList();

        if (exactFolderMatches.Count == 1)
        {
            legitimateIndex = exactFolderMatches[0];
        }
        else
        {
            var folderMatches = components
                .Select((group, index) => (group, index))
                .Where(item =>
                    item.group.Any(plugin =>
                        MatchesFolderName(Path.GetFileNameWithoutExtension(plugin.DllPath), directoryName)
                    )
                )
                .Select(item => item.index)
                .ToList();

            if (folderMatches.Count == 1)
            {
                legitimateIndex = folderMatches[0];
            }
            else
            {
                var maxSize = components.Max(group => group.Count);
                var largest = components
                    .Select((group, index) => (group, index))
                    .Where(item => item.group.Count == maxSize)
                    .Select(item => item.index)
                    .ToList();

                if (largest.Count == 1)
                {
                    legitimateIndex = largest[0];
                }
            }
        }

        if (legitimateIndex is null)
        {
            return new CrossInstalledDirectory(directory, [], allMods, Ambiguous: true);
        }

        var misplaced = allMods.Where((_, index) => index != legitimateIndex).ToList();
        return new CrossInstalledDirectory(directory, misplaced, allMods, Ambiguous: false);
    }

    private static bool ExactMatchesFolderName(string fileName, string directoryName)
    {
        var file = NormalizeIdentifier(fileName);
        var directory = NormalizeIdentifier(directoryName);

        return file.Length > 0 && string.Equals(file, directory, StringComparison.Ordinal);
    }

    private static bool MatchesFolderName(string fileName, string directoryName)
    {
        var file = NormalizeIdentifier(fileName);
        var directory = NormalizeIdentifier(directoryName);

        if (file.Length == 0 || directory.Length == 0)
        {
            return false;
        }

        return file.StartsWith(directory, StringComparison.Ordinal)
            || directory.StartsWith(file, StringComparison.Ordinal);
    }

    private static string NormalizeIdentifier(string value)
    {
        return new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }
}
