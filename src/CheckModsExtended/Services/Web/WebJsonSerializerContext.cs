using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CheckModsExtended.Services.Web;

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase
)]
[JsonSerializable(typeof(StatusResponse))]
[JsonSerializable(typeof(LocalScanResponse))]
[JsonSerializable(typeof(IgnoreRequest))]
[JsonSerializable(typeof(MessageResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(OpenSystemRequest))]
[JsonSerializable(typeof(ConfirmMatchRequest))]
[JsonSerializable(typeof(UnlinkMatchRequest))]
[JsonSerializable(typeof(ConfirmedMatchDto))]
[JsonSerializable(typeof(List<ConfirmedMatchDto>))]
[JsonSerializable(typeof(IReadOnlyList<ConfirmedMatchDto>))]
[JsonSerializable(typeof(UpdateModsRequest))]
[JsonSerializable(typeof(UpdateModsResponse))]
[JsonSerializable(typeof(BackupsResponse))]
[JsonSerializable(typeof(RestoreBackupRequest))]
[JsonSerializable(typeof(RestoreBackupResponse))]
[JsonSerializable(typeof(CreateBackupRequest))]
[JsonSerializable(typeof(CreateBackupResponse))]
[JsonSerializable(typeof(SetSptPathRequest))]
[JsonSerializable(typeof(SetSptPathResponse))]
[JsonSerializable(typeof(DiagExportRequest))]
[JsonSerializable(typeof(DiagExportResponse))]
[JsonSerializable(typeof(PickFolderRequest))]
[JsonSerializable(typeof(PickFolderResponse))]
internal sealed partial class WebJsonSerializerContext : JsonSerializerContext { }
