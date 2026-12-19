using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using OneOf;

namespace CheckModsExtended.Services;

/// <summary>
/// Service for reading and updating application settings.
/// </summary>
public sealed class SettingsService(IFileSystem fileSystem) : ISettingsService
{
    private static readonly SemaphoreSlim _settingsLock = new(1, 1);

    private static readonly JsonDocumentOptions s_lenientDocOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <inheritdoc />
    public async Task<string> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await _settingsLock.WaitAsync(cancellationToken);
        try
        {
            return await GetSettingsUnlockedAsync(cancellationToken);
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<string?> GetPersistedSettingsAsync(CancellationToken cancellationToken = default)
    {
        await _settingsLock.WaitAsync(cancellationToken);
        try
        {
            if (!fileSystem.FileExists("appsettings.json"))
            {
                return null;
            }

            return await fileSystem.ReadAllTextAsync("appsettings.json", cancellationToken);
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    private async Task<string> GetSettingsUnlockedAsync(CancellationToken cancellationToken)
    {
        var path = "appsettings.json";
        if (!fileSystem.FileExists(path))
        {
            if (fileSystem.FileExists("appsettings.example.json"))
            {
                return await fileSystem.ReadAllTextAsync("appsettings.example.json", cancellationToken);
            }
            return "{}";
        }
        return await fileSystem.ReadAllTextAsync(path, cancellationToken);
    }

    private static readonly JsonSerializerOptions s_serializeOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
    };

    /// <inheritdoc />
    public async Task<OneOf<string, ApiError>> UpdateSettingsAsync(
        string jsonPayload,
        CancellationToken cancellationToken = default
    )
    {
        var validationError = ValidateSettingsPayload(jsonPayload);
        if (validationError is not null)
        {
            return new ApiError(validationError);
        }

        await _settingsLock.WaitAsync(cancellationToken);
        try
        {
            return await WriteSettingsUnlockedAsync(jsonPayload, cancellationToken);
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    private static string? ValidateSettingsPayload(string jsonPayload)
    {
        if (jsonPayload.Length > 65536)
        {
            return "Payload exceeds maximum allowed length of 65536 characters.";
        }

        // Validate JSON before saving
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonPayload);
        }
        catch (JsonException)
        {
            return "Invalid JSON payload";
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return "JSON root must be an object";
            }

            if (!TryValidateAllPathSettings(doc.RootElement, out var validationError))
            {
                return validationError!;
            }
        }

        return null;
    }

    private async Task<OneOf<string, ApiError>> WriteSettingsUnlockedAsync(string jsonPayload, CancellationToken token)
    {
        var tempPath = "appsettings.json.tmp";
        try
        {
            await fileSystem.WriteAllTextAsync(tempPath, jsonPayload, token);
            fileSystem.MoveFile(tempPath, "appsettings.json", overwrite: true);
            return "Settings saved successfully. A restart may be required for some settings to take effect.";
        }
        finally
        {
            if (fileSystem.FileExists(tempPath))
            {
                fileSystem.DeleteFile(tempPath);
            }
        }
    }

    private static bool TryValidateAllPathSettings(JsonElement root, out string? errorMessage)
    {
        errorMessage = null;

        foreach (var prop in root.EnumerateObject())
        {
            if (
                string.Equals(prop.Name, "AppPaths", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var childProp in prop.Value.EnumerateObject())
                {
                    if (
                        string.Equals(childProp.Name, "AppDataDirectory", StringComparison.OrdinalIgnoreCase)
                        && !IsSafePathJsonValue(childProp.Value, "AppDataDirectory", out errorMessage)
                    )
                    {
                        return false;
                    }
                }
            }
            else if (
                string.Equals(prop.Name, "LoggingOptions", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var childProp in prop.Value.EnumerateObject())
                {
                    if (
                        string.Equals(childProp.Name, "LogFilePath", StringComparison.OrdinalIgnoreCase)
                        && !IsSafePathJsonValue(childProp.Value, "LogFilePath", out errorMessage)
                    )
                    {
                        return false;
                    }
                }
            }
            else if (
                string.Equals(prop.Name, "IgnoredUpdateOptions", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var childProp in prop.Value.EnumerateObject())
                {
                    if (
                        string.Equals(childProp.Name, "FilePath", StringComparison.OrdinalIgnoreCase)
                        && !IsSafePathJsonValue(childProp.Value, "IgnoredUpdateOptions.FilePath", out errorMessage)
                    )
                    {
                        return false;
                    }

                    if (
                        string.Equals(childProp.Name, "RemoteUrl", StringComparison.OrdinalIgnoreCase)
                        && !IsSafeUrlJsonValue(childProp.Value, "IgnoredUpdateOptions.RemoteUrl", out errorMessage)
                    )
                    {
                        return false;
                    }
                }
            }
            else if (
                string.Equals(prop.Name, "ForgeApiOptions", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var childProp in prop.Value.EnumerateObject())
                {
                    if (
                        string.Equals(childProp.Name, "BaseUrl", StringComparison.OrdinalIgnoreCase)
                        && !IsSafeUrlJsonValue(childProp.Value, "ForgeApiOptions.BaseUrl", out errorMessage)
                    )
                    {
                        return false;
                    }
                }
            }
            else if (
                string.Equals(prop.Name, "AppDataDirectory", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "AppPaths:AppDataDirectory", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "AppPaths__AppDataDirectory", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "LogFilePath", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "LoggingOptions:LogFilePath", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "LoggingOptions__LogFilePath", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "IgnoredUpdateOptions:FilePath", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "IgnoredUpdateOptions__FilePath", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (!IsSafePathJsonValue(prop.Value, prop.Name, out errorMessage))
                {
                    return false;
                }
            }
            else if (
                string.Equals(prop.Name, "BaseUrl", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "ForgeApiOptions:BaseUrl", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "ForgeApiOptions__BaseUrl", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "RemoteUrl", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "IgnoredUpdateOptions:RemoteUrl", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "IgnoredUpdateOptions__RemoteUrl", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (!IsSafeUrlJsonValue(prop.Value, prop.Name, out errorMessage))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsSafeUrlJsonValue(JsonElement value, string settingName, out string? errorMessage)
    {
        errorMessage = null;
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errorMessage = $"Invalid {settingName} URL";
            return false;
        }

        var rawUrl = value.GetString();
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return true;
        }

        if (!SecurityHelper.TryGetSafeHttpUri(rawUrl, out _))
        {
            errorMessage =
                $"Invalid {settingName} URL: HTTPS is required (HTTP is only permitted for loopback addresses).";
            return false;
        }

        return true;
    }

    private static bool IsSafePathJsonValue(JsonElement value, string settingName, out string? errorMessage)
    {
        errorMessage = null;
        if (value.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        var path = value.GetString();
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        if (
            SecurityHelper.ContainsTraversalSegment(path)
            || path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal)
            || SecurityHelper.GetSafePath(path) is null
        )
        {
            errorMessage = $"Invalid {settingName} path";
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<OneOf<string, ApiError>> UpdateIgnoredUpdateOptionsAsync(
        Action<IgnoredUpdateOptions> updateAction,
        CancellationToken cancellationToken = default
    )
    {
        await _settingsLock.WaitAsync(cancellationToken);
        try
        {
            var settingsJson = await GetSettingsUnlockedAsync(cancellationToken);

            var options = new IgnoredUpdateOptions();
            var jsonObject = new JsonObject();

            if (!string.IsNullOrWhiteSpace(settingsJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(settingsJson, s_lenientDocOptions);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        ReadIgnoredUpdateOptions(doc.RootElement, out options, out _);
                        jsonObject = CloneRootExcludingIgnoredOptions(doc.RootElement);
                    }
                }
                catch (JsonException)
                {
                    options = new IgnoredUpdateOptions();
                    jsonObject = new JsonObject();
                }
            }

            updateAction(options);

            jsonObject["IgnoredUpdateOptions"] = new JsonObject
            {
                ["FilePath"] = options.FilePath,
                ["UseCommunityList"] = options.UseCommunityList,
                ["RemoteUrl"] = options.RemoteUrl,
                ["RemoteTimeoutSeconds"] = options.RemoteTimeoutSeconds,
            };

            var newSettingsJson = jsonObject.ToJsonString(s_serializeOptions);
            var validationError = ValidateSettingsPayload(newSettingsJson);
            if (validationError is not null)
            {
                return new ApiError(validationError);
            }

            return await WriteSettingsUnlockedAsync(newSettingsJson, cancellationToken);
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    internal static bool TryReadIgnoredUpdateOptions(
        string? settingsJson,
        out IgnoredUpdateOptions options,
        out bool hasExplicitUseCommunityList
    )
    {
        options = new IgnoredUpdateOptions();
        hasExplicitUseCommunityList = false;

        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson, s_lenientDocOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            ReadIgnoredUpdateOptions(doc.RootElement, out options, out hasExplicitUseCommunityList);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static void ReadIgnoredUpdateOptions(
        JsonElement root,
        out IgnoredUpdateOptions options,
        out bool hasExplicitUseCommunityList
    )
    {
        options = new IgnoredUpdateOptions();
        hasExplicitUseCommunityList = false;

        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (
                prop.Value.ValueKind == JsonValueKind.Object
                && string.Equals(prop.Name, "IgnoredUpdateOptions", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(prop.Name, "IgnoredUpdateOptions", StringComparison.Ordinal)
            )
            {
                OverlayIgnoredUpdateSection(prop.Value, options, ref hasExplicitUseCommunityList);
            }
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (
                prop.Value.ValueKind == JsonValueKind.Object
                && string.Equals(prop.Name, "IgnoredUpdateOptions", StringComparison.Ordinal)
            )
            {
                OverlayIgnoredUpdateSection(prop.Value, options, ref hasExplicitUseCommunityList);
            }
        }
    }

    private static void OverlayIgnoredUpdateSection(
        JsonElement section,
        IgnoredUpdateOptions options,
        ref bool hasExplicitUseCommunityList
    )
    {
        foreach (var child in section.EnumerateObject())
        {
            ApplyIgnoredUpdateProperty(child, exactOrdinalMatch: false, options, ref hasExplicitUseCommunityList);
        }

        foreach (var child in section.EnumerateObject())
        {
            ApplyIgnoredUpdateProperty(child, exactOrdinalMatch: true, options, ref hasExplicitUseCommunityList);
        }
    }

    private static void ApplyIgnoredUpdateProperty(
        JsonProperty prop,
        bool exactOrdinalMatch,
        IgnoredUpdateOptions options,
        ref bool hasExplicitUseCommunityList
    )
    {
        if (MatchesKey(prop.Name, "FilePath", exactOrdinalMatch))
        {
            if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { Length: > 0 } filePath)
            {
                options.FilePath = filePath;
            }
        }
        else if (MatchesKey(prop.Name, "UseCommunityList", exactOrdinalMatch))
        {
            if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                options.UseCommunityList = prop.Value.GetBoolean();
                hasExplicitUseCommunityList = true;
            }
            else if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                options.UseCommunityList = null;
                hasExplicitUseCommunityList = true;
            }
        }
        else if (MatchesKey(prop.Name, "RemoteUrl", exactOrdinalMatch))
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                options.RemoteUrl = prop.Value.GetString();
            }
            else if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                options.RemoteUrl = null;
            }
        }
        else if (MatchesKey(prop.Name, "RemoteTimeoutSeconds", exactOrdinalMatch))
        {
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var timeout))
            {
                options.RemoteTimeoutSeconds = timeout;
            }
            else if (
                prop.Value.ValueKind == JsonValueKind.String
                && int.TryParse(prop.Value.GetString(), out var parsedTimeout)
            )
            {
                options.RemoteTimeoutSeconds = parsedTimeout;
            }
        }
    }

    private static bool MatchesKey(string actualName, string pascalName, bool exactOrdinalMatch)
    {
        if (exactOrdinalMatch)
        {
            return string.Equals(actualName, pascalName, StringComparison.Ordinal);
        }

        return string.Equals(actualName, pascalName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(actualName, pascalName, StringComparison.Ordinal);
    }

    private static JsonObject CloneRootExcludingIgnoredOptions(JsonElement root)
    {
        var obj = new JsonObject();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "IgnoredUpdateOptions", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            obj[prop.Name] = ConvertElementToNode(prop.Value);
        }

        return obj;
    }

    private static JsonNode? ConvertElementToNode(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var obj = new JsonObject();
                foreach (var prop in element.EnumerateObject())
                {
                    obj[prop.Name] = ConvertElementToNode(prop.Value);
                }

                return obj;
            case JsonValueKind.Array:
                var arr = new JsonArray();
                foreach (var item in element.EnumerateArray())
                {
                    arr.Add(ConvertElementToNode(item));
                }

                return arr;
            case JsonValueKind.String:
                return JsonValue.Create(element.GetString());
            case JsonValueKind.True:
                return JsonValue.Create(true);
            case JsonValueKind.False:
                return JsonValue.Create(false);
            case JsonValueKind.Number:
                if (element.TryGetInt64(out var l))
                {
                    return JsonValue.Create(l);
                }

                if (element.TryGetUInt64(out var ul))
                {
                    return JsonValue.Create(ul);
                }

                if (element.TryGetDecimal(out var dec))
                {
                    return JsonValue.Create(dec);
                }

                return JsonValue.Create(element.GetDouble());
            default:
                return null;
        }
    }
}
