using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Extensions;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IDiagnosticService"/>.
/// </summary>
public sealed class DiagnosticService : IDiagnosticService
{
    private readonly AppPaths _appPaths;
    private readonly LoggingOptions _loggingOptions;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<DiagnosticService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiagnosticService"/> class.
    /// </summary>
    /// <param name="appPaths">The application data paths configuration.</param>
    /// <param name="loggingOptions">The logging configuration.</param>
    /// <param name="fileSystem">The file system abstraction.</param>
    /// <param name="logger">Optional logger instance.</param>
    public DiagnosticService(
        IOptions<AppPaths> appPaths,
        IOptions<LoggingOptions> loggingOptions,
        IFileSystem fileSystem,
        ILogger<DiagnosticService>? logger = null
    )
    {
        _appPaths = appPaths.Value;
        _loggingOptions = loggingOptions.Value;
        _fileSystem = fileSystem;
        _logger = logger ?? NullLogger<DiagnosticService>.Instance;
    }

    /// <inheritdoc />
    public Task<string?> ExportLogsAsync(string? destinationPath = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var resolvedLogPath = LoggingServiceCollectionExtensions.ResolveLogFilePath(_loggingOptions, _appPaths);
        var rawLogPath = _loggingOptions.LogFilePath?.Trim();
        var normalizedRawLogPath = string.IsNullOrWhiteSpace(rawLogPath)
            ? string.Empty
            : rawLogPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var isCustomRooted =
            !string.IsNullOrWhiteSpace(normalizedRawLogPath) && Path.IsPathRooted(normalizedRawLogPath);

        var logsDir = Path.GetDirectoryName(resolvedLogPath);
        if (string.IsNullOrWhiteSpace(logsDir) || !_fileSystem.DirectoryExists(logsDir))
        {
            return Task.FromResult<string?>(null);
        }

        var searchPattern = BuildSearchPattern(resolvedLogPath, isCustomRooted);
        var logFiles = _fileSystem.GetFiles(logsDir, searchPattern, SearchOption.TopDirectoryOnly).ToList();

        if (isCustomRooted && logFiles.Count == 0)
        {
            return Task.FromResult<string?>(null);
        }

        var zipFileName = $"spt-check-mods-logs-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
        var trimmedDestination = string.IsNullOrWhiteSpace(destinationPath) ? null : destinationPath.Trim();
        var tempZipPath = Path.Combine(Path.GetTempPath(), $"cme-diag-{Guid.NewGuid():N}.zip");

        try
        {
            string? explicitTargetZipPath = null;
            if (trimmedDestination is not null)
            {
                explicitTargetZipPath = ResolveDestinationZipPath(trimmedDestination, zipFileName);
            }

            var excludedPath = explicitTargetZipPath is not null ? Path.GetFullPath(explicitTargetZipPath) : null;
            WriteZipArchive(tempZipPath, logFiles, excludedPath, cancellationToken);

            if (explicitTargetZipPath is not null)
            {
                _fileSystem.MoveFile(tempZipPath, explicitTargetZipPath, overwrite: true);
                return Task.FromResult<string?>(explicitTargetZipPath);
            }

            var cwdZipPath = BuildUniqueZipPath(_fileSystem.GetCurrentDirectory(), zipFileName);
            try
            {
                _fileSystem.MoveFile(tempZipPath, cwdZipPath, overwrite: false);
                return Task.FromResult<string?>(cwdZipPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(
                    ex,
                    "Could not write diagnostics archive to {CwdZipPath}; falling back to temp directory",
                    cwdZipPath
                );
                var fallbackPath = BuildUniqueZipPath(Path.GetTempPath(), zipFileName);
                _fileSystem.MoveFile(tempZipPath, fallbackPath, overwrite: false);
                return Task.FromResult<string?>(fallbackPath);
            }
        }
        catch
        {
            CleanupOrphanFile(tempZipPath);
            throw;
        }
    }

    private static string BuildSearchPattern(string resolvedLogPath, bool isCustomRooted)
    {
        if (!isCustomRooted)
        {
            return "*";
        }

        var stem = Path.GetFileNameWithoutExtension(resolvedLogPath);
        var ext = Path.GetExtension(resolvedLogPath);
        return string.IsNullOrEmpty(stem) && string.IsNullOrEmpty(ext) ? "*" : $"{stem}*{ext}";
    }

    private string ResolveDestinationZipPath(string trimmedDestination, string zipFileName)
    {
        var normalizedDest = trimmedDestination
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
        var isZipFile = normalizedDest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        if (
            !isZipFile
            || normalizedDest.EndsWith(Path.DirectorySeparatorChar)
            || normalizedDest.EndsWith(Path.AltDirectorySeparatorChar)
        )
        {
            _fileSystem.CreateDirectory(normalizedDest);
            return BuildUniqueZipPath(normalizedDest, zipFileName);
        }

        var parentDir = Path.GetDirectoryName(Path.GetFullPath(normalizedDest));
        if (!string.IsNullOrEmpty(parentDir) && !_fileSystem.DirectoryExists(parentDir))
        {
            _fileSystem.CreateDirectory(parentDir);
        }

        return normalizedDest;
    }

    private void WriteZipArchive(
        string zipPath,
        IReadOnlyList<string> logFiles,
        string? excludedFullPath,
        CancellationToken cancellationToken
    )
    {
        var fullZipPath = Path.GetFullPath(zipPath);
        using var zipStream = _fileSystem.Open(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false);

        foreach (var file in logFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fullFile = Path.GetFullPath(file);
            if (
                string.Equals(fullFile, fullZipPath, StringComparison.OrdinalIgnoreCase)
                || (
                    excludedFullPath is not null
                    && string.Equals(fullFile, excludedFullPath, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                continue;
            }

            var entryName = Path.GetFileName(file);
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var sourceStream = _fileSystem.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var entryStream = entry.Open();
            sourceStream.CopyTo(entryStream);
        }
    }

    private void CleanupOrphanFile(string path)
    {
        try
        {
            if (_fileSystem.FileExists(path))
            {
                _fileSystem.DeleteFile(path);
            }
        }
        catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(cleanupEx, "Failed to delete orphaned diagnostic archive {TempZipPath}", path);
        }
    }

    private string BuildUniqueZipPath(string directory, string baseFileName)
    {
        var candidate = Path.Combine(directory, baseFileName);
        if (!_fileSystem.FileExists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(baseFileName);
        var ext = Path.GetExtension(baseFileName);
        for (var i = 1; i < 1000; i++)
        {
            var next = Path.Combine(directory, $"{stem}-{i}{ext}");
            if (!_fileSystem.FileExists(next))
            {
                return next;
            }
        }

        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{ext}");
    }
}
