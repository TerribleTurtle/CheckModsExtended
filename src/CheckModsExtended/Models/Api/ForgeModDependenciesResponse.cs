using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheckModsExtended.Configuration;

namespace CheckModsExtended.Models;

/// <summary>
/// Response from the Forge API mod dependencies endpoint.
/// </summary>
/// <param name="Success">Whether the API request was successful.</param>
/// <param name="Data">The dependency trees keyed by the queried <c>identifier:version</c> pair.</param>
public sealed record ModDependenciesApiResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")]
    [property: JsonConverter(typeof(ModDependenciesDataConverter))]
        Dictionary<string, List<ModDependency>>? Data
);

/// <summary>
/// Deserializes the Forge API <c>/mods/dependencies</c> <c>data</c> payload, which is a JSON object keyed by
/// <c>identifier:version</c> (or an empty/legacy array in older fixtures).
/// </summary>
public sealed class ModDependenciesDataConverter : JsonConverter<Dictionary<string, List<ModDependency>>>
{
    /// <inheritdoc />
    public override Dictionary<string, List<ModDependency>>? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        var result = new Dictionary<string, List<ModDependency>>(StringComparer.OrdinalIgnoreCase);

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var list =
                JsonSerializer.Deserialize(ref reader, CheckModsExtendedJsonSerializerContext.Default.ListModDependency)
                ?? [];
            if (list.Count > 0)
            {
                result[string.Empty] = list;
            }
            return result;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Unexpected token {reader.TokenType} when reading mod dependencies data.");
        }

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected PropertyName token, got {reader.TokenType}.");
            }

            var key = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON while reading dependency entry.");
            }

            var deps =
                JsonSerializer.Deserialize(ref reader, CheckModsExtendedJsonSerializerContext.Default.ListModDependency)
                ?? [];
            result[key] = deps;
        }

        return result;
    }

    /// <inheritdoc />
    public override void Write(
        Utf8JsonWriter writer,
        Dictionary<string, List<ModDependency>> value,
        JsonSerializerOptions options
    )
    {
        writer.WriteStartObject();
        foreach (var (key, deps) in value)
        {
            writer.WritePropertyName(key);
            JsonSerializer.Serialize(writer, deps, CheckModsExtendedJsonSerializerContext.Default.ListModDependency);
        }
        writer.WriteEndObject();
    }
}

/// <summary>
/// Represents a dependency from the Forge API dependencies endpoint.
/// </summary>
/// <param name="Id">The numeric ID of the dependency.</param>
/// <param name="Guid">The unique identifier of the dependency.</param>
/// <param name="Name">The display name of the dependency.</param>
/// <param name="Slug">The URL slug for the dependency.</param>
/// <param name="LatestCompatibleVersion">The latest compatible version of the dependency.</param>
/// <param name="Conflict">Whether there is a conflict with this dependency.</param>
/// <param name="Dependencies">A nested list of further dependencies.</param>
public sealed record ModDependency(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("guid")] string Guid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("latest_compatible_version")] DependencyVersionInfo? LatestCompatibleVersion,
    [property: JsonPropertyName("conflict")] bool Conflict,
    [property: JsonPropertyName("dependencies")] List<ModDependency>? Dependencies
);

/// <summary>
/// Version information for a dependency.
/// </summary>
/// <param name="Id">The numeric ID of the version.</param>
/// <param name="Version">The version string.</param>
/// <param name="Link">A download link for the version.</param>
/// <param name="ContentLength">The file size of the download in bytes.</param>
/// <param name="FikaCompatibility">Compatibility information with the Fika mod.</param>
public sealed record DependencyVersionInfo(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("link")] string? Link,
    [property: JsonPropertyName("content_length")] long? ContentLength,
    [property: JsonPropertyName("fika_compatibility")] string? FikaCompatibility
);
