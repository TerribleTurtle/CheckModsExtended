using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneOf;
using OneOf.Types;

namespace CheckModsExtended.Services;

/// <summary>
/// Service responsible for creating, listing, restoring, and pruning mod backups.
/// </summary>
public sealed class ModBackupService(
    IOptions<AppPaths> appPaths,
    IFileSystem fileSystem,
    ILogger<ModBackupService> logger,
    IPluginScanCache? pluginScanCache = null
) : IModBackupService
{
    private const int MaxBackupsPerMod = 3;

    /// <inheritdoc />
    public async Task<OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
        Mod mod,
        string sptPath,
        IReadOnlyList<string> relativePathsToBackup,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var modName = mod.DisplayName;
        var version = mod.Local.LocalVersion;
        var apiModId = mod.Api.ApiModId;

        var backupsDir = Path.Combine(appPaths.Value.AppDataDirectory, "backups");
        fileSystem.CreateDirectory(backupsDir);

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmssfff");
        var safeModName = SanitizePathPart(modName);
        var safeVersion = SanitizePathPart(version);
        var baseFileName = $"{timestamp}-{safeModName}-{safeVersion}";
        var zipFileName = $"{baseFileName}.zip";
        var zipFilePath = Path.Combine(backupsDir, zipFileName);

        var counter = 1;
        while (fileSystem.FileExists(zipFilePath))
        {
            zipFileName = $"{baseFileName}_{counter++}.zip";
            zipFilePath = Path.Combine(backupsDir, zipFileName);
        }

        var backedUpPaths = new List<string>();
        foreach (var relPath in relativePathsToBackup)
        {
            if (string.IsNullOrWhiteSpace(relPath))
            {
                continue;
            }

            var normalizedRelPath = relPath
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            var fullPath = Path.Combine(sptPath, normalizedRelPath);
            if (fileSystem.FileExists(fullPath))
            {
                backedUpPaths.Add(normalizedRelPath);
            }
        }

        if (backedUpPaths.Count == 0)
        {
            logger.LogWarning("Cannot create backup for {ModName}: zero source files exist on disk", modName);
            return new BackupRestoreError(
                modName,
                $"No existing mod files were found on disk to back up for '{modName}'."
            );
        }

        var normalizedSptPath = string.IsNullOrWhiteSpace(sptPath)
            ? null
            : ModPathUtils.TrimTrailingSeparators(Path.IsPathRooted(sptPath) ? Path.GetFullPath(sptPath) : sptPath);

        var entry = new ModBackupEntry(
            zipFilePath,
            apiModId,
            modName,
            version,
            DateTimeOffset.UtcNow,
            backedUpPaths,
            normalizedSptPath
        );

        var tempZipPath = $"{zipFilePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            using (var zipStream = fileSystem.Open(tempZipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var manifestEntry = archive.CreateEntry("backup-manifest.json", CompressionLevel.Optimal);
                using (var manifestStream = manifestEntry.Open())
                {
                    await JsonSerializer.SerializeAsync(
                        manifestStream,
                        entry,
                        CheckModsExtendedJsonSerializerContext.Default.ModBackupEntry,
                        cancellationToken
                    );
                }

                foreach (var relPath in backedUpPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fullPath = Path.Combine(sptPath, relPath);
                    var normalizedEntryName = relPath.Replace('\\', '/');
                    var fileEntry = archive.CreateEntry(normalizedEntryName, CompressionLevel.Optimal);
                    using var sourceStream = fileSystem.OpenRead(fullPath);
                    using var destStream = fileEntry.Open();
                    await sourceStream.CopyToAsync(destStream, cancellationToken);
                }
            }

            fileSystem.MoveFile(tempZipPath, zipFilePath, overwrite: false);

            logger.LogInformation(
                "Created backup archive for mod {ModName} ({Version}) at {BackupZipPath} with {FileCount} files",
                modName,
                version,
                zipFilePath,
                backedUpPaths.Count
            );

            await PruneOlderBackupsAsync(modName, apiModId, normalizedSptPath, cancellationToken);

            return entry;
        }
        catch (OperationCanceledException)
        {
            DeleteBackupFileIfExists(zipFilePath);
            throw;
        }
        catch (Exception ex)
        {
            DeleteBackupFileIfExists(zipFilePath);
            logger.LogError(ex, "Failed to create backup archive for {ModName}", modName);
            return new BackupRestoreError(modName, ex.Message, ex);
        }
        finally
        {
            DeleteBackupFileIfExists(tempZipPath);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
        string? modIdOrName = null,
        CancellationToken cancellationToken = default
    )
    {
        return GetBackupsAsync(modIdOrName, sptPath: null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
        string? modIdOrName,
        string? sptPath,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var backupsDir = Path.Combine(appPaths.Value.AppDataDirectory, "backups");
        if (!fileSystem.DirectoryExists(backupsDir))
        {
            return [];
        }

        var zipFiles = fileSystem.GetFiles(backupsDir, "*.zip", SearchOption.TopDirectoryOnly);
        var results = new List<ModBackupEntry>();

        foreach (var zipFile in zipFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entry = await ReadBackupManifestAsync(zipFile, cancellationToken);
            if (entry is not null)
            {
                results.Add(entry);
            }
        }

        if (!string.IsNullOrWhiteSpace(sptPath))
        {
            results = results
                .Where(b => string.IsNullOrWhiteSpace(b.SptPath) || ModPathUtils.ArePathsEquivalent(b.SptPath, sptPath))
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(modIdOrName))
        {
            var trimmed = modIdOrName.Trim();
            var isId = int.TryParse(trimmed, out var targetId);
            var exactMatches = results
                .Where(b =>
                    (isId && b.ApiModId == targetId)
                    || string.Equals(b.ModName, trimmed, StringComparison.OrdinalIgnoreCase)
                )
                .ToList();

            results =
                exactMatches.Count > 0
                    ? exactMatches
                    : results.Where(b => b.ModName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return results.OrderByDescending(b => b.CreatedAtUtc).ToList();
    }

    internal static bool HasAmbiguousModTargets(IReadOnlyList<ModBackupEntry> backups)
    {
        if (backups.Count <= 1)
        {
            return false;
        }

        var first = backups[0];
        var firstName = first.ModName.Trim();
        int? resolvedApiModId = first.ApiModId;

        for (var i = 1; i < backups.Count; i++)
        {
            var current = backups[i];
            if (!string.Equals(current.ModName.Trim(), firstName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (current.ApiModId.HasValue)
            {
                if (resolvedApiModId.HasValue && resolvedApiModId.Value != current.ApiModId.Value)
                {
                    return true;
                }

                resolvedApiModId ??= current.ApiModId;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<OneOf<Success, BackupRestoreError>> RestoreBackupAsync(
        ModBackupEntry backup,
        string sptPath,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!fileSystem.FileExists(backup.BackupZipPath))
        {
            logger.LogWarning("Backup archive not found at {BackupZipPath}", backup.BackupZipPath);
            return new BackupRestoreError(backup.ModName, $"Backup archive not found at {backup.BackupZipPath}.");
        }

        try
        {
            var fullSptPath = Path.GetFullPath(sptPath);
            var clientRoot = ModPathUtils.ResolveClientRoot(fullSptPath, fileSystem);

            using var zipStream = fileSystem.OpenRead(backup.BackupZipPath);
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);

            var normalizedSptRoot =
                fullSptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var normalizedClientBepInExRoot =
                Path.GetFullPath(Path.Combine(clientRoot, "BepInEx"))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            var entriesToExtract = new List<(ZipArchiveEntry Entry, string FullTargetPath)>();

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (
                    string.Equals(entry.FullName, "backup-manifest.json", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.EndsWith('/')
                    || entry.FullName.EndsWith('\\')
                )
                {
                    continue;
                }

                var entryPath = entry
                    .FullName.Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                var targetPath = Path.Combine(fullSptPath, entryPath);
                var fullTargetPath = Path.GetFullPath(targetPath);

                bool isUnderSpt = fullTargetPath.StartsWith(normalizedSptRoot, StringComparison.OrdinalIgnoreCase);
                bool isUnderClientBepInEx = fullTargetPath.StartsWith(
                    normalizedClientBepInExRoot,
                    StringComparison.OrdinalIgnoreCase
                );

                if (!isUnderSpt && !isUnderClientBepInEx)
                {
                    logger.LogError("Zip slip attempt detected in backup entry {EntryName}", entry.FullName);
                    return new BackupRestoreError(
                        backup.ModName,
                        $"Zip slip attempt detected in entry: {entry.FullName}"
                    );
                }

                entriesToExtract.Add((entry, fullTargetPath));
            }

            RemoveNewlyAddedFiles(backup, fullSptPath, clientRoot);

            var restoreFailures = new List<(string TargetPath, Exception Exception)>();

            foreach (var (entry, fullTargetPath) in entriesToExtract)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var targetDir = Path.GetDirectoryName(fullTargetPath);
                    if (!string.IsNullOrEmpty(targetDir) && !fileSystem.DirectoryExists(targetDir))
                    {
                        fileSystem.CreateDirectory(targetDir);
                    }

                    using var entryStream = entry.Open();
                    using var destStream = fileSystem.Open(
                        fullTargetPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None
                    );
                    await entryStream.CopyToAsync(destStream, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception entryEx)
                {
                    logger.LogWarning(
                        entryEx,
                        "Failed to restore backup entry {TargetPath} for {ModName}",
                        fullTargetPath,
                        backup.ModName
                    );
                    restoreFailures.Add((fullTargetPath, entryEx));
                }
            }

            pluginScanCache?.Clear();

            if (restoreFailures.Count > 0)
            {
                var firstFailure = restoreFailures[0];
                var failureMessage =
                    $"Failed to restore {restoreFailures.Count} of {entriesToExtract.Count} file(s); first error at '{Path.GetFileName(firstFailure.TargetPath)}': {firstFailure.Exception.Message}";
                logger.LogError(
                    firstFailure.Exception,
                    "Partially failed restoring backup from {BackupZipPath} for {ModName}: {FailureMessage}",
                    backup.BackupZipPath,
                    backup.ModName,
                    failureMessage
                );
                return new BackupRestoreError(backup.ModName, failureMessage, firstFailure.Exception);
            }

            logger.LogInformation(
                "Successfully restored backup for {ModName} from {BackupZipPath}",
                backup.ModName,
                backup.BackupZipPath
            );
            return new Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Failed to restore backup from {BackupZipPath} for {ModName}",
                backup.BackupZipPath,
                backup.ModName
            );
            return new BackupRestoreError(backup.ModName, ex.Message, ex);
        }
    }

    private async Task<ModBackupEntry?> ReadBackupManifestAsync(string zipFilePath, CancellationToken cancellationToken)
    {
        try
        {
            using var zipStream = fileSystem.OpenRead(zipFilePath);
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
            var manifestEntry = archive.GetEntry("backup-manifest.json");
            if (manifestEntry is null)
            {
                return null;
            }

            using var manifestStream = manifestEntry.Open();
            var entry = await JsonSerializer.DeserializeAsync(
                manifestStream,
                CheckModsExtendedJsonSerializerContext.Default.ModBackupEntry,
                cancellationToken
            );

            if (entry is not null)
            {
                return entry with { BackupZipPath = zipFilePath };
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read backup manifest from {BackupZipPath}", zipFilePath);
            return null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
    {
        return CollectModRelativePathsCore(mod, sptPath, fileSystem);
    }

    internal static IReadOnlyList<string> CollectModRelativePathsCore(Mod mod, string sptPath, IFileSystem fs)
    {
        var fullSptPath = Path.GetFullPath(sptPath);
        var clientRoot = ModPathUtils.ResolveClientRoot(fullSptPath, fs);
        var relativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var serverModsRoot =
            Path.GetFullPath(Path.Combine(fullSptPath, "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var sptServerModsRoot =
            Path.GetFullPath(Path.Combine(fullSptPath, "SPT", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var runtimeModsRoot =
            Path.GetFullPath(Path.Combine(fullSptPath, "SPT_Runtime", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var clientPluginsRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "plugins"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var clientPatchersRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "patchers"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        void AddPath(string? rawPath)
        {
            if (
                string.IsNullOrWhiteSpace(rawPath)
                || string.Equals(rawPath, "paired", StringComparison.OrdinalIgnoreCase)
            )
            {
                return;
            }

            var normalizedRawPath = rawPath
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            var fullPath = Path.IsPathRooted(normalizedRawPath)
                ? Path.GetFullPath(normalizedRawPath)
                : Path.GetFullPath(Path.Combine(fullSptPath, normalizedRawPath));

            if (
                !fs.FileExists(fullPath)
                && Path.GetFileName(fullPath).Equals("package.json", StringComparison.OrdinalIgnoreCase)
            )
            {
                var parentDir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parentDir) && fs.DirectoryExists(parentDir))
                {
                    var parentDirWithSep =
                        Path.GetFullPath(parentDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
                    var isDedicatedSubfolder =
                        !string.Equals(parentDirWithSep, serverModsRoot, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(parentDirWithSep, sptServerModsRoot, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(parentDirWithSep, runtimeModsRoot, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(parentDirWithSep, clientPluginsRoot, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(parentDirWithSep, clientPatchersRoot, StringComparison.OrdinalIgnoreCase)
                        && (
                            parentDirWithSep.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase)
                            || parentDirWithSep.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase)
                            || parentDirWithSep.StartsWith(runtimeModsRoot, StringComparison.OrdinalIgnoreCase)
                            || parentDirWithSep.StartsWith(clientPluginsRoot, StringComparison.OrdinalIgnoreCase)
                            || parentDirWithSep.StartsWith(clientPatchersRoot, StringComparison.OrdinalIgnoreCase)
                        );
                    if (isDedicatedSubfolder)
                    {
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(parentDir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                        return;
                    }
                }
            }

            if (fs.FileExists(fullPath))
            {
                relativePaths.Add(Path.GetRelativePath(fullSptPath, fullPath));

                if (fullPath.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fullPath.Substring(serverModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        var modDir = Path.Combine(fullSptPath, "user", "mods", segments[0]);
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(modDir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                    }
                }
                else if (fullPath.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fullPath.Substring(sptServerModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        var modDir = Path.Combine(fullSptPath, "SPT", "user", "mods", segments[0]);
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(modDir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                    }
                }
                else if (fullPath.StartsWith(runtimeModsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fullPath.Substring(runtimeModsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        var modDir = Path.Combine(fullSptPath, "SPT_Runtime", "user", "mods", segments[0]);
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(modDir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                    }
                }
                else if (Path.GetFileName(fullPath).Equals("package.json", StringComparison.OrdinalIgnoreCase))
                {
                    var dir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(dir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                    }
                }
                else if (fullPath.StartsWith(clientPluginsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fullPath.Substring(clientPluginsRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        var subDir = Path.Combine(clientRoot, "BepInEx", "plugins", segments[0]);
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(subDir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                    }
                    else if (segments.Length == 1 && segments[0].EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        var stem = Path.GetFileNameWithoutExtension(segments[0]);
                        if (!string.IsNullOrWhiteSpace(stem))
                        {
                            var matchingSubdir = Path.Combine(clientRoot, "BepInEx", "plugins", stem);
                            foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(matchingSubdir, fs))
                            {
                                relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                            }

                            var stemCfg = Path.Combine(clientRoot, "BepInEx", "config", $"{stem}.cfg");
                            if (fs.FileExists(stemCfg))
                            {
                                relativePaths.Add(Path.GetRelativePath(fullSptPath, stemCfg));
                            }
                        }
                    }
                }
                else if (fullPath.StartsWith(clientPatchersRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = fullPath.Substring(clientPatchersRoot.Length);
                    var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                    {
                        var subDir = Path.Combine(clientRoot, "BepInEx", "patchers", segments[0]);
                        foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(subDir, fs))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                        }
                    }
                }
            }
            else if (fs.DirectoryExists(fullPath))
            {
                foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(fullPath, fs))
                {
                    relativePaths.Add(Path.GetRelativePath(fullSptPath, file));
                }
            }
        }

        if (mod.Local is not null)
        {
            AddPath(mod.Local.FilePath);
            AddPath(mod.Local.PairedComponentPath);

            if (!string.IsNullOrWhiteSpace(mod.Local.Guid))
            {
                var cfgPath = Path.Combine(clientRoot, "BepInEx", "config", $"{mod.Local.Guid}.cfg");
                if (fs.FileExists(cfgPath))
                {
                    relativePaths.Add(Path.GetRelativePath(fullSptPath, cfgPath));
                }
            }

            if (mod.Local.AlternateGuids != null)
            {
                foreach (var altGuid in mod.Local.AlternateGuids)
                {
                    if (!string.IsNullOrWhiteSpace(altGuid))
                    {
                        var altCfgPath = Path.Combine(clientRoot, "BepInEx", "config", $"{altGuid}.cfg");
                        if (fs.FileExists(altCfgPath))
                        {
                            relativePaths.Add(Path.GetRelativePath(fullSptPath, altCfgPath));
                        }
                    }
                }
            }
        }

        return relativePaths.ToList();
    }

    private void RemoveNewlyAddedFiles(ModBackupEntry backup, string fullSptPath, string clientRoot)
    {
        var dedicatedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var serverModsRoot =
            Path.GetFullPath(Path.Combine(fullSptPath, "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var sptServerModsRoot =
            Path.GetFullPath(Path.Combine(fullSptPath, "SPT", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var runtimeServerModsRoot =
            Path.GetFullPath(Path.Combine(fullSptPath, "SPT_Runtime", "user", "mods"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var clientPluginsRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "plugins"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var clientPatchersRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx", "patchers"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var relPath in backup.BackedUpRelativePaths)
        {
            if (string.IsNullOrWhiteSpace(relPath))
            {
                continue;
            }

            var normalizedRelPath = relPath
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            var fullBackedUpPath = Path.GetFullPath(Path.Combine(fullSptPath, normalizedRelPath));

            if (fullBackedUpPath.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var subRel = fullBackedUpPath.Substring(serverModsRoot.Length);
                var segments = subRel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    dedicatedDirs.Add(Path.Combine(fullSptPath, "user", "mods", segments[0]));
                }
            }
            else if (fullBackedUpPath.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var subRel = fullBackedUpPath.Substring(sptServerModsRoot.Length);
                var segments = subRel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    dedicatedDirs.Add(Path.Combine(fullSptPath, "SPT", "user", "mods", segments[0]));
                }
            }
            else if (fullBackedUpPath.StartsWith(runtimeServerModsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var subRel = fullBackedUpPath.Substring(runtimeServerModsRoot.Length);
                var segments = subRel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    dedicatedDirs.Add(Path.Combine(fullSptPath, "SPT_Runtime", "user", "mods", segments[0]));
                }
            }
            else if (fullBackedUpPath.StartsWith(clientPluginsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var subRel = fullBackedUpPath.Substring(clientPluginsRoot.Length);
                var segments = subRel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    dedicatedDirs.Add(Path.Combine(clientRoot, "BepInEx", "plugins", segments[0]));
                }
                else if (segments.Length == 1 && segments[0].EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    var stem = Path.GetFileNameWithoutExtension(segments[0]);
                    if (!string.IsNullOrWhiteSpace(stem))
                    {
                        var migratedSubdir = Path.Combine(clientRoot, "BepInEx", "plugins", stem);
                        if (fileSystem.DirectoryExists(migratedSubdir))
                        {
                            dedicatedDirs.Add(migratedSubdir);
                        }
                    }
                }
            }
            else if (fullBackedUpPath.StartsWith(clientPatchersRoot, StringComparison.OrdinalIgnoreCase))
            {
                var subRel = fullBackedUpPath.Substring(clientPatchersRoot.Length);
                var segments = subRel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    dedicatedDirs.Add(Path.Combine(clientRoot, "BepInEx", "patchers", segments[0]));
                }
            }
        }

        var normalizedSptRoot =
            fullSptPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalizedClientBepInExRoot =
            Path.GetFullPath(Path.Combine(clientRoot, "BepInEx"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        var backedUpFiles = backup
            .BackedUpRelativePaths.Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p =>
            {
                var normalized = p.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                return Path.GetFullPath(Path.Combine(fullSptPath, normalized));
            })
            .Where(fullPath =>
                fullPath.StartsWith(normalizedSptRoot, StringComparison.OrdinalIgnoreCase)
                || fullPath.StartsWith(normalizedClientBepInExRoot, StringComparison.OrdinalIgnoreCase)
            )
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var backedUpFile in backedUpFiles)
        {
            var dotNewPath = Path.GetFullPath(backedUpFile + ".new");
            if (
                (
                    dotNewPath.StartsWith(normalizedSptRoot, StringComparison.OrdinalIgnoreCase)
                    || dotNewPath.StartsWith(normalizedClientBepInExRoot, StringComparison.OrdinalIgnoreCase)
                ) && fileSystem.FileExists(dotNewPath)
            )
            {
                try
                {
                    fileSystem.DeleteFile(dotNewPath);
                    logger.LogInformation("Removed update diff file {FilePath} before restoring backup", dotNewPath);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to remove diff file {FilePath} during rollback", dotNewPath);
                }
            }
        }

        foreach (var dir in dedicatedDirs)
        {
            if (!fileSystem.DirectoryExists(dir) && !fileSystem.IsDirectoryReparsePoint(dir))
            {
                continue;
            }

            try
            {
                CleanNewlyAddedEntriesInDirectory(dir, backedUpFiles);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to scan directory {Directory} for newly added files during rollback",
                    dir
                );
            }
        }
    }

    private void CleanNewlyAddedEntriesInDirectory(string currentDir, HashSet<string> backedUpFiles)
    {
        if (fileSystem.IsDirectoryReparsePoint(currentDir))
        {
            try
            {
                fileSystem.DeleteDirectory(currentDir, recursive: false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to unlink directory reparse point {Directory} during rollback",
                    currentDir
                );
            }

            return;
        }

        if (!fileSystem.DirectoryExists(currentDir))
        {
            return;
        }

        foreach (var file in fileSystem.GetFiles(currentDir, "*", SearchOption.TopDirectoryOnly))
        {
            var fullFile = Path.GetFullPath(file);
            if (!backedUpFiles.Contains(fullFile) && !ArchiveLayoutAnalyzer.IsConfigFile(fullFile))
            {
                try
                {
                    fileSystem.DeleteFile(fullFile);
                    logger.LogInformation("Removed newly added file {FilePath} before restoring backup", fullFile);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to remove newly added file {FilePath} during rollback", fullFile);
                }
            }
        }

        foreach (var subDir in fileSystem.GetDirectories(currentDir))
        {
            if (fileSystem.IsDirectoryReparsePoint(subDir))
            {
                try
                {
                    fileSystem.DeleteDirectory(subDir, recursive: false);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(
                        ex,
                        "Failed to unlink subdirectory reparse point {Directory} during rollback",
                        subDir
                    );
                }

                continue;
            }

            CleanNewlyAddedEntriesInDirectory(subDir, backedUpFiles);
        }

        if (
            fileSystem.DirectoryExists(currentDir)
            && fileSystem.GetFiles(currentDir, "*", SearchOption.TopDirectoryOnly).Length == 0
            && fileSystem.GetDirectories(currentDir).Length == 0
        )
        {
            try
            {
                fileSystem.DeleteDirectory(currentDir, recursive: false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete empty directory {Directory} during rollback", currentDir);
            }
        }
    }

    private async Task PruneOlderBackupsAsync(
        string modName,
        int? apiModId,
        string? sptPath,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var allBackups = await GetBackupsAsync(null, sptPath: null, cancellationToken);
            var existingBackups = allBackups
                .Where(b =>
                    (
                        string.IsNullOrWhiteSpace(sptPath)
                            ? string.IsNullOrWhiteSpace(b.SptPath)
                            : (
                                !string.IsNullOrWhiteSpace(b.SptPath)
                                && ModPathUtils.ArePathsEquivalent(b.SptPath, sptPath)
                            )
                    )
                    && (
                        apiModId.HasValue
                            ? (
                                b.ApiModId == apiModId.Value
                                || (
                                    !b.ApiModId.HasValue
                                    && string.Equals(b.ModName, modName, StringComparison.OrdinalIgnoreCase)
                                )
                            )
                            : string.Equals(b.ModName, modName, StringComparison.OrdinalIgnoreCase)
                    )
                )
                .ToList();

            var toPrune = existingBackups.OrderByDescending(b => b.CreatedAtUtc).Skip(MaxBackupsPerMod).ToList();

            foreach (var oldBackup in toPrune)
            {
                try
                {
                    if (fileSystem.FileExists(oldBackup.BackupZipPath))
                    {
                        fileSystem.DeleteFile(oldBackup.BackupZipPath);
                        logger.LogInformation(
                            "Pruned older backup {BackupZipPath} for mod {ModName}",
                            oldBackup.BackupZipPath,
                            modName
                        );
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(
                        ex,
                        "Failed to delete pruned backup file {BackupZipPath}",
                        oldBackup.BackupZipPath
                    );
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to prune older backups for mod {ModName}", modName);
        }
    }

    private void DeleteBackupFileIfExists(string zipFilePath)
    {
        if (fileSystem.FileExists(zipFilePath))
        {
            try
            {
                fileSystem.DeleteFile(zipFilePath);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete backup file {BackupZipPath} after failure", zipFilePath);
            }
        }
    }

    private static string SanitizePathPart(string value)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (Array.IndexOf(invalidChars, ch) >= 0 || char.IsWhiteSpace(ch))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.Length > 0 ? builder.ToString() : "unknown";
    }
}
