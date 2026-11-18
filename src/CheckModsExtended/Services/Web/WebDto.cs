using System.Collections.Generic;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Response returned from the status API endpoint.
/// </summary>
/// <param name="Status">The current application status.</param>
/// <param name="Version">The application version.</param>
/// <param name="SptVersion">The detected SPT version, if available.</param>
/// <param name="LatestAppVersion">The latest available application version, if checked.</param>
/// <param name="AppUpdateAvailable">Whether an application update is available.</param>
/// <param name="SptPath">The active SPT installation path, if resolved.</param>
public sealed record StatusResponse(
    string Status,
    string Version,
    string? SptVersion,
    string? LatestAppVersion,
    bool AppUpdateAvailable,
    string? SptPath = null
);

/// <summary>
/// Response returned from the local scan API endpoint.
/// </summary>
public sealed record LocalScanResponse(List<ModDto> Mods);

/// <summary>
/// Response returned from the scan API endpoint.
/// </summary>
public sealed record ScanResponse(
    List<ModDto> Mods,
    MisplacedModReportDto? MisplacedMods,
    string? SptVersion,
    int PendingConfirmationCount = 0
);

/// <summary>
/// Represents a required or removed dependency for a mod update.
/// </summary>
public sealed record DependencyChangeDto(
    int ModId,
    string Slug,
    string Name,
    string RecommendedVersion,
    string? InstalledVersion,
    string InstallState,
    bool Conflict,
    string? DownloadLink
);

/// <summary>
/// Represents a mod that is blocking an update.
/// </summary>
public sealed record BlockingModDto(int ModId, string Name, string Constraint);

/// <summary>
/// Data transfer object representing a mod and its update status.
/// </summary>
public sealed record ModDto(
    int? Id,
    string Name,
    string LocalName,
    string Author,
    string LocalVersion,
    string LatestVersion,
    string Status,
    bool IsServerMod,
    string? ModUrl,
    string? DownloadUrl,
    string? IncompatibilityReason = null,
    string? CompatibleVersion = null,
    string? BlockReason = null,
    List<BlockingModDto>? BlockingMods = null,
    List<DependencyChangeDto>? AddedDependencies = null,
    List<DependencyChangeDto>? RemovedDependencies = null,
    string? SourceCodeUrl = null,
    string? LocalSptVersion = null,
    bool HasWarnings = false,
    bool IsDuplicate = false,
    IReadOnlyList<string>? LoadWarnings = null,
    bool IsIgnored = false,
    bool IsPaired = false,
    string? LocalDirectory = null,
    string? IgnoreSource = null,
    bool NeedsConfirmation = false,
    int? ConfidenceScore = null,
    int? CandidateApiModId = null,
    string? CandidateApiName = null,
    string? CandidateApiAuthor = null,
    string? CandidateApiSlug = null,
    string? LocalGuid = null,
    string? FilePath = null,
    string? PairedComponentPath = null,
    IReadOnlyList<string>? AlternateGuids = null
);

public sealed record MisplacedModDto(string Name, string Version, string FilePath, bool IsServerMod);

public sealed record CrossInstalledDirectoryDto(string Directory, IReadOnlyList<MisplacedModDto> Mods, bool Ambiguous);

public sealed record MisplacedModReportDto(
    IReadOnlyList<MisplacedModDto> WrongFolder,
    IReadOnlyList<CrossInstalledDirectoryDto> CrossInstalled
);

public sealed record ExportModDto(
    string Name,
    string Author,
    string LocalVersion,
    string? LatestVersion,
    string Status,
    string Type,
    bool IsPaired,
    IReadOnlyList<string>? Dependencies
);

/// <summary>
/// Request payload for ignoring a mod update.
/// </summary>
public sealed record IgnoreRequest(
    int Id,
    string LocalVersion,
    string LatestVersion,
    string? Name = null,
    string? LocalGuid = null
);

/// <summary>
/// Generic message response.
/// </summary>
public sealed record MessageResponse(string Message);

/// <summary>
/// Generic error response.
/// </summary>
public sealed record ErrorResponse(string Error);

public sealed record OpenSystemRequest(string Target);

/// <summary>
/// Request body for the mod match confirmation endpoint.
/// </summary>
/// <param name="LocalGuid">The local GUID of the mod to confirm or reject.</param>
/// <param name="Accept">True to confirm the match, false to reject it.</param>
/// <param name="ApiModId">Optional explicit Forge API mod ID when re-linking a previously unlinked mod.</param>
public sealed record ConfirmMatchRequest(string LocalGuid, bool Accept, int? ApiModId = null);

/// <summary>
/// Request body for unlinking a previously confirmed mod match.
/// </summary>
/// <param name="LocalGuid">The local GUID of the mod to unlink.</param>
public sealed record UnlinkMatchRequest(string LocalGuid);

/// <summary>
/// Represents a persisted user-confirmed match between a local mod and a Forge mod.
/// </summary>
/// <param name="LocalGuid">The local mod GUID.</param>
/// <param name="ApiModId">The linked Forge API mod ID.</param>
/// <param name="LocalName">Optional local mod display name.</param>
/// <param name="ApiName">Optional Forge mod display name.</param>
public sealed record ConfirmedMatchDto(
    string LocalGuid,
    int ApiModId,
    string? LocalName = null,
    string? ApiName = null
);

/// <summary>
/// Request payload for planning or executing mod updates.
/// </summary>
/// <param name="ModIds">Optional list of Forge API mod IDs to update.</param>
/// <param name="ModNames">Optional list of mod names to update (matched against display name or local name).</param>
/// <param name="ComponentFilter">Filter indicating which components to install: "all", "server", or "client".</param>
/// <param name="KeepExtraFiles">If true, suppresses deletion of existing non-config files in target directories.</param>
/// <param name="CreateBackup">If true, creates a zip backup before modifying installation files to enable rollback on failure.</param>
public sealed record UpdateModsRequest(
    IReadOnlyList<int>? ModIds = null,
    IReadOnlyList<string>? ModNames = null,
    string ComponentFilter = "all",
    bool KeepExtraFiles = false,
    bool CreateBackup = true
);

/// <summary>
/// Response returned from update planning or execution API endpoints.
/// </summary>
/// <param name="Results">The list of mod installation or dry-run results.</param>
public sealed record UpdateModsResponse(IReadOnlyList<ModInstallResult> Results);

/// <summary>
/// Response returned from the backups API endpoint containing available mod backups.
/// </summary>
/// <param name="Backups">Collection of mod backup records.</param>
public sealed record BackupsResponse(IReadOnlyList<ModBackupEntry> Backups);

/// <summary>
/// Request payload to restore a mod backup archive.
/// </summary>
/// <param name="BackupZipPath">Optional explicit path to the backup zip file to restore.</param>
/// <param name="ModIdOrName">Optional mod ID or name filter to locate the backup if path is omitted.</param>
public sealed record RestoreBackupRequest(string? BackupZipPath = null, string? ModIdOrName = null);

/// <summary>
/// Response returned after successfully restoring a mod backup.
/// </summary>
/// <param name="ModName">The name of the mod that was restored.</param>
/// <param name="RestoredVersion">The version of the mod restored from backup.</param>
/// <param name="BackupZipPath">The path to the backup zip archive that was restored.</param>
/// <param name="Message">User-friendly status message describing the restoration.</param>
public sealed record RestoreBackupResponse(
    string ModName,
    string RestoredVersion,
    string BackupZipPath,
    string Message
);

/// <summary>
/// Request payload to create backups for specific mods or all installed mods.
/// </summary>
/// <param name="ModIds">Optional collection of API mod IDs to back up.</param>
/// <param name="ModNames">Optional collection of mod display or local names to back up.</param>
/// <param name="AllMods">Whether to back up all installed mods.</param>
public sealed record CreateBackupRequest(
    IReadOnlyList<int>? ModIds = null,
    IReadOnlyList<string>? ModNames = null,
    bool AllMods = false
);

/// <summary>
/// Response returned after creating mod backups.
/// </summary>
/// <param name="Created">The list of created backup entries.</param>
/// <param name="Errors">Any error messages encountered while backing up individual mods.</param>
/// <param name="Message">User-friendly status message describing the result.</param>
public sealed record CreateBackupResponse(
    IReadOnlyList<ModBackupEntry> Created,
    IReadOnlyList<string> Errors,
    string Message
);

/// <summary>
/// Request payload to switch or set the active SPT installation path.
/// </summary>
/// <param name="Path">The target SPT installation directory path.</param>
public sealed record SetSptPathRequest(string Path);

/// <summary>
/// Response returned after successfully setting the active SPT installation path.
/// </summary>
/// <param name="SptPath">The normalized full path to the SPT installation.</param>
/// <param name="SptVersion">The detected SPT version.</param>
/// <param name="Valid">Whether the target directory is a valid SPT installation.</param>
public sealed record SetSptPathResponse(string SptPath, string SptVersion, bool Valid);

/// <summary>
/// Request payload for exporting a diagnostic bundle to an optional custom directory or file path.
/// </summary>
/// <param name="OutputDirectory">Optional destination directory or .zip file path.</param>
public sealed record DiagExportRequest(string? OutputDirectory = null);

/// <summary>
/// Response returned after exporting a diagnostic bundle.
/// </summary>
/// <param name="ArchivePath">The path to the exported diagnostic zip archive.</param>
/// <param name="Message">Status message describing the exported archive.</param>
public sealed record DiagExportResponse(string ArchivePath, string Message);

/// <summary>
/// Represents a single subdirectory entry returned when browsing local folders.
/// </summary>
/// <param name="Name">The folder display name.</param>
/// <param name="Path">The full absolute path to the folder.</param>
/// <param name="IsSptRoot">Whether this folder appears to contain an SPT installation.</param>
public sealed record DirectoryEntryDto(string Name, string Path, bool IsSptRoot);

/// <summary>
/// Response returned from the directory browsing API endpoint.
/// </summary>
/// <param name="CurrentPath">The normalized absolute path currently being browsed.</param>
/// <param name="ParentPath">The parent directory path, or null if at the filesystem root.</param>
/// <param name="IsCurrentSptRoot">Whether the current directory appears to contain an SPT installation.</param>
/// <param name="Drives">Available local drive roots on the host system.</param>
/// <param name="Directories">Immediate subdirectories within the current directory.</param>
public sealed record DirectoryBrowseResponse(
    string CurrentPath,
    string? ParentPath,
    bool IsCurrentSptRoot,
    IReadOnlyList<string> Drives,
    IReadOnlyList<DirectoryEntryDto> Directories
);

/// <summary>
/// Request payload for opening the native OS folder picker dialog.
/// </summary>
/// <param name="InitialPath">Optional starting directory path for the dialog.</param>
public sealed record PickFolderRequest(string? InitialPath = null);

/// <summary>
/// Response returned from the native OS folder picker endpoint.
/// </summary>
/// <param name="Path">The selected directory path, or null if cancelled.</param>
/// <param name="Cancelled">Whether the dialog was cancelled or closed without selecting a folder.</param>
/// <param name="Supported">Whether native OS folder dialogs are supported in the current environment.</param>
public sealed record PickFolderResponse(string? Path, bool Cancelled, bool Supported = true);
