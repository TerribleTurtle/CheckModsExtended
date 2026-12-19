using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IMaintenanceService"/>.
/// </summary>
public sealed class MaintenanceService : IMaintenanceService
{
    private static readonly HashSet<string> OwnedRootFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "scan_cache.json",
        "confirmed_matches.json",
        "ignored-updates.json",
        "apikey.txt",
    };

    private static readonly HashSet<string> OwnedSubdirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "scan_caches",
        "logs",
        "staging",
    };

    private readonly AppPaths _appPaths;
    private readonly IFileSystem _fileSystem;
    private readonly IgnoredUpdateOptions? _ignoredUpdateOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="MaintenanceService"/> class.
    /// </summary>
    /// <param name="appPaths">The application data paths configuration.</param>
    /// <param name="fileSystem">The file system abstraction.</param>
    /// <param name="ignoredUpdateOptions">Optional ignored-update options for resolving custom relative ignore file paths.</param>
    public MaintenanceService(
        IOptions<AppPaths> appPaths,
        IFileSystem fileSystem,
        IOptions<IgnoredUpdateOptions>? ignoredUpdateOptions = null
    )
    {
        _appPaths = appPaths.Value;
        _fileSystem = fileSystem;
        _ignoredUpdateOptions = ignoredUpdateOptions?.Value;
    }

    /// <inheritdoc />
    public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (
            string.IsNullOrWhiteSpace(_appPaths.AppDataDirectory)
            || !_fileSystem.DirectoryExists(_appPaths.AppDataDirectory)
        )
        {
            return Task.FromResult(false);
        }

        try
        {
            foreach (var file in _fileSystem.GetFiles(_appPaths.AppDataDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(file);
                if (
                    OwnedRootFileNames.Contains(fileName)
                    || fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                )
                {
                    TryDeleteFile(file);
                }
            }

            var configuredIgnoreFile = _ignoredUpdateOptions?.FilePath;
            if (
                !string.IsNullOrWhiteSpace(configuredIgnoreFile)
                && !Path.IsPathRooted(configuredIgnoreFile)
                && !SecurityHelper.ContainsTraversalSegment(configuredIgnoreFile)
            )
            {
                var safeIgnorePath = SecurityHelper.GetSafePath(configuredIgnoreFile, _appPaths.AppDataDirectory);
                var backupsRoot =
                    Path.GetFullPath(Path.Combine(_appPaths.AppDataDirectory, "backups"))
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                if (
                    safeIgnorePath is not null
                    && !safeIgnorePath.StartsWith(backupsRoot, StringComparison.OrdinalIgnoreCase)
                    && _fileSystem.FileExists(safeIgnorePath)
                )
                {
                    TryDeleteFile(safeIgnorePath);
                }
            }

            foreach (var subDir in _fileSystem.GetDirectories(_appPaths.AppDataDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dirName = Path.GetFileName(subDir);
                if (!OwnedSubdirectoryNames.Contains(dirName))
                {
                    continue;
                }

                DeleteDirectoryBestEffort(subDir, cancellationToken);
            }

            if (IsDirectoryEmpty(_appPaths.AppDataDirectory))
            {
                _fileSystem.DeleteDirectory(_appPaths.AppDataDirectory, false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tolerate locked files or restricted directories during best-effort cleanup
        }

        return Task.FromResult(true);
    }

    private void DeleteDirectoryBestEffort(string directory, CancellationToken cancellationToken)
    {
        try
        {
            if (_fileSystem.IsDirectoryReparsePoint(directory))
            {
                _fileSystem.DeleteDirectory(directory, false);
                return;
            }

            foreach (var file in _fileSystem.GetFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                TryDeleteFile(file);
            }

            foreach (var childDir in _fileSystem.GetDirectories(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeleteDirectoryBestEffort(childDir, cancellationToken);
            }

            if (IsDirectoryEmpty(directory))
            {
                _fileSystem.DeleteDirectory(directory, false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tolerate locked files (such as the active Serilog log file on Windows)
        }
    }

    private bool IsDirectoryEmpty(string directory)
    {
        return _fileSystem.GetFiles(directory, "*", SearchOption.TopDirectoryOnly).Length == 0
            && _fileSystem.GetDirectories(directory).Length == 0;
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            _fileSystem.DeleteFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tolerate locked files (such as the active Serilog log file on Windows)
        }
    }
}
