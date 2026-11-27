using System.Text.Json.Serialization;

namespace CheckModsExtended.Models.Api;

/// <summary>
/// Represents a single-mod API response envelope from the Forge API.
/// </summary>
/// <param name="Success">Whether the API request succeeded.</param>
/// <param name="Data">The returned mod details, or <see langword="null"/> when unavailable.</param>
public sealed record ModApiResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] ModSearchResult? Data
);
