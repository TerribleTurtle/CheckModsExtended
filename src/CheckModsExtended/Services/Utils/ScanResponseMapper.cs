using System;
using System.Collections.Generic;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;

namespace CheckModsExtended.Services.Utils;

/// <summary>
/// Maps the update workflow context to scan snapshot DTOs and back to domain models.
/// </summary>
public static class ScanResponseMapper
{
    /// <summary>
    /// Maps an <see cref="UpdateWorkflowContext"/> to a <see cref="ScanResponse"/> snapshot.
    /// </summary>
    public static ScanResponse Map(UpdateWorkflowContext context)
    {
        var response = context.Mods.Select(m => m.ToDto(context.PendingConfirmations)).ToList();
        var misplacedReportDto = context.MisplacedReport.ToDto();

        return new ScanResponse(
            response,
            misplacedReportDto,
            context.SptVersion?.ToString(),
            context.PendingConfirmations.Count
        );
    }

    /// <summary>
    /// Maps a <see cref="MisplacedModReport"/> domain object to its API DTO.
    /// </summary>
    /// <param name="report">The misplaced mod report to map.</param>
    /// <returns>The mapped DTO, or <c>null</c> when no misplaced mods are present.</returns>
    public static MisplacedModReportDto? ToDto(this MisplacedModReport? report)
    {
        if (report == null || !report.Any)
        {
            return null;
        }

        return new MisplacedModReportDto(
            WrongFolder: report
                .WrongFolder.Select(m => new MisplacedModDto(
                    Name: m.Name,
                    Version: m.Version,
                    FilePath: m.FilePath,
                    IsServerMod: m.IsServerMod
                ))
                .ToList(),
            CrossInstalled: report
                .CrossInstalled.Select(d => new CrossInstalledDirectoryDto(
                    Directory: d.Directory,
                    Mods: (d.Ambiguous ? d.Mods : d.Misplaced)
                        .Select(m => new MisplacedModDto(
                            Name: m.Name,
                            Version: m.Version,
                            FilePath: m.FilePath,
                            IsServerMod: m.IsServerMod
                        ))
                        .ToList(),
                    Ambiguous: d.Ambiguous
                ))
                .ToList()
        );
    }

    /// <summary>
    /// Reconstructs a <see cref="MisplacedModReport"/> domain object from its cached API DTO.
    /// </summary>
    /// <param name="dto">The cached misplaced mod report DTO.</param>
    /// <returns>The reconstructed report, or <c>null</c> when empty.</returns>
    public static MisplacedModReport? ToDomain(this MisplacedModReportDto? dto)
    {
        if (dto == null)
        {
            return null;
        }

        var wrongFolder = (dto.WrongFolder ?? [])
            .Select(m => new MisplacedMod(m.IsServerMod, string.Empty, m.Name, m.Version, m.FilePath))
            .ToList();

        var crossInstalled = (dto.CrossInstalled ?? [])
            .Select(d =>
            {
                var mods = (d.Mods ?? [])
                    .Select(m => new MisplacedMod(m.IsServerMod, string.Empty, m.Name, m.Version, m.FilePath))
                    .ToList();
                return new CrossInstalledDirectory(
                    Directory: d.Directory,
                    Misplaced: d.Ambiguous ? [] : mods,
                    Mods: mods,
                    Ambiguous: d.Ambiguous
                );
            })
            .ToList();

        if (wrongFolder.Count == 0 && crossInstalled.Count == 0)
        {
            return null;
        }

        return new MisplacedModReport(wrongFolder, crossInstalled);
    }

    /// <summary>
    /// Maps a <see cref="MisplacedMod"/> domain object to its DTO representation.
    /// </summary>
    public static MisplacedModDto ToDto(this MisplacedMod m)
    {
        return new MisplacedModDto(Name: m.Name, Version: m.Version, FilePath: m.FilePath, IsServerMod: m.IsServerMod);
    }

    /// <summary>
    /// Maps a <see cref="Mod"/> domain object to a <see cref="ModDto"/>.
    /// </summary>
    public static ModDto ToDto(this Mod m, IReadOnlyList<PendingConfirmation>? pendingConfirmations = null)
    {
        var confirmation = pendingConfirmations?.FirstOrDefault(c =>
            (
                !string.IsNullOrWhiteSpace(m.Local.Guid)
                && string.Equals(c.OriginalMod.Local.Guid, m.Local.Guid, StringComparison.OrdinalIgnoreCase)
            )
            || (
                c.OriginalMod.Local.LocalName != null
                && string.Equals(c.OriginalMod.Local.LocalName, m.Local.LocalName, StringComparison.OrdinalIgnoreCase)
            )
        );

        return new ModDto(
            Id: m.Api.ApiModId,
            Name: m.DisplayName,
            LocalName: m.Local.LocalName,
            Author: m.DisplayAuthor,
            LocalVersion: m.Local.LocalVersion,
            LatestVersion: m.Update.LatestVersion ?? "Unknown",
            Status: m.Update.IsLocalSptIncompatible
                ? UpdateStatus.Incompatible.ToString()
                : m.Update.UpdateStatus.ToString(),
            IsServerMod: m.Local.IsServerMod,
            ModUrl: m.Api.ApiUrl,
            DownloadUrl: m.Update.DownloadLink,
            IncompatibilityReason: m.Update.IncompatibilityReason,
            CompatibleVersion: m.Update.CompatibleVersionString,
            BlockReason: m.Update.BlockReason,
            BlockingMods: m.Update.BlockingMods?.Select(b => new BlockingModDto(
                    ModId: b.ModId,
                    Name: b.Name,
                    Constraint: b.Constraint
                ))
                .ToList(),
            AddedDependencies: m.Update.UpdateDependencyChanges?.Added.Select(d => new DependencyChangeDto(
                    ModId: d.ModId,
                    Slug: d.Slug ?? string.Empty,
                    Name: d.Name,
                    RecommendedVersion: d.RecommendedVersion,
                    InstalledVersion: d.InstalledVersion,
                    InstallState: d.InstallState.ToString(),
                    Conflict: d.Conflict,
                    DownloadLink: d.DownloadLink
                ))
                .ToList(),
            RemovedDependencies: m.Update.UpdateDependencyChanges?.Removed.Select(d => new DependencyChangeDto(
                    ModId: d.ModId,
                    Slug: d.Slug ?? string.Empty,
                    Name: d.Name,
                    RecommendedVersion: d.RecommendedVersion,
                    InstalledVersion: d.InstalledVersion,
                    InstallState: d.InstallState.ToString(),
                    Conflict: d.Conflict,
                    DownloadLink: d.DownloadLink
                ))
                .ToList(),
            SourceCodeUrl: m.Api.ApiSourceCodeUrl,
            LocalSptVersion: m.Local.LocalSptVersion,
            HasWarnings: m.HasWarnings,
            IsDuplicate: m.IsDuplicate,
            LoadWarnings: m.LoadWarnings.Count > 0 ? m.LoadWarnings.ToList() : null,
            IsIgnored: m.Update.UpdateSuppressed,
            IsPaired: m.Local.PairedComponentPath != null,
            LocalDirectory: m.Local.FilePath != null ? System.IO.Path.GetDirectoryName(m.Local.FilePath) : null,
            IgnoreSource: m.Update.UpdateSuppressedSource?.ToString(),
            NeedsConfirmation: confirmation != null,
            ConfidenceScore: confirmation?.ConfidenceScore,
            CandidateApiModId: confirmation?.ApiMatch.Id,
            CandidateApiName: confirmation?.ApiMatch.Name,
            CandidateApiAuthor: confirmation?.ApiMatch.Owner?.Name,
            CandidateApiSlug: confirmation?.ApiMatch.Slug,
            LocalGuid: m.Local.Guid,
            FilePath: m.Local.FilePath,
            PairedComponentPath: m.Local.PairedComponentPath,
            AlternateGuids: m.Local.AlternateGuids.Count > 0 ? m.Local.AlternateGuids : null
        );
    }

    /// <summary>
    /// Reconstructs a <see cref="Mod"/> domain object from its cached <see cref="ModDto"/>.
    /// </summary>
    public static Mod ToDomain(this ModDto dto)
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = dto.LocalGuid ?? dto.Id?.ToString() ?? Guid.NewGuid().ToString(),
                AlternateGuids = dto.AlternateGuids?.ToList() ?? [],
                LocalName = dto.LocalName ?? dto.Name,
                LocalAuthor = dto.Author,
                LocalVersion = dto.LocalVersion,
                IsServerMod = dto.IsServerMod,
                FilePath = !string.IsNullOrWhiteSpace(dto.FilePath)
                    ? dto.FilePath
                    : (
                        dto.LocalDirectory != null
                            ? (
                                dto.IsServerMod
                                    ? System.IO.Path.Combine(dto.LocalDirectory, "package.json")
                                    : dto.LocalDirectory
                            )
                            : string.Empty
                    ),
                LocalSptVersion = dto.LocalSptVersion,
                PairedComponentPath =
                    !string.IsNullOrWhiteSpace(dto.PairedComponentPath)
                    && !string.Equals(dto.PairedComponentPath, "paired", StringComparison.OrdinalIgnoreCase)
                        ? dto.PairedComponentPath
                        : null,
            },
            Api = new ForgeApiMetadata
            {
                ApiModId = dto.Id,
                ApiName = dto.Name,
                ApiAuthor = new ModAuthor(0, dto.Author, null),
                ApiUrl = dto.ModUrl,
                ApiSourceCodeUrl = dto.SourceCodeUrl,
            },
            Update = new ModUpdateState
            {
                UpdateStatus = Enum.TryParse<UpdateStatus>(dto.Status, out var status) ? status : UpdateStatus.Unknown,
                LatestVersion =
                    string.IsNullOrWhiteSpace(dto.LatestVersion)
                    || string.Equals(dto.LatestVersion.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase)
                        ? null
                        : dto.LatestVersion,
                DownloadLink = dto.DownloadUrl,
                IncompatibilityReason = dto.IncompatibilityReason,
                CompatibleVersionString = dto.CompatibleVersion,
                BlockReason = dto.BlockReason,
                BlockingMods = dto
                    .BlockingMods?.Select(b => new BlockingModInfo(b.ModId, null, b.Name, null, b.Constraint, null))
                    .ToList(),
                IsLocalSptIncompatible =
                    status == UpdateStatus.Incompatible || !string.IsNullOrWhiteSpace(dto.IncompatibilityReason),
                UpdateSuppressed = dto.IsIgnored,
                UpdateSuppressedSource = Enum.TryParse<IgnoreSource>(dto.IgnoreSource, out var igSource)
                    ? igSource
                    : null,
                UpdateDependencyChanges =
                    (dto.AddedDependencies is { Count: > 0 } || dto.RemovedDependencies is { Count: > 0 })
                        ? new UpdateDependencyDelta(
                            (dto.AddedDependencies ?? []).Select(MapDependencyChange).ToList(),
                            (dto.RemovedDependencies ?? []).Select(MapDependencyChange).ToList()
                        )
                        : null,
            },
            Status = dto.NeedsConfirmation
                ? ModStatus.NeedsConfirmation
                : (
                    dto.Id is > 0 && Enum.TryParse<UpdateStatus>(dto.Status, out _)
                        ? ModStatus.Verified
                        : ModStatus.NoMatch
                ),
            IsDuplicate = dto.IsDuplicate,
            LoadWarnings = dto.LoadWarnings ?? [],
        };
    }

    private static DependencyChange MapDependencyChange(DependencyChangeDto d)
    {
        return new DependencyChange
        {
            ModId = d.ModId,
            Guid = string.Empty,
            Slug = d.Slug,
            Name = d.Name,
            RecommendedVersion = d.RecommendedVersion,
            InstalledVersion = d.InstalledVersion,
            InstallState = Enum.TryParse<DependencyInstallState>(d.InstallState, out var installState)
                ? installState
                : DependencyInstallState.NotInstalled,
            Conflict = d.Conflict,
            DownloadLink = d.DownloadLink,
        };
    }

    /// <summary>
    /// Reconstructs a <see cref="PendingConfirmation"/> from a cached <see cref="ModDto"/> when confirmation is pending.
    /// </summary>
    public static PendingConfirmation? ToPendingConfirmation(this ModDto dto, Mod? domainMod = null)
    {
        if (!dto.NeedsConfirmation || dto.CandidateApiModId is not > 0)
        {
            return null;
        }

        var mod = domainMod ?? dto.ToDomain();
        var apiMatch = new ModSearchResult(
            Id: dto.CandidateApiModId.Value,
            HubId: null,
            Name: dto.CandidateApiName ?? dto.Name,
            Slug: dto.CandidateApiSlug ?? string.Empty,
            Teaser: null,
            Thumbnail: null,
            Downloads: 0,
            SourceCodeLinks: !string.IsNullOrWhiteSpace(dto.SourceCodeUrl)
                ? [new SourceCodeLink(dto.SourceCodeUrl, null)]
                : null,
            DetailUrl: dto.ModUrl,
            Owner: !string.IsNullOrWhiteSpace(dto.CandidateApiAuthor)
                ? new ModAuthor(0, dto.CandidateApiAuthor, null)
                : null,
            Versions: null,
            Guid: dto.LocalGuid
        );

        return new PendingConfirmation(OriginalMod: mod, ApiMatch: apiMatch, ConfidenceScore: dto.ConfidenceScore ?? 0);
    }
}
