using System.Collections.Generic;
using System.Text.Json.Serialization;
using CheckModsExtended.Models;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase
)]
[JsonSerializable(typeof(IgnoredUpdatesFile))]
[JsonSerializable(typeof(SptVersionApiResponse))]
[JsonSerializable(typeof(ModSearchResult))]
[JsonSerializable(typeof(CheckModsExtended.Models.Api.ModApiResponse))]
[JsonSerializable(typeof(ModSearchApiResponse))]
[JsonSerializable(typeof(ModByIdApiResponse))]
[JsonSerializable(typeof(ModUpdatesApiResponse))]
[JsonSerializable(typeof(ModDependenciesApiResponse))]
[JsonSerializable(typeof(List<ModDependency>))]
[JsonSerializable(typeof(Dictionary<string, List<ModDependency>>))]
[JsonSerializable(typeof(List<IgnoreReportUrl.ReportEntry>))]
[JsonSerializable(typeof(List<Mod>))]
[JsonSerializable(typeof(IReadOnlyList<Mod>))]
[JsonSerializable(typeof(ScanResponse))]
[JsonSerializable(typeof(ModDto))]
[JsonSerializable(typeof(DependencyChangeDto))]
[JsonSerializable(typeof(BlockingModDto))]
[JsonSerializable(typeof(MisplacedModDto))]
[JsonSerializable(typeof(CrossInstalledDirectoryDto))]
[JsonSerializable(typeof(MisplacedModReportDto))]
[JsonSerializable(typeof(DirectoryEntryDto))]
[JsonSerializable(typeof(IReadOnlyList<DirectoryEntryDto>))]
[JsonSerializable(typeof(DirectoryBrowseResponse))]
[JsonSerializable(typeof(List<IgnoredUpdate>))]
[JsonSerializable(typeof(IReadOnlyList<IgnoredUpdate>))]
[JsonSerializable(typeof(ScanCacheRecord))]
[JsonSerializable(typeof(CheckModsExtended.Services.GitHubReleaseClient.GitHubReleaseResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.GitHubReleaseClient.GitHubAsset))]
[JsonSerializable(typeof(ScanProgress))]
[JsonSerializable(typeof(IgnoredUpdateOptions))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(ModBackupEntry))]
[JsonSerializable(typeof(IReadOnlyList<ModBackupEntry>))]
[JsonSerializable(typeof(ConfigDiffNotice))]
[JsonSerializable(typeof(ModInstallResult))]
[JsonSerializable(typeof(IReadOnlyList<ModInstallResult>))]
[JsonSerializable(typeof(PlannedFileAction))]
[JsonSerializable(typeof(IReadOnlyList<PlannedFileAction>))]
[JsonSerializable(typeof(CleanCommandResult))]
[JsonSerializable(typeof(DiagCommandResult))]
[JsonSerializable(typeof(LicenseCommandResult))]
[JsonSerializable(typeof(IgnoreAddCommandResult))]
[JsonSerializable(typeof(IgnoreRemoveCommandResult))]
internal sealed partial class CheckModsExtendedJsonSerializerContext : JsonSerializerContext { }
