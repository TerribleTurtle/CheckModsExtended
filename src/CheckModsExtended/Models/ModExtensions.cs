using CheckModsExtended.Utils;

namespace CheckModsExtended.Models;

/// <summary>
/// Extension methods for pure immutable modifications to <see cref="Mod"/> records.
/// </summary>
public static class ModExtensions
{
    /// <summary>
    /// Updates the mod with API matched details.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="apiResult">The API search result containing mod details.</param>
    /// <returns>A new <see cref="Mod"/> instance with updated API information and Verified status.</returns>
    public static Mod WithApiMatch(this Mod mod, ModSearchResult apiResult)
    {
        return mod with
        {
            Api = mod.Api with
            {
                ApiModId = apiResult.Id,
                ApiName = apiResult.Name,
                ApiAuthor = apiResult.Owner,
                ApiSlug = apiResult.Slug,
                ApiUrl = apiResult.DetailUrl,
                ApiSourceCodeUrl = apiResult.SourceCodeUrl,
                ApiVersions = apiResult.Versions?.ToList().AsReadOnly(),
            },
            Status = ModStatus.Verified,
        };
    }

    /// <summary>
    /// Marks the mod as having no match found on the API.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <returns>A new <see cref="Mod"/> instance with NoMatch status.</returns>
    public static Mod MarkUnmatched(this Mod mod)
    {
        return mod with
        {
            Status = ModStatus.NoMatch,
            Api = new ForgeApiMetadata { ApiSourceCodeUrl = mod.Api.ApiSourceCodeUrl },
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.Unknown },
        };
    }

    /// <summary>
    /// Updates the mod indicating that a safe update is available.
    /// Automatically falls back to using the recommended version\'s link as the download link.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="update">The update information.</param>
    /// <returns>A new <see cref="Mod"/> instance with the available update details.</returns>
    public static Mod WithSafeToUpdate(this Mod mod, SafeToUpdateMod update)
    {
        var recommendedVersion = string.IsNullOrWhiteSpace(update.RecommendedVersion?.Version)
            ? null
            : update.RecommendedVersion.Version.Trim();
        UpdateStatus status;
        if (
            !string.IsNullOrWhiteSpace(recommendedVersion)
            && SemVer.AreVersionsEquivalent(mod.Local.LocalVersion, recommendedVersion)
        )
        {
            status = UpdateStatus.UpToDate;
        }
        else if (
            !string.IsNullOrWhiteSpace(recommendedVersion)
            && SemVer.CompareVersions(mod.Local.LocalVersion, recommendedVersion) > 0
        )
        {
            status = UpdateStatus.NewerInstalled;
        }
        else
        {
            status = UpdateStatus.UpdateAvailable;
        }

        return mod with
        {
            Update = mod.Update with
            {
                LatestVersion = recommendedVersion,
                DownloadLink = update.RecommendedVersion?.Link,
                UpdateStatus = status,
            },
        };
    }

    /// <summary>
    /// Updates the mod indicating that an update is blocked by other mods.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="blocked">The blocked update information.</param>
    /// <returns>A new <see cref="Mod"/> instance with the blocked update details.</returns>
    public static Mod WithBlocked(this Mod mod, BlockedUpdateMod blocked)
    {
        var latestVersion = string.IsNullOrWhiteSpace(blocked.LatestVersion?.Version)
            ? null
            : blocked.LatestVersion.Version.Trim();
        return mod with
        {
            Update = mod.Update with
            {
                LatestVersion = latestVersion,
                DownloadLink = blocked.LatestVersion?.Link,
                BlockingMods = blocked.BlockingMods,
                BlockReason = blocked.BlockReason,
                UpdateStatus = UpdateStatus.UpdateBlocked,
            },
        };
    }

    /// <summary>
    /// Updates the mod indicating it is currently up-to-date.
    /// Accepts an explicit download link since up-to-date mods may need to preserve their existing link.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="upToDate">The up-to-date information.</param>
    /// <param name="downloadLink">The download link to preserve or assign for the mod, if available.</param>
    /// <returns>A new <see cref="Mod"/> instance marked as up-to-date.</returns>
    public static Mod WithUpToDate(this Mod mod, UpToDateMod upToDate, string? downloadLink)
    {
        return mod with
        {
            Update = mod.Update with
            {
                LatestVersion = upToDate.Version,
                DownloadLink = downloadLink,
                UpdateStatus = UpdateStatus.UpToDate,
            },
        };
    }

    /// <summary>
    /// Updates the mod indicating it is incompatible with the current environment.
    /// Accepts an explicit download link since incompatible mods may need to preserve their existing link.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="incompatible">The incompatibility information.</param>
    /// <param name="downloadLink">The download link for a compatible release or existing target, if available.</param>
    /// <returns>A new <see cref="Mod"/> instance with the incompatibility reason.</returns>
    public static Mod WithIncompatible(this Mod mod, IncompatibleMod incompatible, string? downloadLink)
    {
        return mod with
        {
            Update = mod.Update with
            {
                IncompatibilityReason = incompatible.Reason,
                DownloadLink = downloadLink,
                UpdateStatus = UpdateStatus.Incompatible,
                IsLocalSptIncompatible = true,
                CompatibleVersionString = incompatible.LatestCompatibleVersion?.Version,
                LatestVersion = incompatible.LatestCompatibleVersion?.Version ?? mod.Update.LatestVersion,
            },
        };
    }

    /// <summary>
    /// Updates the mod indicating it is incompatible with the local SPT version.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="reason">The reason for incompatibility.</param>
    /// <param name="compatibleVersion">The specific version that would be compatible, if known.</param>
    /// <param name="downloadLink">The download link for the compatible version, if known.</param>
    /// <returns>A new <see cref="Mod"/> instance marked as locally SPT incompatible.</returns>
    public static Mod WithLocalSptIncompatible(
        this Mod mod,
        string reason,
        string? compatibleVersion = null,
        string? downloadLink = null
    )
    {
        return mod with
        {
            Update = mod.Update with
            {
                IsLocalSptIncompatible = true,
                UpdateStatus = UpdateStatus.Incompatible,
                IncompatibilityReason = reason,
                CompatibleVersionString = compatibleVersion,
                LatestVersion = compatibleVersion ?? mod.Update.LatestVersion,
                DownloadLink = downloadLink ?? mod.Update.DownloadLink,
            },
        };
    }

    /// <summary>
    /// Toggles the update suppression state of the mod.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="suppressed">Whether updates should be suppressed.</param>
    /// <param name="source">The source of the suppression.</param>
    /// <returns>A new <see cref="Mod"/> instance with the updated suppression state.</returns>
    public static Mod WithUpdateSuppressed(this Mod mod, bool suppressed, IgnoreSource? source = null)
    {
        return mod with { Update = mod.Update with { UpdateSuppressed = suppressed, UpdateSuppressedSource = source } };
    }

    /// <summary>
    /// Updates the mod with dependency delta changes required for an update.
    /// </summary>
    /// <param name="mod">The mod to modify.</param>
    /// <param name="delta">The dependency changes delta.</param>
    /// <returns>A new <see cref="Mod"/> instance containing the dependency delta.</returns>
    public static Mod WithUpdateDependencyChanges(this Mod mod, UpdateDependencyDelta delta)
    {
        return mod with { Update = mod.Update with { UpdateDependencyChanges = delta } };
    }

    /// <summary>
    /// Determines whether the mod has an unsuppressed, unblocked target update version (even if no direct download link is available).
    /// </summary>
    /// <param name="mod">The mod to evaluate.</param>
    /// <returns>
    /// <c>true</c> if the mod is not suppressed or blocked and either has <see cref="UpdateStatus.UpdateAvailable"/>
    /// or has <see cref="UpdateStatus.Incompatible"/> with a compatible version; otherwise <c>false</c>.
    /// </returns>
    public static bool HasUpdateCandidate(this Mod mod)
    {
        if (
            mod.Update.UpdateSuppressed
            || !string.IsNullOrWhiteSpace(mod.Update.BlockReason)
            || mod.Update.BlockingMods is { Count: > 0 }
        )
        {
            return false;
        }

        if (mod.Update.UpdateStatus == UpdateStatus.UpdateAvailable)
        {
            return !string.IsNullOrWhiteSpace(mod.Update.LatestVersion);
        }

        return mod.Update.UpdateStatus == UpdateStatus.Incompatible
            && !string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString);
    }

    /// <summary>
    /// Determines whether the mod is eligible for automatic update installation.
    /// </summary>
    /// <param name="mod">The mod to evaluate.</param>
    /// <returns>
    /// <c>true</c> if the mod is not suppressed or blocked, has a non-empty download link, and either has
    /// <see cref="UpdateStatus.UpdateAvailable"/> or has <see cref="UpdateStatus.Incompatible"/> with a compatible version;
    /// otherwise <c>false</c>.
    /// </returns>
    public static bool IsEligibleForInstall(this Mod mod)
    {
        return mod.HasUpdateCandidate() && !string.IsNullOrWhiteSpace(mod.Update.DownloadLink);
    }
}
