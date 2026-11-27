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
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Unified service for scanning both server and client mods from disk. Returns unified Mod objects with validation warnings.
/// </summary>
public sealed class ModScannerService(
    IPluginScanCache pluginScanCache,
    IPluginMetadataExtractor pluginExtractor,
    IServerModExtractor serverExtractor,
    IMisplacedModDetector misplacedDetector,
    ILoggingReporter reporter,
    ILogger<ModScannerService> logger,
    IFileSystem fileSystem
) : IModScannerService
{
    /// <inheritdoc />
    public async Task<List<Mod>> ScanServerModsAsync(string sptPath, CancellationToken cancellationToken = default)
    {
        sptPath = ModPathUtils.TrimTrailingSeparators(sptPath);
        logger.LogDebug("Scanning server mods at: {SptPath}", sptPath);

        var modsDir = ModPathUtils.ResolveServerModsDirectory(sptPath, fileSystem);
        var concurrentMods = new ConcurrentBag<Mod>();

        if (!fileSystem.DirectoryExists(modsDir))
        {
            logger.LogDebug("Server mods directory not found: {ModsDir}", modsDir);
            reporter.Status("Scanning server mods... none found.");
            return [.. concurrentMods];
        }

        string[] modDirs;
        try
        {
            modDirs = fileSystem.GetDirectories(modsDir);
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            logger.LogWarning(ex, "Could not enumerate server mod directories at {ModsDir}", modsDir);
            return [];
        }

        logger.LogDebug("Found {DirCount} mod directories", modDirs.Length);
        reporter.Blank();
        reporter.Status($"Scanning {modDirs.Length} mod directories for server mods...");

        await Parallel.ForEachAsync(
            modDirs,
            cancellationToken,
            async (modDir, ct) =>
            {
                string[] dllFiles;
                try
                {
                    dllFiles = fileSystem
                        .GetFiles(modDir, "*.dll", SearchOption.AllDirectories)
                        .OrderBy(p =>
                        {
                            var rel = Path.GetRelativePath(modDir, p);
                            return rel.Count(c =>
                                c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar
                            );
                        })
                        .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                }
                catch (Exception ex)
                    when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    logger.LogWarning(ex, "Could not scan directory {ModDir}", modDir);
                    return;
                }

                bool foundMod = false;

                foreach (var dllPath in dllFiles)
                {
                    try
                    {
                        var mod = await serverExtractor.ExtractServerModMetadataAsync(dllPath, sptPath, ct);
                        if (mod is not null)
                        {
                            concurrentMods.Add(mod);
                            foundMod = true;
                            break; // Only one mod per directory
                        }
                    }
                    catch (Exception ex)
                        when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        reporter.CouldNotReadModDll(Path.GetFileName(dllPath), ex.Message);
                    }
                }

                if (!foundMod)
                {
                    var packageMod = await serverExtractor.ExtractServerModPackageMetadataAsync(modDir, ct);
                    if (packageMod is not null)
                    {
                        concurrentMods.Add(packageMod);
                    }
                }
            }
        );

        var mods = concurrentMods.ToList();

        logger.LogInformation("Found {ModCount} server mods", mods.Count);
        reporter.Status($"Found {mods.Count} server mods.");
        return mods;
    }

    /// <inheritdoc />
    public async Task<List<Mod>> ScanClientModsAsync(string sptPath, CancellationToken cancellationToken = default)
    {
        sptPath = ModPathUtils.TrimTrailingSeparators(sptPath);
        logger.LogDebug("Scanning client mods at: {SptPath}", sptPath);

        var pluginsDir = Path.Combine(sptPath, "BepInEx", "plugins");
        List<Mod> mods = [];

        // If BepInEx/plugins isn't at the resolved path, check the resolved client root.
        // This handles split installations where the SPT server is nested inside the
        // game directory (e.g. Game/SPT/ has the server, but Game/ has BepInEx/).
        if (!fileSystem.DirectoryExists(pluginsDir))
        {
            var bepInExRoot = ModPathUtils.TryResolveClientBepInExRoot(sptPath, fileSystem);
            if (bepInExRoot is not null)
            {
                var resolvedPluginsDir = Path.Combine(bepInExRoot, "plugins");
                if (fileSystem.DirectoryExists(resolvedPluginsDir))
                {
                    logger.LogInformation("BepInEx plugins found in client root: {PluginsDir}", resolvedPluginsDir);
                    pluginsDir = resolvedPluginsDir;
                }
            }
        }

        if (!fileSystem.DirectoryExists(pluginsDir))
        {
            logger.LogInformation("BepInEx plugins directory not found: {PluginsDir}", pluginsDir);
            reporter.PluginsDirectoryNotFound(pluginsDir);
            return mods;
        }

        var dllFiles = pluginExtractor.GetValidClientDllFiles(pluginsDir);
        if (dllFiles.Count == 0)
        {
            reporter.Status("No DLL files found in plugins directory.");
            return mods;
        }

        reporter.Status($"Scanning {dllFiles.Count} DLL files for BepInEx plugins...");

        var dllsByDirectory = ModPathUtils.GroupDllsByDirectory(dllFiles, pluginsDir);
        var concurrentMods = new ConcurrentBag<Mod>();

        // Process loose DLLs (directly in plugins folder) as individual mods
        if (dllsByDirectory.TryGetValue(pluginsDir, out var looseDlls))
        {
            var looseResults = await pluginExtractor.ProcessClientDllsInParallelAsync(looseDlls, cancellationToken);
            foreach (var mod in looseResults)
            {
                concurrentMods.Add(mod);
            }
            dllsByDirectory.Remove(pluginsDir);
        }

        reporter.Status($"Scanning {dllsByDirectory.Count} plugin directories for BepInEx plugins...");

        await Parallel.ForEachAsync(
            dllsByDirectory,
            new ParallelOptions { CancellationToken = cancellationToken },
            async (kvp, ct) =>
            {
                var directory = kvp.Key;
                var directoryDlls = kvp.Value;

                List<Mod> dirMods;
                if (pluginScanCache.TryGetPlugins(directory, out var cachedPlugins) && cachedPlugins is not null)
                {
                    var (mods, _) = await pluginExtractor.ConsolidateDirectoryModsAsync(directory, cachedPlugins, ct);
                    dirMods = mods;
                }
                else
                {
                    var (mods, allPlugins) = await pluginExtractor.ConsolidateDirectoryModsAsync(
                        directory,
                        directoryDlls,
                        ct
                    );
                    pluginScanCache.AddPlugins(directory, allPlugins);
                    dirMods = mods;
                }

                foreach (var m in dirMods)
                {
                    concurrentMods.Add(m);
                }
            }
        );

        mods.AddRange(concurrentMods);

        logger.LogInformation("Found {ModCount} client mods", mods.Count);
        reporter.Status($"Found {mods.Count} client mods.");
        return mods;
    }

    /// <inheritdoc />
    public async Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAllModsAsync(
        string sptPath,
        CancellationToken cancellationToken = default
    )
    {
        var serverMods = await ScanServerModsAsync(sptPath, cancellationToken);
        var clientMods = await ScanClientModsAsync(sptPath, cancellationToken);
        return (serverMods, clientMods);
    }

    /// <inheritdoc />
    public string? GetSptVersion(string sptPath)
    {
        // Allow tests to mock the SPT version without needing a valid PE file
        var testVersionFile = Path.Combine(sptPath, ".spt_version_test");
        if (fileSystem.FileExists(testVersionFile))
        {
            return fileSystem.ReadAllTextAsync(testVersionFile).GetAwaiter().GetResult().Trim();
        }

        foreach (var exe in ModPathUtils.SptServerExecutables)
        {
            var path = Path.Combine(sptPath, exe);
            try
            {
                if (fileSystem.FileExists(path))
                {
                    var version = fileSystem.GetFileVersion(path);
                    if (!string.IsNullOrWhiteSpace(version))
                    {
                        return version;
                    }
                }
            }
            catch (Exception ex)
                when (ex
                        is IOException
                            or UnauthorizedAccessException
                            or FileNotFoundException
                            or System.ComponentModel.Win32Exception
                )
            {
                reporter.CouldNotReadSptVersion(ex.Message);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<MisplacedModReport> DetectMisplacedModsAsync(
        string sptPath,
        CancellationToken cancellationToken = default
    )
    {
        return await misplacedDetector.DetectMisplacedModsAsync(sptPath, cancellationToken);
    }
}
