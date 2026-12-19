using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// Service responsible for downloading, extracting, verifying, and deploying mod updates.
/// </summary>
public sealed class ModInstallerService(
    IModArchiveDownloader archiveDownloader,
    IArchiveLayoutAnalyzer layoutAnalyzer,
    IModBackupService backupService,
    IModScannerService scannerService,
    IProcessRunner processRunner,
    IOptions<AppPaths> appPaths,
    ILogger<ModInstallerService>? logger = null,
    IPluginScanCache? pluginScanCache = null,
    IFileSystem? fileSystem = null
) : IModInstallerService
{
    private readonly ILogger<ModInstallerService> _logger = logger ?? NullLogger<ModInstallerService>.Instance;
    private readonly IFileSystem _fileSystem = fileSystem ?? new FileSystem();

    internal const int DefaultMaxArchiveEntries = 10_000;
    internal const long DefaultMaxExtractedBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxCapturedProcessOutputChars = 8192;
    private const int MaxListingLineChars = 32_768;

    private enum PreValidationStatus
    {
        Passed,
        ToolUnavailableOrFailed,
        ArchiveRejected,
    }

    private readonly record struct PreValidationOutcome(PreValidationStatus Status, string? ErrorMessage);

    internal int MaxArchiveEntries { get; init; } = DefaultMaxArchiveEntries;
    internal long MaxExtractedBytes { get; init; } = DefaultMaxExtractedBytes;
    internal TimeSpan ExternalExtractionTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    public async Task<ModInstallResult> InstallModUpdateAsync(
        Mod mod,
        string sptPath,
        ModInstallOptions options,
        CancellationToken cancellationToken = default
    )
    {
        sptPath = CheckModsExtended.Services.Utils.ModPathUtils.TrimTrailingSeparators(sptPath);
        cancellationToken.ThrowIfCancellationRequested();

        var resolvedTargetVersion = mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion ?? string.Empty;
        var downloadUrl = mod.Update.DownloadLink;
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return new ModInstallResult(
                mod.DisplayName,
                mod.Api.ApiModId,
                mod.Local.LocalVersion,
                resolvedTargetVersion,
                Success: false,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: "No download link available for mod update.",
                BackupPath: null,
                ConfigNotices: []
            );
        }

        var workDir = Path.Combine(appPaths.Value.AppDataDirectory, "staging", Guid.NewGuid().ToString("N"));
        var downloadDir = Path.Combine(workDir, "download");
        var extractDir = Path.Combine(workDir, "extract");

        _fileSystem.CreateDirectory(downloadDir);
        _fileSystem.CreateDirectory(extractDir);

        ModBackupEntry? backupEntry = null;
        string? backupPath = null;
        var configNotices = new List<ConfigDiffNotice>();
        var diskMutated = false;

        try
        {
            var downloadResult = await archiveDownloader.DownloadArchiveAsync(
                downloadUrl,
                downloadDir,
                cancellationToken
            );

            if (!downloadResult.IsT0)
            {
                var errorMsg = downloadResult.Match(
                    _ => string.Empty,
                    unsupported => $"Unsupported download host: {unsupported.Reason}",
                    corrupt => $"Corrupt archive: {corrupt.Reason}",
                    apiError => $"Download failed: {apiError.Message}"
                );

                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: false,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: errorMsg,
                    BackupPath: null,
                    ConfigNotices: []
                );
            }

            var downloadedArchive = downloadResult.AsT0;

            var extractionOutcome = await ExtractArchiveSafelyAsync(downloadedArchive, extractDir, cancellationToken);

            if (!extractionOutcome.Success)
            {
                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: false,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: extractionOutcome.ErrorMessage,
                    BackupPath: null,
                    ConfigNotices: []
                );
            }

            var layoutResult = layoutAnalyzer.AnalyzeStagingDirectory(
                mod,
                sptPath,
                extractDir,
                options.ComponentFilter
            );

            if (!layoutResult.IsT0)
            {
                var layoutErrorMsg = layoutResult.Match(
                    _ => string.Empty,
                    ambiguous => $"Ambiguous archive layout: {ambiguous.Reason}",
                    corrupt => $"Corrupt archive: {corrupt.Reason}"
                );

                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: false,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: layoutErrorMsg,
                    BackupPath: null,
                    ConfigNotices: []
                );
            }

            var plan = layoutResult.AsT0;

            if (plan.Actions.Count == 0)
            {
                if (options.DryRun)
                {
                    return new ModInstallResult(
                        mod.DisplayName,
                        mod.Api.ApiModId,
                        mod.Local.LocalVersion,
                        resolvedTargetVersion,
                        Success: true,
                        RolledBack: false,
                        AuthorUnbumpedVersionWarning: false,
                        ErrorMessage: null,
                        BackupPath: null,
                        ConfigNotices: [],
                        PlannedActions: [],
                        TargetDirectoriesToClean: []
                    );
                }

                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: false,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: $"Archive contains no files matching component filter '{options.ComponentFilter}'.",
                    BackupPath: null,
                    ConfigNotices: []
                );
            }

            // Dry-Run evaluation
            if (options.DryRun)
            {
                var dryRunNotices = ComputeConfigNotices(plan, extractDir, sptPath);
                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: true,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: null,
                    BackupPath: null,
                    ConfigNotices: dryRunNotices,
                    PlannedActions: plan.Actions,
                    TargetDirectoriesToClean: plan.TargetDirectoriesToClean
                );
            }

            // Pre-flight exclusive lock verification before creating/pruning backups or mutating disk
            if (
                !TryVerifyTargetFilesUnlocked(
                    mod,
                    plan,
                    sptPath,
                    options.KeepExtraFiles,
                    cancellationToken,
                    out var lockErrorMessage
                )
            )
            {
                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: false,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: lockErrorMessage,
                    BackupPath: null,
                    ConfigNotices: [],
                    PlannedActions: plan.Actions,
                    TargetDirectoriesToClean: plan.TargetDirectoriesToClean
                );
            }

            // Real execution: 1. Backup
            if (options.CreateBackup)
            {
                var relativePathsToBackup = CollectRelativePathsToBackup(mod, plan, sptPath);
                var backupResult = await backupService.CreateBackupAsync(
                    mod,
                    sptPath,
                    relativePathsToBackup,
                    cancellationToken
                );

                if (!backupResult.IsT0)
                {
                    return new ModInstallResult(
                        mod.DisplayName,
                        mod.Api.ApiModId,
                        mod.Local.LocalVersion,
                        resolvedTargetVersion,
                        Success: false,
                        RolledBack: false,
                        AuthorUnbumpedVersionWarning: false,
                        ErrorMessage: $"Backup failed: {backupResult.AsT1.Message}",
                        BackupPath: null,
                        ConfigNotices: [],
                        PlannedActions: plan.Actions,
                        TargetDirectoriesToClean: plan.TargetDirectoriesToClean
                    );
                }

                backupEntry = backupResult.AsT0;
                backupPath = backupEntry.BackupZipPath;
            }

            // 2. Clean target directories
            diskMutated = true;
            if (!options.KeepExtraFiles)
            {
                foreach (var dir in plan.TargetDirectoriesToClean)
                {
                    CleanDirectoryPreservingConfigs(dir);
                }

                CleanStaleLooseComponentFiles(mod, plan, sptPath);
            }

            // 3. Deploy planned file actions
            foreach (var action in plan.Actions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourceFile = Path.Combine(extractDir, action.SourceRelativePath);
                var destFile = action.TargetAbsolutePath;

                var parentDir = Path.GetDirectoryName(destFile);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    _fileSystem.CreateDirectory(parentDir);
                }

                if (action.IsConfigFile && _fileSystem.FileExists(destFile))
                {
                    if (AreFilesByteIdentical(sourceFile, destFile))
                    {
                        continue;
                    }

                    var dotNewFile = destFile + ".new";
                    await CopyFileAsync(sourceFile, dotNewFile, cancellationToken);

                    var addedKeys = ExtractAddedConfigKeys(destFile, sourceFile);
                    var relConfig = Path.GetRelativePath(sptPath, destFile);
                    var relDotNew = Path.GetRelativePath(sptPath, dotNewFile);

                    configNotices.Add(new ConfigDiffNotice(relConfig, relDotNew, addedKeys));
                }
                else
                {
                    await CopyFileAsync(sourceFile, destFile, cancellationToken);
                }
            }

            // 4. Verification: Re-scan SPT installation
            pluginScanCache?.Clear();
            var (serverMods, clientMods) = await scannerService.ScanAllModsAsync(sptPath, cancellationToken);
            var allScannedMods = serverMods.Concat(clientMods).ToList();
            var detectedMods = FindMatchingMods(mod, allScannedMods);

            if (detectedMods.Count == 0)
            {
                _logger.LogWarning(
                    "Mod {ModName} was not detected by scanner after update deployment. Initiating rollback.",
                    mod.DisplayName
                );

                if (options.CreateBackup && backupEntry is not null)
                {
                    var restoreResult = await backupService.RestoreBackupAsync(backupEntry, sptPath, cancellationToken);
                    var errorMessage = restoreResult.IsT0
                        ? "Mod was not detected by scanner after installation and was rolled back."
                        : $"Mod was not detected by scanner after installation and rollback failed: {restoreResult.AsT1.Message}";
                    return new ModInstallResult(
                        mod.DisplayName,
                        mod.Api.ApiModId,
                        mod.Local.LocalVersion,
                        resolvedTargetVersion,
                        Success: false,
                        RolledBack: restoreResult.IsT0,
                        AuthorUnbumpedVersionWarning: false,
                        ErrorMessage: errorMessage,
                        BackupPath: backupPath,
                        ConfigNotices: configNotices,
                        PlannedActions: plan.Actions,
                        TargetDirectoriesToClean: plan.TargetDirectoriesToClean
                    );
                }

                return new ModInstallResult(
                    mod.DisplayName,
                    mod.Api.ApiModId,
                    mod.Local.LocalVersion,
                    resolvedTargetVersion,
                    Success: false,
                    RolledBack: false,
                    AuthorUnbumpedVersionWarning: false,
                    ErrorMessage: "Mod was not detected by scanner after installation.",
                    BackupPath: backupPath,
                    ConfigNotices: configNotices,
                    PlannedActions: plan.Actions,
                    TargetDirectoriesToClean: plan.TargetDirectoriesToClean
                );
            }

            var targetVersion = resolvedTargetVersion.Trim();
            bool authorUnbumpedVersionWarning = false;
            if (!string.IsNullOrWhiteSpace(targetVersion))
            {
                bool anyMatchedExpectedVersion = detectedMods.Any(d =>
                    SemVer.AreVersionsEquivalent(d.Local.LocalVersion, targetVersion)
                );

                if (!anyMatchedExpectedVersion)
                {
                    authorUnbumpedVersionWarning = true;
                }
            }

            return new ModInstallResult(
                mod.DisplayName,
                mod.Api.ApiModId,
                mod.Local.LocalVersion,
                targetVersion,
                Success: true,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: authorUnbumpedVersionWarning,
                ErrorMessage: null,
                BackupPath: backupPath,
                ConfigNotices: configNotices,
                PlannedActions: plan.Actions,
                TargetDirectoriesToClean: plan.TargetDirectoriesToClean
            );
        }
        catch (OperationCanceledException)
        {
            if (diskMutated && backupEntry is not null)
            {
                try
                {
                    await backupService.RestoreBackupAsync(backupEntry, sptPath, CancellationToken.None);
                }
                catch (Exception restoreEx)
                {
                    _logger.LogError(restoreEx, "Rollback failed on cancellation for mod {ModName}", mod.DisplayName);
                }
            }

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Installation failed for mod {ModName}", mod.DisplayName);

            if (options.CreateBackup && backupEntry is not null)
            {
                try
                {
                    var restoreResult = await backupService.RestoreBackupAsync(
                        backupEntry,
                        sptPath,
                        CancellationToken.None
                    );
                    return new ModInstallResult(
                        mod.DisplayName,
                        mod.Api.ApiModId,
                        mod.Local.LocalVersion,
                        resolvedTargetVersion,
                        Success: false,
                        RolledBack: restoreResult.IsT0,
                        AuthorUnbumpedVersionWarning: false,
                        ErrorMessage: ex.Message,
                        BackupPath: backupPath,
                        ConfigNotices: []
                    );
                }
                catch (Exception restoreEx)
                {
                    _logger.LogError(restoreEx, "Rollback failed for mod {ModName}", mod.DisplayName);
                    return new ModInstallResult(
                        mod.DisplayName,
                        mod.Api.ApiModId,
                        mod.Local.LocalVersion,
                        resolvedTargetVersion,
                        Success: false,
                        RolledBack: false,
                        AuthorUnbumpedVersionWarning: false,
                        ErrorMessage: $"Installation failed ({ex.Message}) and rollback failed ({restoreEx.Message}).",
                        BackupPath: backupPath,
                        ConfigNotices: []
                    );
                }
            }

            return new ModInstallResult(
                mod.DisplayName,
                mod.Api.ApiModId,
                mod.Local.LocalVersion,
                resolvedTargetVersion,
                Success: false,
                RolledBack: false,
                AuthorUnbumpedVersionWarning: false,
                ErrorMessage: ex.Message,
                BackupPath: backupPath,
                ConfigNotices: []
            );
        }
        finally
        {
            try
            {
                if (_fileSystem.DirectoryExists(workDir))
                {
                    _fileSystem.DeleteDirectory(workDir, true);
                }
            }
            catch (Exception cleanupEx)
            {
                _logger.LogDebug(cleanupEx, "Failed to clean staging directory: {WorkDir}", workDir);
            }
        }
    }

    private async Task<(bool Success, string? ErrorMessage)> ExtractArchiveSafelyAsync(
        DownloadedArchive archive,
        string destinationDirectory,
        CancellationToken cancellationToken
    )
    {
        var isZip =
            archive.Format == ArchiveFormat.Zip
            || archive.FilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        if (isZip)
        {
            return await ExtractZipSafelyAsync(archive.FilePath, destinationDirectory, cancellationToken);
        }

        var isSevenZipOrRar =
            archive.Format == ArchiveFormat.SevenZip
            || archive.Format == ArchiveFormat.Rar
            || archive.FilePath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
            || archive.FilePath.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);

        if (isSevenZipOrRar)
        {
            return await ExtractTarSafelyAsync(archive.FilePath, destinationDirectory, cancellationToken);
        }

        return (false, "Unrecognized or unsupported archive container format.");
    }

    private async Task<(bool Success, string? ErrorMessage)> ExtractZipSafelyAsync(
        string archivePath,
        string destinationDirectory,
        CancellationToken cancellationToken
    )
    {
        const int UnixFileTypeMask = 0xF000;
        const int UnixSymlinkType = 0xA000;

        cancellationToken.ThrowIfCancellationRequested();

        var destFull =
            Path.GetFullPath(destinationDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        try
        {
            using (var zipStream = _fileSystem.OpenRead(archivePath))
            using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > MaxArchiveEntries)
                {
                    return (
                        false,
                        $"Archive entry count ({zip.Entries.Count}) exceeds maximum allowed limit ({MaxArchiveEntries})."
                    );
                }

                var plannedEntries = new List<(ZipArchiveEntry Entry, string TargetPath, bool IsDirectory)>(
                    zip.Entries.Count
                );
                long declaredBytes = 0;

                foreach (var entry in zip.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (((entry.ExternalAttributes >> 16) & UnixFileTypeMask) == UnixSymlinkType)
                    {
                        return (false, $"Archive contains unsupported symbolic link: {entry.FullName}");
                    }

                    if (entry.Length > 0)
                    {
                        if (entry.Length > MaxExtractedBytes - declaredBytes)
                        {
                            return (
                                false,
                                $"Archive uncompressed size exceeds maximum allowed limit ({MaxExtractedBytes} bytes)."
                            );
                        }

                        declaredBytes += entry.Length;
                    }

                    var normalizedName = entry.FullName.Replace('\\', '/');
                    var isDirectory = normalizedName.EndsWith('/');
                    var trimmedName = normalizedName.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                    var targetPath = Path.GetFullPath(Path.Combine(destFull, trimmedName));

                    if (
                        !targetPath.StartsWith(destFull, pathComparison)
                        && !string.Equals(
                            targetPath.TrimEnd(Path.DirectorySeparatorChar),
                            destFull.TrimEnd(Path.DirectorySeparatorChar),
                            pathComparison
                        )
                    )
                    {
                        return (false, $"Archive contains entry with Zip-Slip path traversal: {entry.FullName}");
                    }

                    plannedEntries.Add((entry, targetPath, isDirectory));
                }

                var copyBuffer = new byte[81920];
                long totalExtractedBytes = 0;

                foreach (var (entry, targetPath, isDirectory) in plannedEntries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (isDirectory)
                    {
                        _fileSystem.CreateDirectory(targetPath);
                        continue;
                    }

                    var parentDir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        _fileSystem.CreateDirectory(parentDir);
                    }

                    await using var entryStream = entry.Open();
                    await using var destStream = _fileSystem.Open(
                        targetPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None
                    );

                    while (true)
                    {
                        var read = await entryStream.ReadAsync(copyBuffer, cancellationToken);
                        if (read == 0)
                        {
                            break;
                        }

                        totalExtractedBytes += read;
                        if (totalExtractedBytes > MaxExtractedBytes)
                        {
                            return (
                                false,
                                $"Extracted archive size exceeds maximum allowed limit ({MaxExtractedBytes} bytes)."
                            );
                        }

                        await destStream.WriteAsync(copyBuffer.AsMemory(0, read), cancellationToken);
                    }
                }
            }

            return (true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, $"Zip extraction failed: {ex.Message}");
        }
    }

    private async Task<(bool Success, string? ErrorMessage)> ExtractTarSafelyAsync(
        string archivePath,
        string destinationDirectory,
        CancellationToken cancellationToken
    )
    {
        var destFull =
            Path.GetFullPath(destinationDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var candidates = OperatingSystem.IsLinux()
            ? new (string FileName, bool IsSevenZip)[]
            {
                ("bsdtar", false),
                ("7z", true),
                ("7zz", true),
                ("tar", false),
            }
            : new (string FileName, bool IsSevenZip)[]
            {
                ("tar", false),
                ("bsdtar", false),
                ("7z", true),
                ("7zz", true),
            };

        var extracted = false;
        string? lastError = null;

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var preValidation = await PreValidateExternalArchiveAsync(
                candidate.FileName,
                candidate.IsSevenZip,
                archivePath,
                destFull,
                pathComparison,
                cancellationToken
            );

            if (preValidation.Status == PreValidationStatus.ArchiveRejected)
            {
                return (false, preValidation.ErrorMessage);
            }

            if (preValidation.Status == PreValidationStatus.ToolUnavailableOrFailed)
            {
                if (!string.IsNullOrWhiteSpace(preValidation.ErrorMessage))
                {
                    lastError = preValidation.ErrorMessage;
                }

                continue;
            }

            if (_fileSystem.DirectoryExists(destinationDirectory))
            {
                _fileSystem.DeleteDirectory(destinationDirectory, true);
            }

            _fileSystem.CreateDirectory(destinationDirectory);

            var startInfo = new ProcessStartInfo
            {
                FileName = candidate.FileName,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            if (candidate.IsSevenZip)
            {
                startInfo.ArgumentList.Add("x");
                startInfo.ArgumentList.Add($"-o{destinationDirectory}");
                startInfo.ArgumentList.Add("-y");
                startInfo.ArgumentList.Add("-p");
                startInfo.ArgumentList.Add("--");
                startInfo.ArgumentList.Add(archivePath);
            }
            else
            {
                startInfo.ArgumentList.Add("-xf");
                startInfo.ArgumentList.Add(archivePath);
                startInfo.ArgumentList.Add("-C");
                startInfo.ArgumentList.Add(destinationDirectory);
            }

            Process? process;
            try
            {
                process = processRunner.Start(startInfo);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                continue;
            }

            if (process is null)
            {
                continue;
            }

            using (process)
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutCts.CancelAfter(ExternalExtractionTimeout);

                CloseStandardInputBestEffort(process, candidate.FileName);

                try
                {
                    var stdoutTask = DrainStreamCappedAsync(
                        process.StandardOutput,
                        maxCapturedChars: 0,
                        timeoutCts.Token
                    );
                    var stderrTask = DrainStreamCappedAsync(
                        process.StandardError,
                        MaxCapturedProcessOutputChars,
                        timeoutCts.Token
                    );

                    await Task.WhenAll(process.WaitForExitAsync(timeoutCts.Token), stdoutTask, stderrTask);

                    if (process.ExitCode == 0)
                    {
                        extracted = true;
                        break;
                    }

                    var err = await stderrTask;
                    lastError = $"{candidate.FileName} extraction exited with code {process.ExitCode}: {err}";
                }
                catch (OperationCanceledException)
                {
                    await TerminateProcessSafelyAsync(process, candidate.FileName);

                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }

                    return (
                        false,
                        $"Archive extraction via {candidate.FileName} timed out after {ExternalExtractionTimeout.TotalSeconds:0.#} seconds."
                    );
                }
            }
        }

        if (!extracted)
        {
            var hint = OperatingSystem.IsLinux()
                ? " On Linux, install 'libarchive-tools' (bsdtar) or '7zip' (7z) to extract .7z and .rar archives."
                : string.Empty;
            return (false, (lastError ?? "Could not start archive extraction process (tar/bsdtar/7z).") + hint);
        }

        var rootInfo = new DirectoryInfo(destinationDirectory);
        if (!rootInfo.Exists)
        {
            if (_fileSystem.DirectoryExists(destinationDirectory))
            {
                foreach (var file in _fileSystem.GetFiles(destinationDirectory, "*", SearchOption.AllDirectories))
                {
                    var full = Path.GetFullPath(file);
                    if (!full.StartsWith(destFull, pathComparison))
                    {
                        return (false, $"Extracted file escaped staging destination: {file}");
                    }
                }
            }

            return (true, null);
        }

        if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0 || rootInfo.LinkTarget is not null)
        {
            return (false, $"Archive contains unsupported symbolic link: {destinationDirectory}");
        }

        var directoryQueue = new Queue<DirectoryInfo>();
        directoryQueue.Enqueue(rootInfo);
        var extractedEntryCount = 0;
        long extractedTotalBytes = 0;

        while (directoryQueue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = directoryQueue.Dequeue();

            foreach (var entry in currentDir.EnumerateFileSystemInfos())
            {
                extractedEntryCount++;
                if (extractedEntryCount > MaxArchiveEntries)
                {
                    return (false, $"Archive entry count exceeds maximum allowed limit ({MaxArchiveEntries}).");
                }

                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null)
                {
                    return (
                        false,
                        $"Archive contains unsupported symbolic link: {Path.GetRelativePath(destinationDirectory, entry.FullName)}"
                    );
                }

                var fullPath = Path.GetFullPath(entry.FullName);
                if (!fullPath.StartsWith(destFull, pathComparison))
                {
                    return (false, $"Extracted file escaped staging destination: {entry.FullName}");
                }

                if (entry is DirectoryInfo subDir)
                {
                    directoryQueue.Enqueue(subDir);
                }
                else if (entry is FileInfo fileInfo)
                {
                    extractedTotalBytes += fileInfo.Length;
                    if (extractedTotalBytes > MaxExtractedBytes)
                    {
                        return (
                            false,
                            $"Extracted archive size exceeds maximum allowed limit ({MaxExtractedBytes} bytes)."
                        );
                    }
                }
            }
        }

        return (true, null);
    }

    private async Task<PreValidationOutcome> PreValidateExternalArchiveAsync(
        string fileName,
        bool isSevenZip,
        string archivePath,
        string destFull,
        StringComparison pathComparison,
        CancellationToken cancellationToken
    )
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (isSevenZip)
        {
            startInfo.ArgumentList.Add("l");
            startInfo.ArgumentList.Add("-slt");
            startInfo.ArgumentList.Add("-y");
            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add(archivePath);
        }
        else
        {
            startInfo.ArgumentList.Add("-t");
            startInfo.ArgumentList.Add("-v");
            startInfo.ArgumentList.Add("-f");
            startInfo.ArgumentList.Add(archivePath);
        }

        Process? process;
        try
        {
            process = processRunner.Start(startInfo);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new PreValidationOutcome(PreValidationStatus.ToolUnavailableOrFailed, null);
        }

        if (process is null)
        {
            return new PreValidationOutcome(PreValidationStatus.ToolUnavailableOrFailed, null);
        }

        using (process)
        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeoutCts.CancelAfter(ExternalExtractionTimeout);
            CloseStandardInputBestEffort(process, fileName);

            try
            {
                var stderrTask = DrainStreamCappedAsync(
                    process.StandardError,
                    MaxCapturedProcessOutputChars,
                    timeoutCts.Token
                );

                var entryCount = 0;
                long declaredBytes = 0;
                var sawSevenZipDelimiter = false;
                string? currentSevenZipPath = null;
                long currentSevenZipSize = 0;
                var currentSevenZipSizeInvalid = false;
                var currentSevenZipSymlink = false;
                var tarFormatUnrecognized = false;

                string? ProcessLine(string rawLine)
                {
                    if (isSevenZip)
                    {
                        var trimmed = rawLine.Trim();
                        if (!sawSevenZipDelimiter)
                        {
                            if (string.Equals(trimmed, "----------", StringComparison.Ordinal))
                            {
                                sawSevenZipDelimiter = true;
                            }

                            return null;
                        }

                        if (trimmed.Length == 0)
                        {
                            return FlushSevenZipBlock();
                        }

                        if (rawLine.StartsWith("Path = ", StringComparison.Ordinal))
                        {
                            currentSevenZipPath = rawLine["Path = ".Length..];
                        }
                        else if (rawLine.StartsWith("Size = ", StringComparison.Ordinal))
                        {
                            var sizeText = rawLine["Size = ".Length..].Trim();
                            if (sizeText.Length > 0)
                            {
                                if (
                                    !long.TryParse(
                                        sizeText,
                                        NumberStyles.None,
                                        CultureInfo.InvariantCulture,
                                        out currentSevenZipSize
                                    )
                                )
                                {
                                    currentSevenZipSizeInvalid = true;
                                }
                            }
                        }
                        else if (
                            rawLine.StartsWith("Symbolic Link = ", StringComparison.Ordinal)
                            && !string.IsNullOrWhiteSpace(rawLine["Symbolic Link = ".Length..])
                        )
                        {
                            currentSevenZipSymlink = true;
                        }
                        else if (
                            rawLine.StartsWith("Hard Link = ", StringComparison.Ordinal)
                            && !string.IsNullOrWhiteSpace(rawLine["Hard Link = ".Length..])
                        )
                        {
                            currentSevenZipSymlink = true;
                        }
                        else if (rawLine.StartsWith("Attributes = ", StringComparison.Ordinal))
                        {
                            var attrText = rawLine["Attributes = ".Length..];
                            if (
                                attrText.Contains('L', StringComparison.Ordinal)
                                || attrText.Contains('l', StringComparison.Ordinal)
                            )
                            {
                                currentSevenZipSymlink = true;
                            }
                        }
                        else if (rawLine.StartsWith("Mode = ", StringComparison.Ordinal))
                        {
                            var modeText = rawLine["Mode = ".Length..].TrimStart();
                            if (modeText.Length > 0 && modeText[0] is 'l' or 'L' or 'h' or 'c' or 'b' or 'p' or 's')
                            {
                                currentSevenZipSymlink = true;
                            }
                        }

                        return null;
                    }

                    if (string.IsNullOrWhiteSpace(rawLine))
                    {
                        return null;
                    }

                    if (!TryParseTarTvfLine(rawLine, out var tarPath, out var tarSize, out var tarSymlink))
                    {
                        tarFormatUnrecognized = true;
                        return null;
                    }

                    return ValidateListedArchiveEntry(
                        tarPath,
                        tarSize,
                        tarSymlink,
                        ref entryCount,
                        ref declaredBytes,
                        destFull,
                        pathComparison
                    );
                }

                string? FlushSevenZipBlock()
                {
                    if (currentSevenZipPath is null)
                    {
                        currentSevenZipSize = 0;
                        currentSevenZipSizeInvalid = false;
                        currentSevenZipSymlink = false;
                        return null;
                    }

                    var path = currentSevenZipPath;
                    var size = currentSevenZipSizeInvalid ? -1 : currentSevenZipSize;
                    var isLink = currentSevenZipSymlink;

                    currentSevenZipPath = null;
                    currentSevenZipSize = 0;
                    currentSevenZipSizeInvalid = false;
                    currentSevenZipSymlink = false;

                    return ValidateListedArchiveEntry(
                        path,
                        size,
                        isLink,
                        ref entryCount,
                        ref declaredBytes,
                        destFull,
                        pathComparison
                    );
                }

                var chunk = new char[4096];
                var lineBuffer = new StringBuilder();

                while (true)
                {
                    var read = await process.StandardOutput.ReadAsync(chunk.AsMemory(), timeoutCts.Token);
                    if (read == 0)
                    {
                        break;
                    }

                    for (var i = 0; i < read; i++)
                    {
                        var ch = chunk[i];
                        if (ch == '\n')
                        {
                            if (lineBuffer.Length > 0 && lineBuffer[^1] == '\r')
                            {
                                lineBuffer.Length--;
                            }

                            var currentLine = lineBuffer.ToString();
                            lineBuffer.Clear();

                            var lineRejection = ProcessLine(currentLine);
                            if (lineRejection is not null)
                            {
                                await TerminateProcessSafelyAsync(process, fileName);
                                return new PreValidationOutcome(PreValidationStatus.ArchiveRejected, lineRejection);
                            }
                        }
                        else
                        {
                            if (lineBuffer.Length >= MaxListingLineChars)
                            {
                                await TerminateProcessSafelyAsync(process, fileName);
                                return new PreValidationOutcome(
                                    PreValidationStatus.ArchiveRejected,
                                    "Archive listing line exceeds maximum allowed length."
                                );
                            }

                            lineBuffer.Append(ch);
                        }
                    }
                }

                if (lineBuffer.Length > 0)
                {
                    if (lineBuffer[^1] == '\r')
                    {
                        lineBuffer.Length--;
                    }

                    var tailRejection = ProcessLine(lineBuffer.ToString());
                    if (tailRejection is not null)
                    {
                        await TerminateProcessSafelyAsync(process, fileName);
                        return new PreValidationOutcome(PreValidationStatus.ArchiveRejected, tailRejection);
                    }
                }

                if (isSevenZip && sawSevenZipDelimiter)
                {
                    var finalBlockRejection = FlushSevenZipBlock();
                    if (finalBlockRejection is not null)
                    {
                        await TerminateProcessSafelyAsync(process, fileName);
                        return new PreValidationOutcome(PreValidationStatus.ArchiveRejected, finalBlockRejection);
                    }
                }

                await Task.WhenAll(process.WaitForExitAsync(timeoutCts.Token), stderrTask);

                if (process.ExitCode != 0)
                {
                    var err = await stderrTask;
                    return new PreValidationOutcome(
                        PreValidationStatus.ToolUnavailableOrFailed,
                        $"{fileName} listing exited with code {process.ExitCode}: {err}"
                    );
                }

                if (isSevenZip && !sawSevenZipDelimiter)
                {
                    return new PreValidationOutcome(
                        PreValidationStatus.ToolUnavailableOrFailed,
                        $"{fileName} listing output did not contain expected entry table."
                    );
                }

                if (!isSevenZip && tarFormatUnrecognized)
                {
                    return new PreValidationOutcome(
                        PreValidationStatus.ToolUnavailableOrFailed,
                        $"{fileName} listing output format was unrecognized."
                    );
                }

                return new PreValidationOutcome(PreValidationStatus.Passed, null);
            }
            catch (OperationCanceledException)
            {
                await TerminateProcessSafelyAsync(process, fileName);

                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return new PreValidationOutcome(
                    PreValidationStatus.ArchiveRejected,
                    $"Archive inspection via {fileName} timed out after {ExternalExtractionTimeout.TotalSeconds:0.#} seconds."
                );
            }
        }
    }

    private string? ValidateListedArchiveEntry(
        string rawEntryPath,
        long entrySize,
        bool isSymlink,
        ref int entryCount,
        ref long declaredBytes,
        string destFull,
        StringComparison pathComparison
    )
    {
        entryCount++;
        if (entryCount > MaxArchiveEntries)
        {
            return $"Archive entry count exceeds maximum allowed limit ({MaxArchiveEntries}).";
        }

        if (isSymlink)
        {
            return $"Archive contains unsupported symbolic link: {rawEntryPath}";
        }

        if (string.IsNullOrWhiteSpace(rawEntryPath))
        {
            return "Archive contains entry with invalid empty path.";
        }

        var normalized = rawEntryPath.Replace('\\', '/');
        if (
            normalized.StartsWith('/')
            || normalized.Contains(':', StringComparison.Ordinal)
            || normalized.Contains('\0', StringComparison.Ordinal)
            || SecurityHelper.ContainsTraversalSegment(normalized)
        )
        {
            return $"Archive contains entry with Zip-Slip path traversal: {rawEntryPath}";
        }

        string targetPath;
        try
        {
            var relativeOsPath = normalized.Replace('/', Path.DirectorySeparatorChar);
            targetPath = Path.GetFullPath(Path.Combine(destFull, relativeOsPath));
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return $"Archive contains entry with Zip-Slip path traversal: {rawEntryPath}";
        }

        if (
            !targetPath.StartsWith(destFull, pathComparison)
            && !string.Equals(
                targetPath.TrimEnd(Path.DirectorySeparatorChar),
                destFull.TrimEnd(Path.DirectorySeparatorChar),
                pathComparison
            )
        )
        {
            return $"Archive contains entry with Zip-Slip path traversal: {rawEntryPath}";
        }

        if (entrySize < 0 || entrySize > MaxExtractedBytes - declaredBytes)
        {
            return $"Archive uncompressed size exceeds maximum allowed limit ({MaxExtractedBytes} bytes).";
        }

        declaredBytes += entrySize;
        return null;
    }

    private static bool TryParseTarTvfLine(string line, out string entryPath, out long entrySize, out bool isSymlink)
    {
        entryPath = string.Empty;
        entrySize = 0;
        isSymlink = false;

        var pos = 0;
        if (!TryReadWhitespaceToken(line, ref pos, out var modeToken) || modeToken.Length < 10)
        {
            return false;
        }

        var typeChar = modeToken[0];
        if (typeChar is not ('-' or 'd' or 'l' or 'h' or 'c' or 'b' or 'p' or 's'))
        {
            return false;
        }

        isSymlink = typeChar != '-' && typeChar != 'd';

        if (!TryReadWhitespaceToken(line, ref pos, out var token1))
        {
            return false;
        }

        if (token1.Contains('/', StringComparison.Ordinal))
        {
            if (
                !TryReadWhitespaceToken(line, ref pos, out var gnuSizeToken)
                || !long.TryParse(gnuSizeToken, NumberStyles.None, CultureInfo.InvariantCulture, out entrySize)
                || !TryReadWhitespaceToken(line, ref pos, out _)
                || !TryReadWhitespaceToken(line, ref pos, out _)
                || pos >= line.Length
                || !char.IsWhiteSpace(line[pos])
            )
            {
                return false;
            }

            pos++;
            entryPath = ExtractTarEntryPath(line[pos..], isSymlink);
            return entryPath.Length > 0;
        }

        if (!int.TryParse(token1, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        if (
            !TryReadWhitespaceToken(line, ref pos, out _)
            || !TryReadWhitespaceToken(line, ref pos, out _)
            || !TryReadWhitespaceToken(line, ref pos, out var bsdSizeToken)
            || !long.TryParse(bsdSizeToken, NumberStyles.None, CultureInfo.InvariantCulture, out entrySize)
            || !TryReadWhitespaceToken(line, ref pos, out _)
            || !TryReadWhitespaceToken(line, ref pos, out _)
            || !TryReadWhitespaceToken(line, ref pos, out _)
            || pos >= line.Length
            || !char.IsWhiteSpace(line[pos])
        )
        {
            return false;
        }

        pos++;
        entryPath = ExtractTarEntryPath(line[pos..], isSymlink);
        return entryPath.Length > 0;
    }

    private static string ExtractTarEntryPath(string remainder, bool isSymlink)
    {
        if (!isSymlink)
        {
            return remainder;
        }

        var arrowIdx = remainder.IndexOf(" -> ", StringComparison.Ordinal);
        if (arrowIdx > 0)
        {
            return remainder[..arrowIdx];
        }

        var hardLinkIdx = remainder.IndexOf(" link to ", StringComparison.Ordinal);
        if (hardLinkIdx > 0)
        {
            return remainder[..hardLinkIdx];
        }

        return remainder;
    }

    private static bool TryReadWhitespaceToken(string text, ref int index, out string token)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        if (index >= text.Length)
        {
            token = string.Empty;
            return false;
        }

        var start = index;
        while (index < text.Length && !char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        token = text[start..index];
        return true;
    }

    private void CloseStandardInputBestEffort(Process process, string fileName)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "Failed to close standard input for archive extractor {FileName}", fileName);
        }
    }

    private static async Task<string> DrainStreamCappedAsync(
        StreamReader reader,
        int maxCapturedChars,
        CancellationToken cancellationToken
    )
    {
        var buffer = new char[4096];
        var captured = maxCapturedChars > 0 ? new StringBuilder(Math.Min(maxCapturedChars, 4096)) : null;
        var truncated = false;

        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (captured is not null && captured.Length < maxCapturedChars)
            {
                var toCopy = Math.Min(read, maxCapturedChars - captured.Length);
                captured.Append(buffer, 0, toCopy);
                if (toCopy < read)
                {
                    truncated = true;
                }
            }
            else if (captured is not null)
            {
                truncated = true;
            }
        }

        if (captured is null)
        {
            return string.Empty;
        }

        if (truncated)
        {
            captured.Append("... [truncated]");
        }

        return captured.ToString();
    }

    private async Task TerminateProcessSafelyAsync(Process process, string fileName)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            _logger.LogDebug(
                ex,
                "Failed to terminate archive extractor process {FileName} during cancellation",
                fileName
            );
        }

        try
        {
            using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await process.WaitForExitAsync(exitCts.Token);
        }
        catch (Exception ex)
            when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _logger.LogDebug(ex, "Timed out or failed waiting for terminated process {FileName} to exit", fileName);
        }
    }

    private List<ConfigDiffNotice> ComputeConfigNotices(ModUpdatePlan plan, string extractDir, string sptPath)
    {
        var notices = new List<ConfigDiffNotice>();

        foreach (var action in plan.Actions)
        {
            if (action.IsConfigFile && _fileSystem.FileExists(action.TargetAbsolutePath))
            {
                var sourceFile = Path.Combine(extractDir, action.SourceRelativePath);
                if (AreFilesByteIdentical(sourceFile, action.TargetAbsolutePath))
                {
                    continue;
                }

                var addedKeys = ExtractAddedConfigKeys(action.TargetAbsolutePath, sourceFile);
                var relConfig = Path.GetRelativePath(sptPath, action.TargetAbsolutePath);
                var dotNew = action.TargetAbsolutePath + ".new";
                var relDotNew = Path.GetRelativePath(sptPath, dotNew);

                notices.Add(new ConfigDiffNotice(relConfig, relDotNew, addedKeys));
            }
        }

        return notices;
    }

    internal IReadOnlyList<string> CollectRelativePathsToBackup(Mod mod, ModUpdatePlan plan, string sptPath)
    {
        var relativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in plan.TargetDirectoriesToClean)
        {
            foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(dir, _fileSystem))
            {
                relativePaths.Add(Path.GetRelativePath(sptPath, file));
            }
        }

        foreach (var path in backupService.CollectModRelativePaths(mod, sptPath))
        {
            relativePaths.Add(path);
        }

        foreach (var action in plan.Actions)
        {
            if (_fileSystem.FileExists(action.TargetAbsolutePath))
            {
                relativePaths.Add(Path.GetRelativePath(sptPath, action.TargetAbsolutePath));
            }
        }

        return relativePaths.ToList();
    }

    private bool TryVerifyTargetFilesUnlocked(
        Mod mod,
        ModUpdatePlan plan,
        string sptPath,
        bool keepExtraFiles,
        CancellationToken cancellationToken,
        out string? errorMessage
    )
    {
        errorMessage = null;
        var candidatesToCheck = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!keepExtraFiles)
        {
            foreach (var dir in plan.TargetDirectoriesToClean)
            {
                foreach (var file in ModPathUtils.GetFilesSkippingReparsePoints(dir, _fileSystem))
                {
                    if (!ArchiveLayoutAnalyzer.IsConfigFile(file))
                    {
                        candidatesToCheck.Add(Path.GetFullPath(file));
                    }
                }
            }

            foreach (var staleLooseFile in GetStaleLooseComponentFiles(mod, plan, sptPath))
            {
                candidatesToCheck.Add(staleLooseFile);
            }
        }

        foreach (var action in plan.Actions)
        {
            var destFile = Path.GetFullPath(action.TargetAbsolutePath);
            if (action.IsConfigFile && _fileSystem.FileExists(destFile))
            {
                var dotNewFile = destFile + ".new";
                if (_fileSystem.FileExists(dotNewFile))
                {
                    candidatesToCheck.Add(dotNewFile);
                }
            }
            else if (_fileSystem.FileExists(destFile))
            {
                candidatesToCheck.Add(destFile);
            }
        }

        foreach (var candidatePath in candidatesToCheck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_fileSystem.FileExists(candidatePath))
            {
                continue;
            }

            try
            {
                using var probeStream = _fileSystem.Open(
                    candidatePath,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    ex,
                    "Pre-flight file lock check failed for {LockedFile} on mod {ModName}",
                    candidatePath,
                    mod.DisplayName
                );
                errorMessage =
                    $"Cannot update mod while '{Path.GetFileName(candidatePath)}' is locked or in use: {ex.Message}";
                return false;
            }
        }

        return true;
    }

    private List<string> GetStaleLooseComponentFiles(Mod mod, ModUpdatePlan plan, string sptPath)
    {
        var results = new List<string>();
        var plannedTargets = plan
            .Actions.Select(a => Path.GetFullPath(a.TargetAbsolutePath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool hasClientActions = plan.Actions.Any(a => !a.IsServerComponent);
        if (!hasClientActions)
        {
            return results;
        }

        var candidatePaths = new[] { mod.Local.FilePath, mod.Local.PairedComponentPath };
        foreach (var rawPath in candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            var normalizedRawPath = rawPath
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            var fullPath = Path.IsPathRooted(normalizedRawPath)
                ? Path.GetFullPath(normalizedRawPath)
                : Path.GetFullPath(Path.Combine(sptPath, normalizedRawPath));

            if (!_fileSystem.FileExists(fullPath) || plannedTargets.Contains(fullPath))
            {
                continue;
            }

            var parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parentDir) && IsSharedRootModsDirectory(parentDir))
            {
                results.Add(fullPath);
            }
        }

        return results;
    }

    private void CleanStaleLooseComponentFiles(Mod mod, ModUpdatePlan plan, string sptPath)
    {
        foreach (var fullPath in GetStaleLooseComponentFiles(mod, plan, sptPath))
        {
            _fileSystem.DeleteFile(fullPath);
        }
    }

    private void CleanDirectoryPreservingConfigs(string dir)
    {
        if (_fileSystem.IsDirectoryReparsePoint(dir))
        {
            _fileSystem.DeleteDirectory(dir, recursive: false);
            return;
        }

        if (!_fileSystem.DirectoryExists(dir))
        {
            return;
        }

        foreach (var file in _fileSystem.GetFiles(dir, "*", SearchOption.TopDirectoryOnly))
        {
            if (!ArchiveLayoutAnalyzer.IsConfigFile(file))
            {
                _fileSystem.DeleteFile(file);
            }
        }

        foreach (var subDir in _fileSystem.GetDirectories(dir))
        {
            if (_fileSystem.IsDirectoryReparsePoint(subDir))
            {
                _fileSystem.DeleteDirectory(subDir, recursive: false);
                continue;
            }

            CleanDirectoryPreservingConfigs(subDir);
            if (
                _fileSystem.DirectoryExists(subDir)
                && _fileSystem.GetFiles(subDir, "*", SearchOption.TopDirectoryOnly).Length == 0
                && _fileSystem.GetDirectories(subDir).Length == 0
            )
            {
                try
                {
                    _fileSystem.DeleteDirectory(subDir, recursive: false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete empty subdirectory {Dir}", subDir);
                }
            }
        }
    }

    private bool AreFilesByteIdentical(string path1, string path2)
    {
        if (_fileSystem.GetFileLength(path1) != _fileSystem.GetFileLength(path2))
        {
            return false;
        }

        using var s1 = _fileSystem.OpenRead(path1);
        using var s2 = _fileSystem.OpenRead(path2);

        var buf1 = new byte[8192];
        var buf2 = new byte[8192];

        while (true)
        {
            int count1 = s1.Read(buf1, 0, buf1.Length);
            int count2 = s2.Read(buf2, 0, buf2.Length);

            if (count1 != count2)
            {
                return false;
            }

            if (count1 == 0)
            {
                return true;
            }

            if (!buf1.AsSpan(0, count1).SequenceEqual(buf2.AsSpan(0, count2)))
            {
                return false;
            }
        }
    }

    private IReadOnlyList<string> ExtractAddedConfigKeys(string existingPath, string newPath)
    {
        var ext = Path.GetExtension(existingPath);

        if (
            ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jsonc", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".json5", StringComparison.OrdinalIgnoreCase)
        )
        {
            return ExtractAddedJsonKeys(existingPath, newPath);
        }

        if (
            ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ini", StringComparison.OrdinalIgnoreCase)
        )
        {
            return ExtractAddedIniKeys(existingPath, newPath);
        }

        return [];
    }

    private async Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        using var src = _fileSystem.OpenRead(sourcePath);
        using var dst = _fileSystem.Open(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await src.CopyToAsync(dst, cancellationToken);
    }

    private string ReadAllText(string path)
    {
        using var stream = _fileSystem.OpenRead(path);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private IReadOnlyList<string> ExtractAddedJsonKeys(string existingPath, string newPath)
    {
        try
        {
            var options = new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };

            var oldText = ReadAllText(existingPath);
            var newText = ReadAllText(newPath);

            using var oldDoc = JsonDocument.Parse(oldText, options);
            using var newDoc = JsonDocument.Parse(newText, options);

            if (
                oldDoc.RootElement.ValueKind == JsonValueKind.Object
                && newDoc.RootElement.ValueKind == JsonValueKind.Object
            )
            {
                var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in oldDoc.RootElement.EnumerateObject())
                {
                    existingKeys.Add(prop.Name);
                }

                var added = new List<string>();
                foreach (var prop in newDoc.RootElement.EnumerateObject())
                {
                    if (!existingKeys.Contains(prop.Name))
                    {
                        added.Add(prop.Name);
                    }
                }

                return added;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(
                ex,
                "Failed to extract added JSON config keys between {ExistingPath} and {NewPath}",
                existingPath,
                newPath
            );
        }

        return [];
    }

    private IReadOnlyList<string> ExtractAddedIniKeys(string existingPath, string newPath)
    {
        try
        {
            var oldLines = ReadAllText(existingPath).Split(["\r\n", "\n"], StringSplitOptions.None);
            var newLines = ReadAllText(newPath).Split(["\r\n", "\n"], StringSplitOptions.None);

            var existingKeys = ParseIniEntries(oldLines);
            var newKeyList = ParseIniEntriesOrdered(newLines);

            var added = new List<string>();
            foreach (var key in newKeyList)
            {
                if (!existingKeys.Contains(key) && !added.Contains(key, StringComparer.OrdinalIgnoreCase))
                {
                    added.Add(key);
                }
            }

            return added;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(
                ex,
                "Failed to extract added INI config keys between {ExistingPath} and {NewPath}",
                existingPath,
                newPath
            );
        }

        return [];
    }

    private static HashSet<string> ParseIniEntries(string[] lines)
    {
        return new HashSet<string>(ParseIniEntriesOrdered(lines), StringComparer.OrdinalIgnoreCase);
    }

    private static List<string> ParseIniEntriesOrdered(string[] lines)
    {
        var list = new List<string>();
        string currentSection = string.Empty;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line.Substring(1, line.Length - 2).Trim();
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx > 0)
            {
                var keyName = line.Substring(0, eqIdx).Trim();
                var fullKey = string.IsNullOrEmpty(currentSection) ? keyName : $"[{currentSection}]/{keyName}";
                list.Add(fullKey);
            }
        }

        return list;
    }

    private static List<Mod> FindMatchingMods(Mod target, List<Mod> scanned)
    {
        var matches = new List<Mod>();

        foreach (var candidate in scanned)
        {
            if (IsMatchingScannedMod(target, candidate))
            {
                matches.Add(candidate);
            }
        }

        return matches;
    }

    private static bool IsMatchingScannedMod(Mod target, Mod candidate)
    {
        if (!string.IsNullOrWhiteSpace(target.Local.Guid))
        {
            if (
                candidate.Local.Guid.Equals(target.Local.Guid, StringComparison.OrdinalIgnoreCase)
                || candidate.Local.AlternateGuids.Any(g =>
                    g.Equals(target.Local.Guid, StringComparison.OrdinalIgnoreCase)
                )
                || target.Local.AlternateGuids.Any(g =>
                    g.Equals(candidate.Local.Guid, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                return true;
            }
        }

        var targetPaths = new[] { target.Local.FilePath, target.Local.PairedComponentPath };
        foreach (var tp in targetPaths)
        {
            if (string.IsNullOrWhiteSpace(tp) || string.IsNullOrWhiteSpace(candidate.Local.FilePath))
            {
                continue;
            }

            var normTp = tp.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var normCandidatePath = candidate
                .Local.FilePath.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            if (normCandidatePath.Equals(normTp, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var targetDir = Path.GetDirectoryName(normTp);
            var candidateDir = Path.GetDirectoryName(normCandidatePath);
            if (
                !string.IsNullOrEmpty(targetDir)
                && !string.IsNullOrEmpty(candidateDir)
                && !IsSharedRootModsDirectory(targetDir)
                && candidateDir.Equals(targetDir, StringComparison.OrdinalIgnoreCase)
            )
            {
                return true;
            }
        }

        return candidate.Local.LocalName.Equals(target.Local.LocalName, StringComparison.OrdinalIgnoreCase)
            || candidate.DisplayName.Equals(target.DisplayName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSharedRootModsDirectory(string directoryPath)
    {
        var folderName = Path.GetFileName(
            directoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        );
        return folderName.Equals("plugins", StringComparison.OrdinalIgnoreCase)
            || folderName.Equals("patchers", StringComparison.OrdinalIgnoreCase)
            || folderName.Equals("mods", StringComparison.OrdinalIgnoreCase);
    }
}
