using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Utils;
using OneOf;

namespace CheckModsExtended.Services;

/// <summary>
/// Service for reading and updating application settings.
/// </summary>
public sealed class SettingsService(IFileSystem fileSystem) : ISettingsService
{
    /// <inheritdoc />
    public async Task<string> GetSettingsAsync(CancellationToken token = default)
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

    private static readonly JsonSerializerOptions s_deserializeOptions = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default,
    };

    private static readonly JsonSerializerOptions s_serializeOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        TypeInfoResolver = CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default,
    };

    /// <inheritdoc />
    public async Task<OneOf<MessageResponse, ApiError>> UpdateSettingsAsync(
        string jsonPayload,
        CancellationToken token = default
    )
    {
        if (jsonPayload.Length > 65536)
        {
            return new ApiError("Payload exceeds maximum allowed length of 65536 characters.");
        }

        // Validate JSON before saving
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonPayload);
        }
        catch (JsonException)
        {
            return new ApiError("Invalid JSON payload");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new ApiError("JSON root must be an object");
            }

            if (
                TryGetAppDataDirectory(doc.RootElement, out var appDataDirectory)
                && !string.IsNullOrWhiteSpace(appDataDirectory)
            )
            {
                if (appDataDirectory.Contains("..") || SecurityHelper.GetSafePath(appDataDirectory) is null)
                {
                    return new ApiError("Invalid AppDataDirectory path");
                }
            }

            if (TryGetLogFilePath(doc.RootElement, out var logFilePath) && !string.IsNullOrWhiteSpace(logFilePath))
            {
                if (logFilePath.Contains("..") || SecurityHelper.GetSafePath(logFilePath) is null)
                {
                    return new ApiError("Invalid LogFilePath path");
                }
            }
        }

        var tempPath = "appsettings.json.tmp";
        try
        {
            await fileSystem.WriteAllTextAsync(tempPath, jsonPayload, token);
            fileSystem.MoveFile(tempPath, "appsettings.json", overwrite: true);
            return new MessageResponse(
                "Settings saved successfully. A restart may be required for some settings to take effect."
            );
        }
        finally
        {
            if (fileSystem.FileExists(tempPath))
            {
                fileSystem.DeleteFile(tempPath);
            }
        }
    }

    private static bool TryGetAppDataDirectory(JsonElement root, out string? appDataDirectory)
    {
        appDataDirectory = null;

        foreach (var prop in root.EnumerateObject())
        {
            if (
                string.Equals(prop.Name, "AppPaths", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var childProp in prop.Value.EnumerateObject())
                {
                    if (string.Equals(childProp.Name, "AppDataDirectory", StringComparison.OrdinalIgnoreCase))
                    {
                        if (childProp.Value.ValueKind == JsonValueKind.String)
                        {
                            appDataDirectory = childProp.Value.GetString();
                            return true;
                        }
                    }
                }
            }
            else if (string.Equals(prop.Name, "AppDataDirectory", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    appDataDirectory = prop.Value.GetString();
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryGetLogFilePath(JsonElement root, out string? logFilePath)
    {
        logFilePath = null;

        foreach (var prop in root.EnumerateObject())
        {
            if (
                string.Equals(prop.Name, "LoggingOptions", StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var childProp in prop.Value.EnumerateObject())
                {
                    if (string.Equals(childProp.Name, "LogFilePath", StringComparison.OrdinalIgnoreCase))
                    {
                        if (childProp.Value.ValueKind == JsonValueKind.String)
                        {
                            logFilePath = childProp.Value.GetString();
                            return true;
                        }
                    }
                }
            }
            else if (string.Equals(prop.Name, "LogFilePath", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    logFilePath = prop.Value.GetString();
                    return true;
                }
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<OneOf<MessageResponse, ApiError>> UpdateIgnoredUpdateOptionsAsync(
        System.Action<CheckModsExtended.Configuration.IgnoredUpdateOptions> updateAction,
        CancellationToken token = default
    )
    {
        var settingsJson = await GetSettingsAsync(token);

        // Parse the current settings dynamically
        var nodeOptions = new System.Text.Json.Nodes.JsonNodeOptions { PropertyNameCaseInsensitive = true };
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
                var parsedNode = System.Text.Json.Nodes.JsonNode.Parse(settingsJson, nodeOptions, docOptions);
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
        var jsonNode = jsonObject;

        // Extract or create the IgnoredUpdateOptions block
        CheckModsExtended.Configuration.IgnoredUpdateOptions options = new();
        if (jsonNode.TryGetPropertyValue("IgnoredUpdateOptions", out var optionsNode) && optionsNode is not null)
        {
            options =
                JsonSerializer.Deserialize<CheckModsExtended.Configuration.IgnoredUpdateOptions>(
                    optionsNode.ToJsonString(),
                    s_deserializeOptions
                ) ?? new();
        }

        // Apply the requested updates
        updateAction(options);

        // Save back into the JSON node
        jsonNode["IgnoredUpdateOptions"] = System.Text.Json.Nodes.JsonNode.Parse(
            JsonSerializer.Serialize(options, s_serializeOptions)
        );

        // Write the updated document
        var newSettingsJson = jsonNode.ToJsonString(s_serializeOptions);
        return await UpdateSettingsAsync(newSettingsJson, token);
    }
}
