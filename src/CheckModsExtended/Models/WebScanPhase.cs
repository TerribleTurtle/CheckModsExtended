namespace CheckModsExtended.Models;

/// <summary>
/// Structured lowercase phase identifiers emitted by pipeline steps for Web SSE progress tracking.
/// </summary>
public static class WebScanPhase
{
    /// <summary>General or unclassified step phase.</summary>
    public const string General = "general";

    /// <summary>Validating SPT installation path and version.</summary>
    public const string Validating = "validating";

    /// <summary>Loading and scanning local mods.</summary>
    public const string Loading = "loading";

    /// <summary>Reconciling server and client mod components.</summary>
    public const string Reconciling = "reconciling";

    /// <summary>Verifying mods against Forge API records.</summary>
    public const string Verifying = "verifying";

    /// <summary>Enriching matched mods with version and update data.</summary>
    public const string Enriching = "enriching";

    /// <summary>Checking mod SPT version compatibility.</summary>
    public const string Compatibility = "compatibility";

    /// <summary>Resolving mod dependency trees and update deltas.</summary>
    public const string Dependencies = "dependencies";

    /// <summary>Checking or refreshing the community ignore list.</summary>
    public const string CommunityIgnores = "community_ignores";

    /// <summary>Checking for CheckModsExtended application updates.</summary>
    public const string CheckingAppUpdate = "checking_app_update";

    /// <summary>Planning or installing mod updates.</summary>
    public const string Updating = "updating";
}
