using System;
using System.Linq;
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

            // Extract or create the IgnoredUpdateOptions block, preferring canonical PascalCase over legacy casing
            var options = new CheckModsExtended.Configuration.IgnoredUpdateOptions();
            if (GetPropertyNode(jsonObject, "IgnoredUpdateOptions") is System.Text.Json.Nodes.JsonObject optionsObj)
            {
                if (
                    GetPropertyNode(optionsObj, "FilePath") is { } fp
                    && fp.GetValueKind() == JsonValueKind.String
                    && fp.GetValue<string>() is { Length: > 0 } filePath
                )
                {
                    options.FilePath = filePath;
                }

                if (GetPropertyNode(optionsObj, "UseCommunityList") is { } ucl)
                {
                    if (ucl.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
                    {
                        options.UseCommunityList = ucl.GetValue<bool>();
                    }
                }

                if (GetPropertyNode(optionsObj, "RemoteUrl") is { } ru && ru.GetValueKind() == JsonValueKind.String)
                {
                    options.RemoteUrl = ru.GetValue<string>();
                }

                if (GetPropertyNode(optionsObj, "RemoteTimeoutSeconds") is { } rts)
                {
                    if (rts.GetValueKind() == JsonValueKind.Number && rts.AsValue().TryGetValue<int>(out var timeout))
                    {
                        options.RemoteTimeoutSeconds = timeout;
                    }
                    else if (
                        rts.GetValueKind() == JsonValueKind.String
                        && int.TryParse(rts.GetValue<string>(), out var parsedTimeout)
                    )
                    {
                        options.RemoteTimeoutSeconds = parsedTimeout;
                    }
                }
            }

            // Apply the requested updates
            updateAction(options);

            // Purge any case-variant IgnoredUpdateOptions keys and write canonical PascalCase properties
            foreach (
                var key in jsonObject
                    .Select(kvp => kvp.Key)
                    .Where(k => string.Equals(k, "IgnoredUpdateOptions", StringComparison.OrdinalIgnoreCase))
                    .ToList()
            )
            {
                jsonObject.Remove(key);
            }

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

    private static System.Text.Json.Nodes.JsonNode? GetPropertyNode(
        System.Text.Json.Nodes.JsonObject obj,
        string pascalName
    )
    {
        return obj.TryGetPropertyValue(pascalName, out var exact)
            ? exact
            : obj.FirstOrDefault(kvp => string.Equals(kvp.Key, pascalName, StringComparison.OrdinalIgnoreCase)).Value;
    }
}
