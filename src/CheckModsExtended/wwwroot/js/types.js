/**
 * Shared JSDoc wire-contract type definitions matching the camelCase JSON DTOs
 * serialized by the CheckModsExtended ASP.NET Core backend.
 *
 * This module contains no runtime code; import types via JSDoc `import('../types.js').TypeName`.
 */

/**
 * @typedef {Object} BlockingModDto
 * @property {number} modId - Forge API ID of the blocking mod.
 * @property {string} name - Display name of the blocking mod.
 * @property {string} constraint - Version constraint that prevents updating.
 */

/**
 * @typedef {Object} DependencyChangeDto
 * @property {number} modId - Forge API ID of the dependency.
 * @property {string} slug - Forge URL slug of the dependency.
 * @property {string} name - Display name of the dependency.
 * @property {string} recommendedVersion - Recommended dependency version string.
 * @property {string|null} installedVersion - Currently installed local version, if present.
 * @property {'NotInstalled'|'InstalledOutdated'|'InstalledOk'} installState - Install state descriptor (`'NotInstalled'`, `'InstalledOutdated'`, `'InstalledOk'`).
 * @property {boolean} conflict - Whether this dependency conflicts with the current installation.
 * @property {string|null} downloadLink - Direct download link for the dependency, if available.
 */

/**
 * @typedef {Object} ModDto
 * @property {number|null} id - Matched Forge API mod ID, or `null` if unmatched.
 * @property {string} name - Canonical display name (API name when verified, otherwise local name).
 * @property {string} localName - Mod name extracted from local files.
 * @property {string} author - Mod author name.
 * @property {string} localVersion - Locally installed version string.
 * @property {string} latestVersion - Latest available version string on Forge (or `'Unknown'`).
 * @property {string} status - Update status (`'UpToDate'`, `'UpdateAvailable'`, `'UpdateBlocked'`, `'Incompatible'`, `'NewerInstalled'`, `'NoVersionsFound'`, `'Unknown'`).
 * @property {boolean} isServerMod - Whether the primary component is a server mod.
 * @property {string|null} modUrl - Forge detail page URL, if verified.
 * @property {string|null} downloadUrl - Direct archive download URL, if available.
 * @property {string|null} [incompatibilityReason] - Reason the installed version is incompatible with the active SPT version.
 * @property {string|null} [compatibleVersion] - Latest Forge version compatible with the active SPT version, if one exists.
 * @property {string|null} [blockReason] - Reason an update is blocked, if applicable.
 * @property {BlockingModDto[]|null} [blockingMods] - Mods blocking an update to the latest version.
 * @property {DependencyChangeDto[]|null} [addedDependencies] - Dependencies required or added by the target update.
 * @property {DependencyChangeDto[]|null} [removedDependencies] - Dependencies removed by the target update.
 * @property {string|null} [sourceCodeUrl] - Source repository URL (e.g., GitHub), if known.
 * @property {string|null} [localSptVersion] - SPT version constraint declared in local metadata, if any.
 * @property {boolean} [hasWarnings] - Whether local metadata or loading warnings were recorded.
 * @property {boolean} [isDuplicate] - Whether duplicate local installations were detected.
 * @property {string[]|null} [loadWarnings] - Human-readable metadata or loading warning messages.
 * @property {boolean} [isIgnored] - Whether the current update is suppressed via the ignore list.
 * @property {boolean} [isPaired] - Whether this entry represents a paired client+server mod.
 * @property {string|null} [localDirectory] - Local directory path containing the mod.
 * @property {string|null} [ignoreSource] - Suppression source (`'User'` or `'Remote'`), if ignored.
 * @property {boolean} [needsConfirmation] - Whether a low-confidence Forge match awaits user confirmation.
 * @property {number|null} [confidenceScore] - Match confidence score (1–100) for pending confirmations.
 * @property {number|null} [candidateApiModId] - Candidate Forge API mod ID awaiting confirmation.
 * @property {string|null} [candidateApiName] - Candidate Forge mod name awaiting confirmation.
 * @property {string|null} [candidateApiAuthor] - Candidate Forge mod author awaiting confirmation.
 * @property {string|null} [candidateApiSlug] - Candidate Forge mod slug awaiting confirmation.
 * @property {string|null} [localGuid] - Locally extracted mod GUID.
 * @property {string|null} [filePath] - Primary local DLL or manifest file path.
 * @property {string|null} [pairedComponentPath] - Companion component path for paired mods.
 * @property {string[]|null} [alternateGuids] - Additional GUIDs associated with consolidated or paired components.
 */

/**
 * @typedef {Object} MisplacedModDto
 * @property {string} name - Detected mod name.
 * @property {string} version - Detected mod version string.
 * @property {string} filePath - Absolute path to the misplaced mod file.
 * @property {boolean} isServerMod - Whether the misplaced artifact is a server mod.
 */

/**
 * @typedef {Object} CrossInstalledDirectoryDto
 * @property {string} directory - Directory containing multiple unrelated or nested mods.
 * @property {MisplacedModDto[]} mods - Mods detected inside the directory.
 * @property {boolean} ambiguous - Whether the directory mixes unrelated mods rather than a single nested mod.
 */

/**
 * @typedef {Object} MisplacedModReportDto
 * @property {MisplacedModDto[]} wrongFolder - Mods installed in the wrong root folder (client vs server).
 * @property {CrossInstalledDirectoryDto[]} crossInstalled - Directories containing nested or mixed mod installations.
 */

/**
 * @typedef {Object} ScanResponse
 * @property {ModDto[]} mods - Analyzed mods from the scan.
 * @property {MisplacedModReportDto|null} misplacedMods - Misplaced and cross-installed mod report, if any.
 * @property {string|null} sptVersion - Detected SPT version string, if available.
 * @property {number} pendingConfirmationCount - Number of low-confidence matches awaiting user confirmation.
 */

/**
 * @typedef {Object} ScanCacheRecord
 * @property {string} cachedAtUtc - ISO-8601 UTC timestamp when the snapshot was persisted.
 * @property {string|null} sptPath - SPT installation root directory associated with the snapshot.
 * @property {ScanResponse} response - Cached scan response payload.
 */

/**
 * @typedef {Object} LocalScanResponse
 * @property {ModDto[]} mods - Locally reconciled mods read from disk.
 * @property {MisplacedModReportDto|null} [misplacedMods] - Misplaced and cross-installed mod report, if any.
 */

/**
 * @typedef {Object} ScanProgress
 * @property {string} text - Human-readable status description of the current activity.
 * @property {number|null} progress - Overall completion percentage (0–100), if known.
 * @property {string|null} [phase] - Structured workflow phase identifier (`WebScanPhase`).
 * @property {number|null} [current] - Current item or step index within the active phase.
 * @property {number|null} [total] - Total item or step count within the active phase.
 * @property {string|null} [activeItem] - Name or identifier of the item currently being processed.
 * @property {boolean} [isRateLimited] - Whether execution is currently paused for an API rate-limit cooldown.
 * @property {number|null} [rateLimitRetrySeconds] - Remaining rate-limit cooldown duration in seconds.
 * @property {number} [runId] - Monotonically increasing run identifier for the active operation.
 * @property {boolean} [isCompleted] - Whether the tracked operation run has finished.
 */

/**
 * @typedef {Object} StatusResponse
 * @property {string} status - Current application readiness status.
 * @property {string} version - Running CheckModsExtended semantic version.
 * @property {string|null} sptVersion - Detected SPT version for the active installation, if valid.
 * @property {string|null} latestAppVersion - Latest CheckModsExtended release version on GitHub, if checked.
 * @property {boolean} appUpdateAvailable - Whether a newer CheckModsExtended release is available.
 * @property {string|null} [sptPath] - Active SPT installation root directory path, if resolved.
 */

/**
 * @typedef {Object} PlannedFileAction
 * @property {string} sourceRelativePath - Relative path inside the extracted update archive.
 * @property {string} targetAbsolutePath - Destination path in the SPT installation.
 * @property {boolean} isServerComponent - Whether the file belongs to a server mod component.
 * @property {boolean} isConfigFile - Whether the file is treated as a user configuration file.
 * @property {boolean} willWriteDotNew - Whether the file will be written alongside an existing config as `.new`.
 */

/**
 * @typedef {Object} ConfigDiffNotice
 * @property {string} configRelativePath - Relative path of the preserved user configuration file.
 * @property {string} dotNewPath - Path of the extracted `.new` default configuration file.
 * @property {string[]} addedKeysOrSections - New keys or sections detected in the incoming default config.
 */

/**
 * @typedef {Object} ModInstallResult
 * @property {string} modName - Canonical name of the mod updated or planned.
 * @property {number|null} apiModId - Forge API mod ID, if known.
 * @property {string} oldVersion - Version installed before the update.
 * @property {string} newVersion - Target version planned or installed.
 * @property {boolean} success - Whether planning or installation succeeded.
 * @property {boolean} rolledBack - Whether a failed installation was rolled back from backup.
 * @property {boolean} authorUnbumpedVersionWarning - Whether the installed artifact kept an unbumped internal version string.
 * @property {string|null} errorMessage - Error details when planning, installation, or rollback failed.
 * @property {string|null} backupPath - Path to the pre-update backup archive, if created.
 * @property {ConfigDiffNotice[]} configNotices - Configuration diff notices generated during installation.
 * @property {PlannedFileAction[]|null} [plannedActions] - Planned file deployment actions.
 * @property {string[]|null} [targetDirectoriesToClean] - Directories scheduled for cleanup prior to deployment.
 */

/**
 * @typedef {Object} UpdateModsRequest
 * @property {number[]|null} [modIds] - Optional list of Forge API mod IDs to target.
 * @property {string[]|null} [modNames] - Optional list of display or local mod names to target.
 * @property {'all'|'server'|'client'|string} [componentFilter='all'] - Component scope to install.
 * @property {boolean} [keepExtraFiles=false] - Whether to retain unmatched existing non-config files.
 * @property {boolean} [createBackup=true] - Whether to create a pre-update backup archive before modifying disk.
 */

/**
 * @typedef {Object} UpdateModsResponse
 * @property {ModInstallResult[]} results - Per-mod dry-run plan or installation results.
 */

/**
 * @typedef {Object} ModBackupEntry
 * @property {string} backupZipPath - Absolute path to the backup `.zip` archive.
 * @property {number|null} apiModId - Forge API mod ID, if known.
 * @property {string} modName - Canonical mod name.
 * @property {string} version - Backed-up mod version string.
 * @property {string} createdAtUtc - ISO-8601 UTC timestamp when the backup was created.
 * @property {string[]} backedUpRelativePaths - Relative paths preserved inside the backup archive.
 * @property {string|null} [sptPath] - SPT installation root path this backup belongs to, or `null` for legacy pathless backups.
 */

/**
 * @typedef {Object} BackupsResponse
 * @property {ModBackupEntry[]} backups - Available mod backup records.
 */

/**
 * @typedef {Object} CreateBackupRequest
 * @property {number[]|null} [modIds] - Optional list of Forge API mod IDs to back up.
 * @property {string[]|null} [modNames] - Optional list of display or local mod names to back up.
 * @property {boolean} [allMods=false] - Whether to back up all installed mods.
 */

/**
 * @typedef {Object} CreateBackupResponse
 * @property {ModBackupEntry[]} created - Backup entries created by the request.
 * @property {string[]} errors - Per-mod backup errors encountered, if any.
 * @property {string} message - Status message summarizing the backup operation.
 */

/**
 * @typedef {Object} RestoreBackupRequest
 * @property {string|null} [backupZipPath] - Explicit path to the backup `.zip` archive to restore.
 * @property {string|null} [modIdOrName] - Mod ID or name filter used to locate the latest backup when path is omitted.
 */

/**
 * @typedef {Object} RestoreBackupResponse
 * @property {string} modName - Name of the restored mod.
 * @property {string} restoredVersion - Version restored from the backup archive.
 * @property {string} backupZipPath - Path of the restored backup archive.
 * @property {string} message - Status message describing the restoration.
 * @property {ModDto|null} [updatedMod] - Re-evaluated mod DTO synchronized after restoration, if matched in state.
 */

/**
 * @typedef {Object} ConfirmedMatchDto
 * @property {string} localGuid - Local mod GUID.
 * @property {number} apiModId - Linked Forge API mod ID.
 * @property {string|null} [localName] - Local mod display name, if known.
 * @property {string|null} [apiName] - Forge mod display name, if known.
 */

/**
 * @typedef {Object} IgnoredUpdate
 * @property {number} apiModId - Forge API mod ID.
 * @property {string} localVersion - Locally installed version string.
 * @property {string} ignoredLatestVersion - Suppressed remote latest version string.
 * @property {string|null} [name] - Display name of the mod.
 * @property {string|null} [guid] - Local mod GUID.
 * @property {number|string} [source] - Suppression source (`0`/`'User'` or `1`/`'Remote'`).
 * @property {string|null} [dismissedUtc] - ISO-8601 UTC timestamp when the update was dismissed.
 */

/**
 * @typedef {Object} SetSptPathResponse
 * @property {string} sptPath - Normalized full path to the active SPT installation.
 * @property {string} sptVersion - Detected SPT version string.
 * @property {boolean} valid - Whether the target directory is a valid SPT installation.
 */

/**
 * @typedef {Object} PickFolderResponse
 * @property {string|null} path - Selected directory path, or `null` when cancelled or unsupported.
 * @property {boolean} cancelled - Whether the dialog was cancelled without selecting a folder.
 * @property {boolean} supported - Whether native OS folder picking is supported on the host platform.
 */

/**
 * @typedef {Object} DiagExportResponse
 * @property {string} archivePath - Path to the exported diagnostic `.zip` bundle.
 * @property {string} message - Status message describing the exported archive.
 */

/**
 * @typedef {Object} MessageResponse
 * @property {string} message - Human-readable status message returned by the endpoint.
 */

export {};
