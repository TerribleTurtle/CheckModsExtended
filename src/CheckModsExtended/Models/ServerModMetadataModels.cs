namespace CheckModsExtended.Models;

/// <summary>
/// Metadata extracted from a compiled SPT server mod assembly.
/// </summary>
public sealed record ServerModBinaryInfo(
    string? Guid,
    string? Name,
    string? Author,
    string? Version,
    string? SptVersion,
    string? Url
);

/// <summary>
/// Metadata extracted from a server mod <c>package.json</c> manifest.
/// </summary>
public sealed record ServerModManifestInfo(
    string? Name,
    string? Author,
    string? Version,
    string? SptVersion,
    string? Url
);
