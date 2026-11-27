namespace CheckModsExtended.Configuration;

/// <summary>
/// Configuration options for the Forge API service.
/// </summary>
public sealed class ForgeApiOptions
{
    /// <summary>
    /// The default base website URL for the SPT Forge.
    /// </summary>
    public const string DefaultSiteBaseUrl = "https://sp-mod.com";

    /// <summary>
    /// The base URL for the Forge API (e.g., https://sp-mod.com/api/v0/).
    /// </summary>
    public string BaseUrl { get; set; } = $"{DefaultSiteBaseUrl}/api/v0/";
}
