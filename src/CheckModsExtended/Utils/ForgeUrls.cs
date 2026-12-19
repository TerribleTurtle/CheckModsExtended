using System;
using CheckModsExtended.Configuration;

namespace CheckModsExtended.Utils;

/// <summary>
/// Builds Forge website URLs for mod detail pages and downloads.
/// </summary>
public static class ForgeUrls
{
    private const string BaseUrl = ForgeApiOptions.DefaultSiteBaseUrl;

    /// <summary>
    /// Builds the URL of a mod's detail page on the Forge.
    /// </summary>
    /// <param name="modId">The Forge mod ID.</param>
    /// <param name="slug">The mod's URL slug.</param>
    public static string ModPage(int modId, string? slug)
    {
        var encodedSlug = string.IsNullOrWhiteSpace(slug) ? string.Empty : Uri.EscapeDataString(slug);
        return $"{BaseUrl}/mod/{modId}/{encodedSlug}";
    }

    /// <summary>
    /// Builds the URL to download a specific version of a mod from the Forge.
    /// </summary>
    /// <param name="modId">The Forge mod ID.</param>
    /// <param name="slug">The mod's URL slug.</param>
    /// <param name="version">The version to download.</param>
    public static string Download(int modId, string? slug, string? version)
    {
        var encodedSlug = string.IsNullOrWhiteSpace(slug) ? string.Empty : Uri.EscapeDataString(slug);
        var encodedVersion = string.IsNullOrWhiteSpace(version) ? string.Empty : Uri.EscapeDataString(version);
        return $"{BaseUrl}/mod/download/{modId}/{encodedSlug}/{encodedVersion}";
    }
}
