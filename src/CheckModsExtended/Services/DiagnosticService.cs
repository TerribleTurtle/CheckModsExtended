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

        var (resolvedLogPath, isCustomFullyQualified) = LoggingServiceCollectionExtensions.ResolveLogFileCore(
            _loggingOptions,
            _appPaths
        );

        var logsDir = Path.GetDirectoryName(resolvedLogPath);
        if (string.IsNullOrWhiteSpace(logsDir) || !_fileSystem.DirectoryExists(logsDir))
        {
            return Task.FromResult<string?>(null);
        }

        var candidateFiles = _fileSystem
            .GetFiles(logsDir, "*", SearchOption.TopDirectoryOnly)
            .Where(file => !file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .Where(file => !isCustomFullyQualified || IsMatchingSerilogFile(file, resolvedLogPath))
            .ToList();

        if (candidateFiles.Count == 0)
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

            var fullTempZipPath = Path.GetFullPath(tempZipPath);
            var excludedFullPath = explicitTargetZipPath is not null ? Path.GetFullPath(explicitTargetZipPath) : null;

            var eligibleFiles = candidateFiles
                .Where(file =>
                {
                    var fullFile = Path.GetFullPath(file);
                    return !string.Equals(fullFile, fullTempZipPath, StringComparison.OrdinalIgnoreCase)
                        && (
                            excludedFullPath is null
                            || !string.Equals(fullFile, excludedFullPath, StringComparison.OrdinalIgnoreCase)
                        );
                })
                .ToList();

            if (eligibleFiles.Count == 0)
            {
                return Task.FromResult<string?>(null);
            }

            WriteZipArchive(tempZipPath, eligibleFiles, cancellationToken);

            if (explicitTargetZipPath is not null)
            {
                _fileSystem.MoveFile(tempZipPath, explicitTargetZipPath, overwrite: false);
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

    private static bool IsMatchingSerilogFile(string candidatePath, string resolvedLogPath)
    {
        var candidateName = Path.GetFileName(candidatePath);
        var stem = Path.GetFileNameWithoutExtension(resolvedLogPath);
        var ext = Path.GetExtension(resolvedLogPath);

        if (
            candidateName.Length < stem.Length + ext.Length
            || !candidateName.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
            || !candidateName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        var suffix = candidateName.AsSpan(stem.Length, candidateName.Length - stem.Length - ext.Length);
        if (suffix.IsEmpty)
        {
            return true;
        }

        var underscoreIndex = suffix.IndexOf('_');
        ReadOnlySpan<char> datePart;
        if (underscoreIndex >= 0)
        {
            datePart = suffix.Slice(0, underscoreIndex);
            var sequencePart = suffix.Slice(underscoreIndex + 1);
            if (sequencePart.Length < 3 || !AllAsciiDigits(sequencePart))
            {
                return false;
            }
        }
        else
        {
            datePart = suffix;
        }

        if (datePart.IsEmpty)
        {
            return underscoreIndex >= 0;
        }

        return datePart.Length is 4 or 6 or 8 or 10 or 12 && AllAsciiDigits(datePart);
    }

    private static bool AllAsciiDigits(ReadOnlySpan<char> span)
    {
        foreach (var ch in span)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private string ResolveDestinationZipPath(string trimmedDestination, string zipFileName)
    {
        var normalizedDest = trimmedDestination
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);

        if (!normalizedDest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            _fileSystem.CreateDirectory(normalizedDest);
            return BuildUniqueZipPath(normalizedDest, zipFileName);
        }

        if (_fileSystem.DirectoryExists(normalizedDest))
        {
            return normalizedDest;
        }

        var fullDest = Path.GetFullPath(normalizedDest);
        var parentDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(parentDir) && !_fileSystem.DirectoryExists(parentDir))
        {
            _fileSystem.CreateDirectory(parentDir);
        }

        var targetDirectory = Path.GetDirectoryName(normalizedDest);
        var effectiveDir = string.IsNullOrEmpty(targetDirectory) ? (parentDir ?? ".") : targetDirectory;
        return BuildUniqueZipPath(effectiveDir, Path.GetFileName(normalizedDest));
    }

    private void WriteZipArchive(
        string zipPath,
        IReadOnlyList<string> eligibleFiles,
        CancellationToken cancellationToken
    )
    {
        using var zipStream = _fileSystem.Open(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false);

        foreach (var file in eligibleFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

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
