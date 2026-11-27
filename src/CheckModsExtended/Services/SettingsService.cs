using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
    private static readonly System.Threading.SemaphoreSlim _settingsLock = new(1, 1);

    /// <inheritdoc />
    public async Task<string> GetSettingsAsync(CancellationToken token = default)
    {
        await _settingsLock.WaitAsync(token);
        try
        {
            return await GetSettingsUnlockedAsync(token);
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    private async Task<string> GetSettingsUnlockedAsync(CancellationToken token)
    {
        var path = "appsettings.json";
        if (!fileSystem.FileExists(path))
        {
            if (fileSystem.FileExists("appsettings.example.json"))
            {
                return await fileSystem.ReadAllTextAsync("appsettings.example.json", token);
            }
            return "{}";
        }
        return await fileSystem.ReadAllTextAsync(path, token);
    }

    private static readonly JsonSerializerOptions s_serializeOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        TypeInfoResolver = CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default,
    };

    /// <inheritdoc />
    public async Task<OneOf<string, ApiError>> UpdateSettingsAsync(
        string jsonPayload,
        CancellationToken token = default
    )
    {
        var validationError = ValidateSettingsPayload(jsonPayload);
        if (validationError is not null)
        {
            return new ApiError(validationError);
        }

        await _settingsLock.WaitAsync(token);
        try
        {
            return await WriteSettingsUnlockedAsync(jsonPayload, token);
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
                }
            }
            else if (
                string.Equals(prop.Name, "AppDataDirectory", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "AppPaths:AppDataDirectory", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "LogFilePath", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "LoggingOptions:LogFilePath", StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, "IgnoredUpdateOptions:FilePath", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (!IsSafePathJsonValue(prop.Value, prop.Name, out errorMessage))
                {
                    return false;
                }
            }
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
        System.Action<CheckModsExtended.Configuration.IgnoredUpdateOptions> updateAction,
        CancellationToken token = default
    )
    {
        await _settingsLock.WaitAsync(token);
        try
        {
            var settingsJson = await GetSettingsUnlockedAsync(token);

            // Parse the current settings dynamically with case-sensitive property keys so
            // legacy files containing both camelCase and PascalCase keys parse without key collisions.
            var docOptions = new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };

            System.Text.Json.Nodes.JsonObject jsonObject = new();
            try
            {
                if (!string.IsNullOrWhiteSpace(settingsJson))
                {
                    var parsedNode = System.Text.Json.Nodes.JsonNode.Parse(settingsJson, null, docOptions);
                    if (parsedNode is System.Text.Json.Nodes.JsonObject parsedObj)
                    {
                        jsonObject = parsedObj;
                    }
                }
            }
            catch (JsonException)
            {
                // If the file is completely malformed, start fresh
                jsonObject = new System.Text.Json.Nodes.JsonObject();
            }

            // Extract or create the IgnoredUpdateOptions block, preferring canonical PascalCase over legacy camelCase
            var options = new CheckModsExtended.Configuration.IgnoredUpdateOptions();
            if (
                TryGetCanonicalOrLegacyProperty(jsonObject, "IgnoredUpdateOptions", out var optionsNode)
                && optionsNode is System.Text.Json.Nodes.JsonObject optionsObj
            )
            {
                options = ReadIgnoredUpdateOptions(optionsObj);
            }

            // Apply the requested updates
            updateAction(options);

            // Purge any case-variant IgnoredUpdateOptions keys and write canonical PascalCase properties
            RemovePropertiesIgnoreCase(jsonObject, "IgnoredUpdateOptions");
            jsonObject["IgnoredUpdateOptions"] = new System.Text.Json.Nodes.JsonObject
            {
                ["FilePath"] = options.FilePath,
                ["UseCommunityList"] = options.UseCommunityList,
                ["RemoteUrl"] = options.RemoteUrl,
                ["RemoteTimeoutSeconds"] = options.RemoteTimeoutSeconds,
            };

            // Validate and write the updated document atomically inside the lock
            var newSettingsJson = jsonObject.ToJsonString(s_serializeOptions);
            var validationError = ValidateSettingsPayload(newSettingsJson);
            if (validationError is not null)
            {
                return new ApiError(validationError);
            }

            return await WriteSettingsUnlockedAsync(newSettingsJson, token);
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    private static CheckModsExtended.Configuration.IgnoredUpdateOptions ReadIgnoredUpdateOptions(
        System.Text.Json.Nodes.JsonObject optionsObj
    )
    {
        var options = new CheckModsExtended.Configuration.IgnoredUpdateOptions();

        if (
            TryGetCanonicalOrLegacyProperty(optionsObj, "FilePath", out var filePathNode)
            && filePathNode?.GetValueKind() == JsonValueKind.String
            && filePathNode.GetValue<string>() is { } filePath
        )
        {
            options.FilePath = filePath;
        }

        if (TryGetCanonicalOrLegacyProperty(optionsObj, "UseCommunityList", out var useCommunityNode))
        {
            if (useCommunityNode is null || useCommunityNode.GetValueKind() == JsonValueKind.Null)
            {
                options.UseCommunityList = null;
            }
            else if (useCommunityNode.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                options.UseCommunityList = useCommunityNode.GetValue<bool>();
            }
        }

        if (TryGetCanonicalOrLegacyProperty(optionsObj, "RemoteUrl", out var remoteUrlNode))
        {
            if (remoteUrlNode is null || remoteUrlNode.GetValueKind() == JsonValueKind.Null)
            {
                options.RemoteUrl = null;
            }
            else if (remoteUrlNode.GetValueKind() == JsonValueKind.String)
            {
                options.RemoteUrl = remoteUrlNode.GetValue<string>();
            }
        }

        if (
            TryGetCanonicalOrLegacyProperty(optionsObj, "RemoteTimeoutSeconds", out var timeoutNode)
            && timeoutNode?.GetValueKind() == JsonValueKind.Number
            && timeoutNode.AsValue().TryGetValue<int>(out var timeoutSeconds)
        )
        {
            options.RemoteTimeoutSeconds = timeoutSeconds;
        }

        return options;
    }

    private static bool TryGetCanonicalOrLegacyProperty(
        System.Text.Json.Nodes.JsonObject obj,
        string pascalName,
        out System.Text.Json.Nodes.JsonNode? value
    )
    {
        if (obj.TryGetPropertyValue(pascalName, out value))
        {
            return true;
        }

        foreach (var kvp in obj)
        {
            if (string.Equals(kvp.Key, pascalName, StringComparison.OrdinalIgnoreCase))
            {
                value = kvp.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static void RemovePropertiesIgnoreCase(System.Text.Json.Nodes.JsonObject obj, string propertyName)
    {
        var keysToRemove = new System.Collections.Generic.List<string>();
        foreach (var kvp in obj)
        {
            if (string.Equals(kvp.Key, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                keysToRemove.Add(kvp.Key);
            }
        }

        foreach (var key in keysToRemove)
        {
            obj.Remove(key);
        }
    }
}
