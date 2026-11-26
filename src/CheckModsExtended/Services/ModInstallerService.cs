using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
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
    IPluginScanCache? pluginScanCache = null
) : IModInstallerService
{
    private readonly ILogger<ModInstallerService> _logger = logger ?? NullLogger<ModInstallerService>.Instance;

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

        var downloadUrl = mod.Update.DownloadLink;
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return new ModInstallResult(
                mod.DisplayName,
                mod.Api.ApiModId,
                mod.Local.LocalVersion,
                mod.Update.LatestVersion ?? string.Empty,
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

        Directory.CreateDirectory(downloadDir);
        Directory.CreateDirectory(extractDir);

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
                    mod.Update.LatestVersion ?? string.Empty,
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
                    mod.Update.LatestVersion ?? string.Empty,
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
                    mod.Update.LatestVersion ?? string.Empty,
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
                        mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion ?? string.Empty,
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
                    mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion ?? string.Empty,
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
                    mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion ?? string.Empty,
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
                        mod.Update.LatestVersion ?? string.Empty,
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
                    Directory.CreateDirectory(parentDir);
                }

                if (action.IsConfigFile && File.Exists(destFile))
                {
                    if (AreFilesByteIdentical(sourceFile, destFile))
                    {
                        continue;
                    }

                    var dotNewFile = destFile + ".new";
                    File.Copy(sourceFile, dotNewFile, overwrite: true);

                    var addedKeys = ExtractAddedConfigKeys(destFile, sourceFile);
                    var relConfig = Path.GetRelativePath(sptPath, destFile);
                    var relDotNew = Path.GetRelativePath(sptPath, dotNewFile);

                    configNotices.Add(new ConfigDiffNotice(relConfig, relDotNew, addedKeys));
                }
                else
                {
                    File.Copy(sourceFile, destFile, overwrite: true);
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
                        mod.Update.LatestVersion ?? string.Empty,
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
                    mod.Update.LatestVersion ?? string.Empty,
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

            var targetVersion = (mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion)?.Trim();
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
                targetVersion ?? string.Empty,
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
                        mod.Update.LatestVersion ?? string.Empty,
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
                        mod.Update.LatestVersion ?? string.Empty,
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
                mod.Update.LatestVersion ?? string.Empty,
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
                if (Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, true);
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
            return ExtractZipSafely(archive.FilePath, destinationDirectory);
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

    private static (bool Success, string? ErrorMessage) ExtractZipSafely(
        string archivePath,
        string destinationDirectory
    )
    {
        const int UnixFileTypeMask = 0xF000;
        const int UnixSymlinkType = 0xA000;

        var destFull =
            Path.GetFullPath(destinationDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        try
        {
            using (var zip = ZipFile.OpenRead(archivePath))
            {
                var plannedEntries = new List<(ZipArchiveEntry Entry, string TargetPath, bool IsDirectory)>(
                    zip.Entries.Count
                );

                foreach (var entry in zip.Entries)
                {
                    if (((entry.ExternalAttributes >> 16) & UnixFileTypeMask) == UnixSymlinkType)
                    {
                        return (false, $"Archive contains unsupported symbolic link: {entry.FullName}");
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

                foreach (var (entry, targetPath, isDirectory) in plannedEntries)
                {
                    if (isDirectory)
                    {
                        Directory.CreateDirectory(targetPath);
                        continue;
                    }

                    var parentDir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }

                    entry.ExtractToFile(targetPath, overwrite: true);
                }
            }

            return ValidateNoReparsePoints(destinationDirectory);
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

        var tarArgs = $"-xf \"{archivePath}\" -C \"{destinationDirectory}\"";
        var sevenZipArgs = $"x \"{archivePath}\" -o\"{destinationDirectory}\" -y -p\"\"";

        var candidates = OperatingSystem.IsLinux()
            ? new (string FileName, string Arguments)[]
            {
                ("bsdtar", tarArgs),
                ("7z", sevenZipArgs),
                ("7zz", sevenZipArgs),
                ("tar", tarArgs),
            }
            : new (string FileName, string Arguments)[]
            {
                ("tar", tarArgs),
                ("bsdtar", tarArgs),
                ("7z", sevenZipArgs),
                ("7zz", sevenZipArgs),
            };

        var extracted = false;
        string? lastError = null;

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(destinationDirectory))
            {
                Directory.Delete(destinationDirectory, true);
            }

            Directory.CreateDirectory(destinationDirectory);

            var startInfo = new ProcessStartInfo
            {
                FileName = candidate.FileName,
                Arguments = candidate.Arguments,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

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
            {
                try
                {
                    process.StandardInput.Close();
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
                {
                    _logger.LogDebug(
                        ex,
                        "Failed to close standard input for archive extractor {FileName}",
                        candidate.FileName
                    );
                }

                try
                {
                    var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
                    var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

                    await Task.WhenAll(process.WaitForExitAsync(cancellationToken), stdoutTask, stderrTask);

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
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill(entireProcessTree: true);
                        }
                    }
                    catch (Exception ex)
                        when (ex
                                is InvalidOperationException
                                    or System.ComponentModel.Win32Exception
                                    or NotSupportedException
                        )
                    {
                        _logger.LogDebug(
                            ex,
                            "Failed to terminate archive extractor process {FileName} during cancellation",
                            candidate.FileName
                        );
                    }

                    throw;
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

        var files = Directory.GetFiles(destinationDirectory, "*", SearchOption.AllDirectories);
        foreach (var file in files)
        {
            var full = Path.GetFullPath(file);
            if (!full.StartsWith(destFull, pathComparison))
            {
                return (false, $"Extracted file escaped staging destination: {file}");
            }
        }

        return ValidateNoReparsePoints(destinationDirectory);
    }

    private static (bool Success, string? ErrorMessage) ValidateNoReparsePoints(string destinationDirectory)
    {
        foreach (var dir in Directory.GetDirectories(destinationDirectory, "*", SearchOption.AllDirectories))
        {
            var info = new DirectoryInfo(dir);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null)
            {
                return (
                    false,
                    $"Archive contains unsupported symbolic link: {Path.GetRelativePath(destinationDirectory, dir)}"
                );
            }
        }

        foreach (var file in Directory.GetFiles(destinationDirectory, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null)
            {
                return (
                    false,
                    $"Archive contains unsupported symbolic link: {Path.GetRelativePath(destinationDirectory, file)}"
                );
            }
        }

        return (true, null);
    }

    private List<ConfigDiffNotice> ComputeConfigNotices(ModUpdatePlan plan, string extractDir, string sptPath)
    {
        var notices = new List<ConfigDiffNotice>();

        foreach (var action in plan.Actions)
        {
            if (action.IsConfigFile && File.Exists(action.TargetAbsolutePath))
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

    internal static IReadOnlyList<string> CollectRelativePathsToBackup(Mod mod, ModUpdatePlan plan, string sptPath)
    {
        var relativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in plan.TargetDirectoriesToClean)
        {
            if (Directory.Exists(dir))
            {
                var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
                foreach (var file in files)
                {
                    relativePaths.Add(Path.GetRelativePath(sptPath, file));
                }
            }
        }

        AddPathToBackup(sptPath, mod.Local.FilePath, relativePaths);
        AddPathToBackup(sptPath, mod.Local.PairedComponentPath, relativePaths);

        foreach (var path in ModBackupService.CollectModRelativePaths(mod, sptPath))
        {
            relativePaths.Add(path);
        }

        foreach (var action in plan.Actions)
        {
            if (File.Exists(action.TargetAbsolutePath))
            {
                relativePaths.Add(Path.GetRelativePath(sptPath, action.TargetAbsolutePath));
            }
        }

        return relativePaths.ToList();
    }

    private static void AddPathToBackup(string sptPath, string? rawPath, HashSet<string> relativePaths)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || string.Equals(rawPath, "paired", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var normalizedRawPath = rawPath
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);

        var fullPath = Path.IsPathRooted(normalizedRawPath)
            ? Path.GetFullPath(normalizedRawPath)
            : Path.GetFullPath(Path.Combine(sptPath, normalizedRawPath));

        if (File.Exists(fullPath))
        {
            relativePaths.Add(Path.GetRelativePath(sptPath, fullPath));

            var serverModsRoot =
                Path.GetFullPath(Path.Combine(sptPath, "user", "mods"))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            var sptServerModsRoot =
                Path.GetFullPath(Path.Combine(sptPath, "SPT", "user", "mods"))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            var runtimeModsRoot =
                Path.GetFullPath(Path.Combine(sptPath, "SPT_Runtime", "user", "mods"))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            if (fullPath.StartsWith(serverModsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = fullPath.Substring(serverModsRoot.Length);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    var modDir = Path.Combine(sptPath, "user", "mods", segments[0]);
                    if (Directory.Exists(modDir))
                    {
                        foreach (var file in Directory.GetFiles(modDir, "*", SearchOption.AllDirectories))
                        {
                            relativePaths.Add(Path.GetRelativePath(sptPath, file));
                        }
                    }
                }
            }
            else if (fullPath.StartsWith(sptServerModsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = fullPath.Substring(sptServerModsRoot.Length);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    var modDir = Path.Combine(sptPath, "SPT", "user", "mods", segments[0]);
                    if (Directory.Exists(modDir))
                    {
                        foreach (var file in Directory.GetFiles(modDir, "*", SearchOption.AllDirectories))
                        {
                            relativePaths.Add(Path.GetRelativePath(sptPath, file));
                        }
                    }
                }
            }
            else if (fullPath.StartsWith(runtimeModsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = fullPath.Substring(runtimeModsRoot.Length);
                var segments = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                {
                    var modDir = Path.Combine(sptPath, "SPT_Runtime", "user", "mods", segments[0]);
                    if (Directory.Exists(modDir))
                    {
                        foreach (var file in Directory.GetFiles(modDir, "*", SearchOption.AllDirectories))
                        {
                            relativePaths.Add(Path.GetRelativePath(sptPath, file));
                        }
                    }
                }
            }
            else if (Path.GetFileName(fullPath).Equals("package.json", StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        relativePaths.Add(Path.GetRelativePath(sptPath, file));
                    }
                }
            }
        }
        else if (Directory.Exists(fullPath))
        {
            foreach (var file in Directory.GetFiles(fullPath, "*", SearchOption.AllDirectories))
            {
                relativePaths.Add(Path.GetRelativePath(sptPath, file));
            }
        }
    }

    private void CleanStaleLooseComponentFiles(Mod mod, ModUpdatePlan plan, string sptPath)
    {
        var plannedTargets = plan
            .Actions.Select(a => Path.GetFullPath(a.TargetAbsolutePath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool hasClientActions = plan.Actions.Any(a => !a.IsServerComponent);
        if (!hasClientActions)
        {
            return;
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

            if (!File.Exists(fullPath) || plannedTargets.Contains(fullPath))
            {
                continue;
            }

            var parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parentDir) && IsSharedRootModsDirectory(parentDir))
            {
                try
                {
                    File.Delete(fullPath);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete stale loose component file {Path}", fullPath);
                }
            }
        }
    }

    private void CleanDirectoryPreservingConfigs(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(dir))
        {
            if (!ArchiveLayoutAnalyzer.IsConfigFile(file))
            {
                try
                {
                    File.Delete(file);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete file {File} while cleaning directory", file);
                }
            }
        }

        foreach (var subDir in Directory.GetDirectories(dir))
        {
            CleanDirectoryPreservingConfigs(subDir);
            if (Directory.Exists(subDir) && Directory.GetFileSystemEntries(subDir).Length == 0)
            {
                try
                {
                    Directory.Delete(subDir);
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

    private static bool AreFilesByteIdentical(string path1, string path2)
    {
        var info1 = new FileInfo(path1);
        var info2 = new FileInfo(path2);

        if (info1.Length != info2.Length)
        {
            return false;
        }

        using var s1 = new FileStream(path1, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var s2 = new FileStream(path2, FileMode.Open, FileAccess.Read, FileShare.Read);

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

    private IReadOnlyList<string> ExtractAddedJsonKeys(string existingPath, string newPath)
    {
        try
        {
            var options = new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };

            var oldText = File.ReadAllText(existingPath);
            var newText = File.ReadAllText(newPath);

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
            var oldLines = File.ReadAllLines(existingPath);
            var newLines = File.ReadAllLines(newPath);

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
