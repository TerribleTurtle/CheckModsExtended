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
[JsonSerializable(typeof(CheckModsExtended.Services.Web.StatusResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.LocalScanResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.ScanResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.ModDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.DependencyChangeDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.BlockingModDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.IgnoreRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.MessageResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.ErrorResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.MisplacedModDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.CrossInstalledDirectoryDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.MisplacedModReportDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.ExportModDto))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.OpenSystemRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.ConfirmMatchRequest))]
[JsonSerializable(typeof(List<CheckModsExtended.Models.IgnoredUpdate>))]
[JsonSerializable(typeof(IReadOnlyList<CheckModsExtended.Models.IgnoredUpdate>))]
[JsonSerializable(typeof(CheckModsExtended.Models.ScanCacheRecord))]
[JsonSerializable(typeof(CheckModsExtended.Services.GitHubReleaseClient.GitHubReleaseResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.GitHubReleaseClient.GitHubAsset))]
[JsonSerializable(typeof(CheckModsExtended.Services.UI.ScanProgress))]
[JsonSerializable(typeof(CheckModsExtended.Configuration.IgnoredUpdateOptions))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(ModBackupEntry))]
[JsonSerializable(typeof(IReadOnlyList<ModBackupEntry>))]
[JsonSerializable(typeof(ConfigDiffNotice))]
[JsonSerializable(typeof(ModInstallResult))]
[JsonSerializable(typeof(IReadOnlyList<ModInstallResult>))]
[JsonSerializable(typeof(PlannedFileAction))]
[JsonSerializable(typeof(IReadOnlyList<PlannedFileAction>))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.UpdateModsRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.UpdateModsResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.BackupsResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.RestoreBackupRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.RestoreBackupResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.CreateBackupRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.CreateBackupResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.SetSptPathRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.SetSptPathResponse))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.DiagExportRequest))]
[JsonSerializable(typeof(CheckModsExtended.Services.Web.DiagExportResponse))]
internal sealed partial class CheckModsExtendedJsonSerializerContext : JsonSerializerContext { }
