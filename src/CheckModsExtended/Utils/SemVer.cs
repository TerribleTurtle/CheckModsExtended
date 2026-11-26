using CheckModsExtended.Models;
using OneOf;
using SemanticVersioning;

namespace CheckModsExtended.Utils;

/// <summary>
/// Helpers for parsing semantic version strings.
/// </summary>
public static class SemVer
{
    /// <summary>
    /// Parses a semantic version.
    /// </summary>
    /// <param name="version">The version string to parse.</param>
    /// <param name="context">Context about what this version represents, used for error reporting.</param>
    /// <returns>A <see cref="OneOf{T0, T1}"/> containing either the parsed <see cref="SemanticVersioning.Version"/> or an <see cref="InvalidSemVer"/> error.</returns>
    public static OneOf<SemanticVersioning.Version, InvalidSemVer> TryParse(string? version, string context)
    {
        if (string.IsNullOrWhiteSpace(version) || !SemanticVersioning.Version.TryParse(version, out var parsed))
        {
            return new InvalidSemVer(version, context);
        }

        return parsed;
    }

    /// <summary>
    /// Compares two version strings numerically, handling leading <c>v</c> prefixes, 2-part versions, and
    /// 4-part System.Version strings (preserving the fourth revision segment when three-part comparison ties).
    /// </summary>
    /// <param name="a">The first version string.</param>
    /// <param name="b">The second version string.</param>
    /// <returns>
    /// A negative integer if <paramref name="a"/> is older than <paramref name="b"/>, zero if equivalent,
    /// or a positive integer if <paramref name="a"/> is newer than <paramref name="b"/>.
    /// </returns>
    public static int CompareVersions(string? a, string? b)
    {
        if (AreVersionsEquivalent(a, b))
        {
            return 0;
        }

        var parsedCmp = a.ParseOrDefault().CompareTo(b.ParseOrDefault());
        if (parsedCmp != 0)
        {
            return parsedCmp;
        }

        if (!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b))
        {
            var aClean = a.Trim().TrimStart('v', 'V');
            var bClean = b.Trim().TrimStart('v', 'V');

            if (
                !aClean.Contains('-', StringComparison.Ordinal)
                && !bClean.Contains('-', StringComparison.Ordinal)
                && System.Version.TryParse(aClean, out var va)
                && System.Version.TryParse(bClean, out var vb)
            )
            {
                return NormalizeSystemVersion(va).CompareTo(NormalizeSystemVersion(vb));
            }
        }

        return 0;
    }

    /// <summary>
    /// Determines whether <paramref name="version"/> satisfies the given SPT version constraint (a semver range).
    /// If the version is a pre-release and is not satisfied by the range directly, it is re-evaluated using its release version (major.minor.patch).
    /// Returns false when the constraint is missing or cannot be parsed.
    /// </summary>
    /// <param name="constraint">The semver range constraint (e.g. "~4.0.0").</param>
    /// <param name="version">The version to test against the constraint.</param>
    /// <returns>True if the version satisfies the constraint; false if it does not or the constraint is invalid.</returns>
    public static bool SatisfiesRange(string? constraint, SemanticVersioning.Version version)
    {
        if (string.IsNullOrWhiteSpace(constraint) || !SemanticVersioning.Range.TryParse(constraint, out var range))
        {
            return false;
        }

        return SatisfiesRange(range, version);
    }

    /// <summary>
    /// Determines whether <paramref name="version"/> satisfies the given SPT version constraint (a parsed semver range).
    /// If the version is a pre-release and is not satisfied by the range directly, it is re-evaluated using its release version (major.minor.patch).
    /// </summary>
    /// <param name="range">The semver range to test against.</param>
    /// <param name="version">The version to test against the range.</param>
    /// <returns>True if the version satisfies the range; otherwise false.</returns>
    public static bool SatisfiesRange(SemanticVersioning.Range? range, SemanticVersioning.Version version)
    {
        if (range == null)
        {
            return false;
        }

        if (range.IsSatisfied(version))
        {
            return true;
        }

        if (version.IsPreRelease)
        {
            var releaseVersion = new SemanticVersioning.Version(version.Major, version.Minor, version.Patch);
            return range.IsSatisfied(releaseVersion);
        }

        return false;
    }

    /// <summary>
    /// Parses a semantic version from a string, returning 0.0.0 if the string is invalid or null.
    /// </summary>
    /// <param name="version">The version string to parse.</param>
    /// <returns>The parsed version or 0.0.0.</returns>
    public static SemanticVersioning.Version ParseOrDefault(this string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return new SemanticVersioning.Version(0, 0, 0);
        }

        var normalized = NormalizeForApiQuery(version);
        if (!SemanticVersioning.Version.TryParse(normalized, out var parsed))
        {
            return new SemanticVersioning.Version(0, 0, 0);
        }

        return parsed;
    }

    /// <summary>
    /// Determines whether two version strings represent the same logical version,
    /// handling differences like "1.0.0" vs "1.0.0.0" or "v1.0.0" vs "1.0.0".
    /// </summary>
    /// <param name="a">The first version string.</param>
    /// <param name="b">The second version string.</param>
    /// <returns>True if the versions are equivalent, otherwise false.</returns>
    public static bool AreVersionsEquivalent(string? a, string? b)
    {
        if (string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }

        var aClean = a!.Trim().TrimStart('v', 'V');
        var bClean = b!.Trim().TrimStart('v', 'V');

        if (int.TryParse(aClean, out var aInt) && aInt >= 0)
        {
            aClean = $"{aInt}.0.0";
        }

        if (int.TryParse(bClean, out var bInt) && bInt >= 0)
        {
            bClean = $"{bInt}.0.0";
        }

        if (string.Equals(aClean, bClean, System.StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Try System.Version first (handles 1.0.0 vs 1.0.0.0)
        if (System.Version.TryParse(aClean, out var va) && System.Version.TryParse(bClean, out var vb))
        {
            return NormalizeSystemVersion(va) == NormalizeSystemVersion(vb);
        }

        // Try SemanticVersioning if System.Version fails (handles 1.0.0-beta)
        if (
            SemanticVersioning.Version.TryParse(aClean, out var sva)
            && SemanticVersioning.Version.TryParse(bClean, out var svb)
        )
        {
            return sva == svb;
        }

        return false;
    }

    /// <summary>
    /// Normalizes a version string for Forge API queries, stripping leading 'v' characters
    /// and converting 2-part (e.g. "1.0" -> "1.0.0") or 4-part (e.g. "1.0.4.0" -> "1.0.4")
    /// versions to 3-part semantic versions.
    /// </summary>
    /// <param name="version">The version string to normalize.</param>
    /// <returns>A normalized semantic version string suitable for API querying, or an empty string if null or whitespace.</returns>
    public static string NormalizeForApiQuery(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return string.Empty;
        }

        var trimmed = version.Trim().TrimStart('v', 'V');
        if (SemanticVersioning.Version.TryParse(trimmed, out var parsedSemVer))
        {
            return parsedSemVer.ToString();
        }

        if (int.TryParse(trimmed, out var singleInt) && singleInt >= 0)
        {
            return $"{singleInt}.0.0";
        }

        if (System.Version.TryParse(trimmed, out var sysVer))
        {
            if (sysVer.Build < 0)
            {
                return $"{sysVer.Major}.{sysVer.Minor}.0";
            }

            return $"{sysVer.Major}.{sysVer.Minor}.{sysVer.Build}";
        }

        return trimmed;
    }

    private static System.Version NormalizeSystemVersion(System.Version v)
    {
        var build = v.Build >= 0 ? v.Build : 0;
        var revision = v.Revision >= 0 ? v.Revision : 0;
        return new System.Version(v.Major, v.Minor, build, revision);
    }
}
