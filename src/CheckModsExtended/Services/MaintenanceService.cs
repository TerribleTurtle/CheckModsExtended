using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IMaintenanceService"/>.
/// </summary>
public sealed class MaintenanceService : IMaintenanceService
{
    private readonly AppPaths _appPaths;

    public MaintenanceService(IOptions<AppPaths> appPaths)
    {
        _appPaths = appPaths.Value;
    }

    /// <inheritdoc />
    public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(_appPaths.AppDataDirectory) || !Directory.Exists(_appPaths.AppDataDirectory))
        {
            return Task.FromResult(false);
        }

        try
        {
            foreach (var file in Directory.GetFiles(_appPaths.AppDataDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                TryDeleteFile(file);
            }

            foreach (var subDir in Directory.GetDirectories(_appPaths.AppDataDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dirName = Path.GetFileName(subDir);
                if (string.Equals(dirName, "backups", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DeleteDirectoryBestEffort(subDir, cancellationToken);
            }

            if (Directory.GetFileSystemEntries(_appPaths.AppDataDirectory).Length == 0)
            {
                Directory.Delete(_appPaths.AppDataDirectory, false);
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

    private static void DeleteDirectoryBestEffort(string directory, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var file in Directory.GetFiles(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                TryDeleteFile(file);
            }

            foreach (var childDir in Directory.GetDirectories(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeleteDirectoryBestEffort(childDir, cancellationToken);
            }

            if (Directory.GetFileSystemEntries(directory).Length == 0)
            {
                Directory.Delete(directory, false);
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

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tolerate locked files (such as the active Serilog log file on Windows)
        }
    }
}
