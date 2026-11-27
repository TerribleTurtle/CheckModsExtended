using System.Collections.Generic;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Services.Utils;

/// <summary>
/// Validates extracted local mod metadata fields and produces load warnings for missing or malformed values.
/// </summary>
public static class ModMetadataValidator
{
    /// <summary>
    /// Validates the required metadata fields of a local mod and returns any validation warnings.
    /// </summary>
    /// <param name="name">The mod display name.</param>
    /// <param name="author">The mod author name.</param>
    /// <param name="version">The mod version string.</param>
    /// <param name="guid">The mod unique identifier.</param>
    /// <returns>A list of human-readable warning messages; empty if all fields are valid.</returns>
    public static List<string> ValidateModMetadata(string name, string author, string version, string guid)
    {
        List<string> warnings = [];

        if (string.IsNullOrWhiteSpace(name))
        {
            warnings.Add("Missing mod name");
        }

        if (string.IsNullOrWhiteSpace(author))
        {
            warnings.Add("Missing author");
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            warnings.Add("Missing version");
        }
        else if (!IsValidVersion(version))
        {
            warnings.Add($"Invalid version format: {version}");
        }

        if (string.IsNullOrWhiteSpace(guid))
        {
            warnings.Add("Missing GUID");
        }

        return warnings;
    }

    private static bool IsValidVersion(string version)
    {
        return SemVer.TryParse(version, "ModMetadataValidator").IsT0;
    }
}
