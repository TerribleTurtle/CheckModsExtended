using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IInitializationService"/>.
/// </summary>
public sealed class InitializationService(
    IModCheckReporter reporter,
    ILogger<InitializationService> logger,
    Microsoft.Extensions.Options.IOptions<CheckModsExtended.Configuration.AppPaths> appPaths,
    IFileSystem fileSystem
) : IInitializationService
{
    /// <inheritdoc />
    public async Task RemoveLegacyApiKeyFileAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (string.IsNullOrWhiteSpace(appPaths.Value.AppDataDirectory))
            {
                return;
            }

            var configDirectory = Path.GetFullPath(appPaths.Value.AppDataDirectory);
            var configFilePath = Path.GetFullPath(Path.Combine(configDirectory, "apikey.txt"));

            if (!fileSystem.FileExists(configFilePath))
            {
                return;
            }

            await Task.Run(() => fileSystem.DeleteFile(configFilePath), cancellationToken);
            logger.LogInformation("Removed legacy API key file.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "Failed to remove legacy API key file due to IO error");
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning(ex, "Failed to remove legacy API key file due to access permissions");
        }
    }

    /// <inheritdoc />
    public string? GetValidatedSptPath(string[] args)
    {
        return ValidateAndResolveSptPath(args, silent: false);
    }

    /// <inheritdoc />
    public string? ResolveSptPath(string[] args)
    {
        return ValidateAndResolveSptPath(args, silent: true);
    }

    private string? ValidateAndResolveSptPath(string[] args, bool silent)
    {
        if (!silent)
        {
            reporter.Banner();
            reporter.Heading("Validating SPT installation...");
        }

        string? basePath;
        if (args.Length == 0)
        {
            basePath = fileSystem.GetCurrentDirectory();
        }
        else
        {
            basePath = SecurityHelper.GetSafePath(args[0]);
            if (basePath is null)
            {
                if (!silent)
                {
                    reporter.Error("Error: Invalid path provided.");
                }
                return null;
            }
        }

        basePath = CheckModsExtended.Services.Utils.ModPathUtils.TrimTrailingSeparators(basePath);

        if (!fileSystem.DirectoryExists(basePath))
        {
            if (!silent)
            {
                reporter.DirectoryDoesNotExist(basePath);
            }
            return null;
        }

        var resolvedPath = CheckModsExtended.Services.Utils.ModPathUtils.TrimTrailingSeparators(
            ResolveNestedSptPath(basePath, silent)
        );

        if (!silent)
        {
            reporter.UsingPath(resolvedPath);
        }
        return resolvedPath;
    }

    private string ResolveNestedSptPath(string basePath, bool silent)
    {
        var possibleExecutables = new[]
        {
            "SPT.Server.exe",
            "SPTarkov.Server.Core.dll",
            "SPT.Server.Linux",
            "SPT.Server",
            "Aki.Server.exe",
            "Aki.Server",
        };

        // First check the base path for executables
        foreach (var exe in possibleExecutables)
        {
            if (fileSystem.FileExists(Path.Combine(basePath, exe)))
            {
                return basePath;
            }
        }

        // If not found, check immediate subdirectories (depth 1)
        try
        {
            var subDirs = fileSystem.GetDirectories(basePath);
            foreach (var dir in subDirs)
            {
                foreach (var exe in possibleExecutables)
                {
                    if (fileSystem.FileExists(Path.Combine(dir, exe)))
                    {
                        if (!silent)
                        {
                            reporter.Warning($"Auto-detected nested SPT folder: {Path.GetFileName(dir)}");
                        }
                        return dir;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            logger.LogWarning(ex, "Failed to inspect subdirectories for nested SPT installation");
        }

        return basePath;
    }
}
