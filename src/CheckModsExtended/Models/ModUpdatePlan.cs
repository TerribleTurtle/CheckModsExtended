using System;
using System.Collections.Generic;

namespace CheckModsExtended.Models;

/// <summary>
/// Supported archive container formats for downloaded mod packages.
/// </summary>
public enum ArchiveFormat
{
    /// <summary>Standard Zip archive (.zip).</summary>
    Zip,

    /// <summary>7-Zip archive (.7z).</summary>
    SevenZip,

    /// <summary>RAR archive (.rar).</summary>
    Rar,

    /// <summary>Unknown or unrecognized format.</summary>
    Unknown,
}

/// <summary>
/// Represents a downloaded mod archive package stored on disk.
/// </summary>
/// <param name="FilePath">The absolute local path to the downloaded archive file.</param>
/// <param name="Format">The detected archive container format.</param>
/// <param name="SizeBytes">The total size of the archive in bytes.</param>
public sealed record DownloadedArchive(string FilePath, ArchiveFormat Format, long SizeBytes);

/// <summary>
/// Represents a single file copy or update action planned during mod extraction.
/// </summary>
/// <param name="SourceRelativePath">The relative path of the file inside the extracted archive.</param>
/// <param name="TargetAbsolutePath">The absolute destination path where the file will be placed in the SPT installation.</param>
/// <param name="IsServerComponent">Indicates whether the file belongs to a server-side mod component.</param>
/// <param name="IsConfigFile">Indicates whether the file is a user-configurable file.</param>
/// <param name="WillWriteDotNew">Indicates whether the file will be written with a .new suffix to avoid overwriting existing config.</param>
public sealed record PlannedFileAction(
    string SourceRelativePath,
    string TargetAbsolutePath,
    bool IsServerComponent,
    bool IsConfigFile,
    bool WillWriteDotNew
);

/// <summary>
/// Describes configuration differences detected when preserving existing user settings.
/// </summary>
/// <param name="ConfigRelativePath">The relative path of the existing configuration file.</param>
/// <param name="DotNewPath">The path of the newly extracted .new configuration file.</param>
/// <param name="AddedKeysOrSections">New keys or sections introduced in the updated version.</param>
public sealed record ConfigDiffNotice(
    string ConfigRelativePath,
    string DotNewPath,
    IReadOnlyList<string> AddedKeysOrSections
);

/// <summary>
/// Complete execution plan for updating an installed mod to a new version.
/// </summary>
/// <param name="Mod">The mod being updated.</param>
/// <param name="SptPath">The root directory of the SPT installation.</param>
/// <param name="Actions">The collection of planned file copy/move actions.</param>
/// <param name="TargetDirectoriesToClean">Old directories to remove before deploying new files.</param>
public sealed record ModUpdatePlan(
    Mod Mod,
    string SptPath,
    IReadOnlyList<PlannedFileAction> Actions,
    IReadOnlyList<string> TargetDirectoriesToClean
);

/// <summary>
/// Metadata record describing a single archive backup of a mod.
/// </summary>
/// <param name="BackupZipPath">The absolute path to the backup zip file.</param>
/// <param name="ApiModId">The Forge API ID of the mod, if known.</param>
/// <param name="ModName">The canonical name of the mod.</param>
/// <param name="Version">The version of the mod that was backed up.</param>
/// <param name="CreatedAtUtc">Timestamp when the backup was created.</param>
/// <param name="BackedUpRelativePaths">Relative file paths preserved inside the backup archive.</param>
/// <param name="SptPath">The SPT installation root path this backup belongs to, or null for legacy global backups.</param>
public sealed record ModBackupEntry(
    string BackupZipPath,
    int? ApiModId,
    string ModName,
    string Version,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<string> BackedUpRelativePaths,
    string? SptPath = null
);

/// <summary>
/// Result summary produced after executing a mod update installation.
/// </summary>
/// <param name="ModName">The name of the mod that was updated or attempted.</param>
/// <param name="ApiModId">The Forge API ID of the mod, if known.</param>
/// <param name="OldVersion">The version installed prior to update.</param>
/// <param name="NewVersion">The target version intended for installation.</param>
/// <param name="Success">Whether the update succeeded and passed verification.</param>
/// <param name="RolledBack">Whether the installation failed and was rolled back to backup.</param>
/// <param name="AuthorUnbumpedVersionWarning">Whether the author failed to bump the internal version string.</param>
/// <param name="ErrorMessage">Error details if installation or rollback failed.</param>
/// <param name="BackupPath">Path to the backup zip created before updating, if any.</param>
/// <param name="ConfigNotices">List of notices regarding configuration changes or .new files.</param>
/// <param name="PlannedActions">The collection of planned file actions, if available.</param>
/// <param name="TargetDirectoriesToClean">Target directories cleaned or planned to be cleaned, if available.</param>
public sealed record ModInstallResult(
    string ModName,
    int? ApiModId,
    string OldVersion,
    string NewVersion,
    bool Success,
    bool RolledBack,
    bool AuthorUnbumpedVersionWarning,
    string? ErrorMessage,
    string? BackupPath,
    IReadOnlyList<ConfigDiffNotice> ConfigNotices,
    IReadOnlyList<PlannedFileAction>? PlannedActions = null,
    IReadOnlyList<string>? TargetDirectoriesToClean = null
);
