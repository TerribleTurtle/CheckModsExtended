using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace CheckModsExtended.Utils;

/// <summary>
/// Path validation utilities that prevent directory traversal.
/// </summary>
public static class SecurityHelper
{
    /// <summary>
    /// Determines whether the supplied path contains a relative parent-directory traversal segment (<c>..</c>).
    /// Unlike a raw substring check, this permits legitimate folder names that merely contain consecutive dots.
    /// </summary>
    /// <param name="path">The path to inspect.</param>
    /// <returns><c>true</c> if any path segment is <c>..</c>; otherwise, <c>false</c>.</returns>
    public static bool ContainsTraversalSegment(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            var trimmed = segment.Trim();
            if (
                string.Equals(trimmed, "..", StringComparison.Ordinal)
                || trimmed.EndsWith(":..", StringComparison.Ordinal)
            )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates and returns a safe absolute path, preventing directory traversal attacks. Resolves relative path
    /// segments and ensures the result stays within the base path if provided.
    /// </summary>
    /// <param name="inputPath">The input path to validate and sanitize.</param>
    /// <param name="basePath">Optional base path to restrict the result to. If provided, the result must be within this path.</param>
    /// <returns>A safe absolute path or null if the input is invalid or represents a directory traversal attempt.</returns>
    public static string? GetSafePath(string? inputPath, string? basePath = null)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return null;
        }

        var trimmedInput = inputPath.Trim();
        if (
            trimmedInput.StartsWith(@"\\", StringComparison.Ordinal)
            || trimmedInput.StartsWith("//", StringComparison.Ordinal)
        )
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(basePath))
        {
            var trimmedBase = basePath.Trim();
            if (
                trimmedBase.StartsWith(@"\\", StringComparison.Ordinal)
                || trimmedBase.StartsWith("//", StringComparison.Ordinal)
            )
            {
                return null;
            }
        }

        try
        {
            // If no base path is provided, we just resolve and return the absolute path.
            // (Used by InitializationService when determining the raw SPT path)
            if (string.IsNullOrWhiteSpace(basePath))
            {
                var resolved = Path.GetFullPath(inputPath);
                if (
                    resolved.StartsWith(@"\\", StringComparison.Ordinal)
                    || resolved.StartsWith("//", StringComparison.Ordinal)
                )
                {
                    return null;
                }
                return resolved;
            }

            var baseFullPath = Path.GetFullPath(basePath);
            if (
                baseFullPath.StartsWith(@"\\", StringComparison.Ordinal)
                || baseFullPath.StartsWith("//", StringComparison.Ordinal)
            )
            {
                return null;
            }

            // Resolve the input path relative to the base path, not the current working directory.
            var fullPath = Path.GetFullPath(inputPath, baseFullPath);
            if (
                fullPath.StartsWith(@"\\", StringComparison.Ordinal)
                || fullPath.StartsWith("//", StringComparison.Ordinal)
            )
            {
                return null;
            }

            var relativePath = Path.GetRelativePath(baseFullPath, fullPath);

            // Path.GetRelativePath returns "." if the paths are the same.
            // If the resolved path escapes the base directory, it will start with ".."
            // E.g., "..", "..\something", "../something"
            if (
                relativePath == ".."
                || relativePath.StartsWith(".." + Path.DirectorySeparatorChar)
                || relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar)
                || Path.IsPathRooted(relativePath)
            )
            {
                return null;
            }

            return fullPath;
        }
        catch (ArgumentException)
        {
            return null; // Invalid path characters
        }
        catch (PathTooLongException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null; // Path contains a colon in the middle of the string
        }
    }

    /// <summary>
    /// Validates whether a string is an absolute HTTPS URI or a loopback HTTP URI safe for external requests or browser launch.
    /// </summary>
    /// <param name="url">The candidate URL string.</param>
    /// <param name="safeUri">When this method returns <c>true</c>, contains the validated <see cref="Uri"/>.</param>
    /// <returns><c>true</c> if <paramref name="url"/> is an HTTPS or loopback HTTP URI; otherwise, <c>false</c>.</returns>
    public static bool TryGetSafeHttpUri(string? url, [NotNullWhen(true)] out Uri? safeUri)
    {
        safeUri = null;
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var trimmed = url.Trim();
        if (trimmed.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback)
        )
        {
            safeUri = uri;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Validates whether a target is safe to open via the system shell or browser and resolves its canonical URI or directory path.
    /// Returns <c>true</c> only for absolute HTTPS URIs, HTTP loopback URIs, or fully qualified existing local directories.
    /// </summary>
    /// <param name="target">The target URI or local directory path.</param>
    /// <param name="canonicalTarget">When this method returns <c>true</c>, contains the canonical URI or full directory path.</param>
    /// <param name="allowedBaseDirectory">Optional base directory restriction for directory paths.</param>
    /// <param name="fileSystem">Optional file system abstraction for directory checks.</param>
    /// <returns><c>true</c> if the target is safe to open; otherwise, <c>false</c>.</returns>
    public static bool TryResolveSystemOpenTarget(
        string? target,
        [NotNullWhen(true)] out string? canonicalTarget,
        string? allowedBaseDirectory = null,
        IFileSystem? fileSystem = null
    )
    {
        canonicalTarget = null;
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        if (TryGetSafeHttpUri(target, out var safeUri))
        {
            canonicalTarget = safeUri.AbsoluteUri;
            return true;
        }

        var trimmed = target.Trim();
        if (
            trimmed.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0
            || trimmed.StartsWith(@"\\", StringComparison.Ordinal)
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || !Path.IsPathFullyQualified(trimmed)
        )
        {
            return false;
        }

        var safePath = GetSafePath(trimmed, allowedBaseDirectory);
        if (safePath is null)
        {
            return false;
        }

        if (!(fileSystem?.DirectoryExists(safePath) ?? Directory.Exists(safePath)))
        {
            return false;
        }

        canonicalTarget = safePath;
        return true;
    }

    /// <summary>
    /// Validates whether a target is safe to open via the system shell or browser.
    /// Returns true only for absolute HTTPS URIs, HTTP loopback URIs, or existing local directories.
    /// </summary>
    /// <param name="target">The target URI or local directory path.</param>
    /// <param name="allowedBaseDirectory">Optional base directory restriction for directory paths.</param>
    /// <param name="fileSystem">Optional file system abstraction for directory checks.</param>
    /// <returns><c>true</c> if the target is safe to open; otherwise, <c>false</c>.</returns>
    public static bool IsValidSystemOpenTarget(
        string? target,
        string? allowedBaseDirectory = null,
        IFileSystem? fileSystem = null
    )
    {
        return TryResolveSystemOpenTarget(target, out _, allowedBaseDirectory, fileSystem);
    }
}
