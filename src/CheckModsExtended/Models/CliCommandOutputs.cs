namespace CheckModsExtended.Models;

/// <summary>
/// Structured output returned by the CLI <c>clean</c> command.
/// </summary>
/// <param name="Cleaned">True when application data was cleaned.</param>
/// <param name="Cancelled">True when the user declined confirmation.</param>
/// <param name="Message">Status message describing the outcome.</param>
public sealed record CleanCommandResult(bool Cleaned, bool Cancelled, string Message);

/// <summary>
/// Structured output returned by the CLI <c>diag</c> command.
/// </summary>
/// <param name="Success">True when the diagnostic archive was exported successfully.</param>
/// <param name="ArchivePath">Path to the exported diagnostic archive, if created.</param>
/// <param name="Message">Status or error message.</param>
public sealed record DiagCommandResult(bool Success, string? ArchivePath, string Message);

/// <summary>
/// Structured output returned by the CLI <c>license</c> command.
/// </summary>
/// <param name="Success">True when the embedded license text was loaded.</param>
/// <param name="LicenseText">The full license text, if available.</param>
/// <param name="ErrorMessage">Error message if loading the license failed.</param>
public sealed record LicenseCommandResult(bool Success, string? LicenseText, string? ErrorMessage = null);

/// <summary>
/// Structured output returned by the CLI <c>ignore add</c> command.
/// </summary>
/// <param name="ApiModId">The Forge API mod ID.</param>
/// <param name="Name">Resolved display name of the mod, if available.</param>
/// <param name="LocalVersion">The local version string.</param>
/// <param name="IgnoredLatestVersion">The ignored remote version string.</param>
/// <param name="Added">True when a new ignore entry was stored.</param>
/// <param name="AlreadyIgnored">True when an equivalent ignore entry already existed.</param>
/// <param name="Message">Status message describing the outcome.</param>
public sealed record IgnoreAddCommandResult(
    int ApiModId,
    string? Name,
    string LocalVersion,
    string IgnoredLatestVersion,
    bool Added,
    bool AlreadyIgnored,
    string Message
);

/// <summary>
/// Structured output returned by the CLI <c>ignore remove</c> command.
/// </summary>
/// <param name="ApiModId">The Forge API mod ID.</param>
/// <param name="RemovedCount">Number of ignore entries removed.</param>
/// <param name="Message">Status message describing the outcome.</param>
public sealed record IgnoreRemoveCommandResult(int ApiModId, int RemovedCount, string Message);
