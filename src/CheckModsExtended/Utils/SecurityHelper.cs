using System;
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
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        if (Uri.TryCreate(target, UriKind.Absolute, out var uri))
        {
            if (
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback)
            )
            {
                return true;
            }
        }

        if (target.StartsWith(@"\\", StringComparison.Ordinal) || target.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        var safePath = GetSafePath(target, allowedBaseDirectory);
        if (safePath is null)
        {
            return false;
        }

        return fileSystem?.DirectoryExists(safePath) ?? Directory.Exists(safePath);
    }
}
