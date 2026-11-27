using System;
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
    private readonly AppPaths _appPaths;
    private readonly IFileSystem _fileSystem;

    /// <summary>
    /// Initializes a new instance of the <see cref="MaintenanceService"/> class.
    /// </summary>
    /// <param name="appPaths">The application data paths configuration.</param>
    /// <param name="fileSystem">The file system abstraction.</param>
    public MaintenanceService(IOptions<AppPaths> appPaths, IFileSystem fileSystem)
    {
        _appPaths = appPaths.Value;
        _fileSystem = fileSystem;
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
                TryDeleteFile(file);
            }

            foreach (var subDir in _fileSystem.GetDirectories(_appPaths.AppDataDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dirName = Path.GetFileName(subDir);
                if (string.Equals(dirName, "backups", StringComparison.OrdinalIgnoreCase))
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
