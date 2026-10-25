namespace CheckModsExtended.Models;

/// <summary>
/// Represents a successful absence of data - the resource was not found but no error occurred.
/// </summary>
public readonly record struct NotFound;

/// <summary>
/// Represents a mod that exists but has no version compatible with the requested SPT version.
/// </summary>
/// <param name="Mod">The mod that was matched by GUID despite having no SPT-compatible version.</param>
public readonly record struct NoCompatibleVersion(ModSearchResult Mod);

/// <summary>
/// Represents an invalid input parameter.
/// </summary>
/// <param name="ParameterName">The name of the invalid parameter.</param>
/// <param name="Message">A description of what's wrong with the input.</param>
public readonly record struct InvalidInput(string ParameterName, string Message);

/// <summary>
/// Represents an invalid SPT version that doesn't exist in the Forge API.
/// </summary>
public readonly record struct InvalidSptVersion;

/// <summary>
/// Represents an API error with details about what went wrong.
/// </summary>
/// <param name="Message">A description of the error.</param>
/// <param name="StatusCode">The HTTP status code, if applicable.</param>
/// <param name="Exception">The underlying exception, if any.</param>
public readonly record struct ApiError(string Message, int? StatusCode = null, Exception? Exception = null);

/// <summary>
/// Represents a semantic version string that could not be parsed.
/// </summary>
/// <param name="VersionString">The raw string that failed to parse.</param>
/// <param name="Context">Context about where this version string came from (e.g., ModName, property).</param>
public readonly record struct InvalidSemVer(string? VersionString, string Context);

/// <summary>
/// Represents a download URL pointing to an unsupported host or landing page instead of a direct archive download.
/// </summary>
/// <param name="Url">The download URL that was rejected.</param>
/// <param name="Reason">The reason why the host or download response is unsupported.</param>
public readonly record struct UnsupportedDownloadHost(string Url, string Reason);

/// <summary>
/// Represents a downloaded archive that is corrupt, empty, or has invalid magic bytes.
/// </summary>
/// <param name="Path">The file path to the corrupted archive.</param>
/// <param name="Reason">The reason why the archive is considered corrupt.</param>
public readonly record struct CorruptArchive(string Path, string Reason);

/// <summary>
/// Represents an archive whose directory structure cannot be unambiguously mapped to the SPT installation.
/// </summary>
/// <param name="ModName">The name of the mod whose archive layout was ambiguous.</param>
/// <param name="Reason">The reason why the layout could not be determined.</param>
public readonly record struct AmbiguousArchiveLayout(string ModName, string Reason);

/// <summary>
/// Represents a failure during verification of an installed mod's version or structure.
/// </summary>
/// <param name="ModName">The name of the mod that failed verification.</param>
/// <param name="ExpectedVersion">The version expected to be installed.</param>
/// <param name="ActualVersion">The actual version detected after extraction, if any.</param>
/// <param name="Reason">A description of the verification failure.</param>
public readonly record struct InstallVerificationFailed(
    string ModName,
    string ExpectedVersion,
    string? ActualVersion,
    string Reason
);

/// <summary>
/// Represents an error encountered while creating, reading, or restoring a mod backup.
/// </summary>
/// <param name="ModName">The name of the mod involved in the backup or restore operation.</param>
/// <param name="Message">A description of what went wrong.</param>
/// <param name="Exception">The underlying exception, if any.</param>
public readonly record struct BackupRestoreError(string ModName, string Message, Exception? Exception = null);
