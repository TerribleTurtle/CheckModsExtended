using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;
using SemanticVersioning;

namespace CheckModsExtended.Services;

/// <summary>
/// Service responsible for SPT installation validation.
/// </summary>
public sealed class SptInstallationService(
    ISptVersionClient forgeApiService,
    IModScannerService scannerService,
    IModCheckReporter reporter,
    ILogger<SptInstallationService> logger,
    IFileSystem fileSystem
) : ISptInstallationService
{
    /// <inheritdoc />
    public async Task<SemanticVersioning.Version?> GetAndValidateSptVersionAsync(
        string sptPath,
        CancellationToken cancellationToken = default
    )
    {
        logger.LogDebug("Validating SPT installation at: {SptPath}", sptPath);

        var possiblePaths = new[]
        {
            Path.Combine(sptPath, "SPT.Server.exe"),
            Path.Combine(sptPath, "SPTarkov.Server.Core.dll"),
            Path.Combine(sptPath, "SPT.Server.Linux"),
            Path.Combine(sptPath, "SPT.Server"),
            Path.Combine(sptPath, "Aki.Server.exe"),
            Path.Combine(sptPath, "Aki.Server"),
        };
        string? foundCorePath = null;
        try
        {
            foreach (var path in possiblePaths)
            {
                if (fileSystem.FileExists(path))
                {
                    foundCorePath = path;
                    break;
                }
            }

            if (foundCorePath == null)
            {
                logger.LogError("SPT core executable/DLL not found in {SptPath}", sptPath);
                reporter.Error(
                    "Error: Could not find SPT installation. Run this file in your root SPT directory, or provide the SPT path as an argument."
                );
                return null;
            }
        }
        catch (System.Exception ex) when (ex is System.IO.IOException || ex is System.UnauthorizedAccessException)
        {
            logger.LogError(ex, "Error");
            reporter.Error("Could not access SPT core files");
            return null;
        }

        var localSptVersionStr = scannerService.GetSptVersion(sptPath);

        if (string.IsNullOrWhiteSpace(localSptVersionStr))
        {
            logger.LogError("Could not extract SPT version from core files");
            reporter.Error($"Error: SPT version not found in {Path.GetFileName(foundCorePath)}.");
            return null;
        }

        logger.LogDebug("Found local SPT version: {SptVersion}", localSptVersionStr);

        reporter.ValidatingSptVersion(localSptVersionStr);

        var validationResult = await forgeApiService.ValidateSptVersionAsync(localSptVersionStr, cancellationToken);

        var isValid = validationResult.Match(
            valid => valid,
            _ => false, // InvalidSptVersion
            _ => false // ApiError
        );

        if (!isValid)
        {
            validationResult.Switch(
                _ => { },
                _ => reporter.Error("Failed. SPT version not recognized by Forge API."),
                apiError => reporter.ApiError(apiError)
            );

            return null;
        }

        var localSptVersionResult = SemVer.TryParse(localSptVersionStr, "SptInstallationService");
        if (!localSptVersionResult.TryPickT0(out var localSptVersion, out _))
        {
            logger.LogError("Could not parse SPT version '{SptVersion}'", localSptVersionStr);
            reporter.Error($"Failed. Could not parse SPT version '{localSptVersionStr}'.");
            return null;
        }

        reporter.Success("OK");
        return localSptVersion;
    }

    /// <inheritdoc />
    public async Task<List<SptVersionResult>> CheckForSptUpdatesAsync(
        SemanticVersioning.Version currentVersion,
        CancellationToken cancellationToken = default
    )
    {
        logger.LogDebug("Checking for SPT updates. Current version: {CurrentVersion}", currentVersion);

        var versionsResult = await forgeApiService.GetAllSptVersionsAsync(cancellationToken);

        return versionsResult.Match(
            versions =>
            {
                // Filter to versions newer than the current version, skipping any that can't be parsed.
                var newerVersions = versions
                    .Select(v =>
                    {
                        var parsed = SemVer.TryParse(v.Version, "SptUpdateCheck");
                        return (Raw: v, ParsedResult: parsed);
                    })
                    .Where(x => x.ParsedResult.TryPickT0(out var ver, out _) && ver > currentVersion)
                    .OrderByDescending(x => x.ParsedResult.AsT0)
                    .Select(x => x.Raw)
                    .ToList();

                logger.LogDebug("Found {Count} newer SPT versions", newerVersions.Count);
                return newerVersions;
            },
            apiError =>
            {
                logger.LogWarning("Failed to check for SPT updates: {Error}", apiError.Message);
                return [];
            }
        );
    }
}
