using System.Collections.Generic;

namespace CheckModsExtended.Models;

/// <summary>
/// Response returned from the scan API endpoint and stored in scan cache snapshots.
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

/// <summary>
/// Data transfer object describing a misplaced mod entry.
/// </summary>
public sealed record MisplacedModDto(string Name, string Version, string FilePath, bool IsServerMod);

/// <summary>
/// Data transfer object describing a directory with cross-installed mods.
/// </summary>
public sealed record CrossInstalledDirectoryDto(string Directory, IReadOnlyList<MisplacedModDto> Mods, bool Ambiguous);

/// <summary>
/// Data transfer object describing all misplaced and cross-installed mods found during scanning.
/// </summary>
public sealed record MisplacedModReportDto(
    IReadOnlyList<MisplacedModDto> WrongFolder,
    IReadOnlyList<CrossInstalledDirectoryDto> CrossInstalled
);
