using System;
using System.Linq;
using CheckModsExtended.Configuration;
using Spectre.Console;

namespace CheckModsExtended.Services.UI;

/// <summary>
/// Shared formatting utility for rendering UI components.
/// </summary>
public static class UiFormattingUtility
{
    /// <summary>
    /// Formats mod name and author for display, truncating them to max lengths.
    /// </summary>
    public static (string displayName, string displayAuthor) FormatModDisplayStrings(string modName, string author)
    {
        var displayName =
            modName.Length > MatchingConstants.MaxDisplayNameLength
                ? modName[..(MatchingConstants.MaxDisplayNameLength - 3)] + "..."
                : modName;
        var displayAuthor =
            author.Length > MatchingConstants.MaxDisplayAuthorLength
                ? author[..(MatchingConstants.MaxDisplayAuthorLength - 3)] + "..."
                : author;

        return (displayName, displayAuthor);
    }

    /// <summary>
    /// Formats a mod name as a clickable link if the URL is safe, otherwise escapes it.
    /// </summary>
    public static string FormatModLink(string name, string? apiUrl)
    {
        var escaped = name.EscapeMarkup();
        if (IsLinkUrlSafe(apiUrl))
        {
            return $"[white link={apiUrl}]{escaped}[/]";
        }
        return $"[white]{escaped}[/]";
    }

    /// <summary>
    /// Wraps markup in a clickable link if the URL is safe.
    /// </summary>
    public static string WithLink(string displayMarkup, string? url)
    {
        return IsLinkUrlSafe(url) ? $"[link={url}]{displayMarkup}[/]" : displayMarkup;
    }

    /// <summary>
    /// Formats a URL with a concise OSC-8 link label when terminal hyperlinks are supported, falling back to the escaped URL.
    /// </summary>
    /// <param name="url">The target URL.</param>
    /// <param name="label">The concise link label shown when OSC-8 links are supported.</param>
    /// <returns>Spectre.Console markup representing the link.</returns>
    public static string FormatShortLink(string? url, string label)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        if (AnsiConsole.Profile.Capabilities.Links && IsLinkUrlSafe(url))
        {
            return $"[link={url}]{label.EscapeMarkup()}[/]";
        }

        return $"[link]{url.EscapeMarkup()}[/]";
    }

    /// <summary>
    /// Checks if a URL is safe to use in a Spectre.Console link tag.
    /// </summary>
    public static bool IsLinkUrlSafe(string? url)
    {
        return !string.IsNullOrWhiteSpace(url)
            && !url.Contains('[')
            && !url.Contains(']')
            && !url.Any(char.IsWhiteSpace)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
