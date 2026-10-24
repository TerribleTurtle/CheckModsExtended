using System;
using System.IO;

namespace CheckModsExtended.Configuration;

/// <summary>
/// Configuration for the application paths.
/// </summary>
public sealed class AppPaths
{
    private static readonly string DefaultAppDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SptCheckModsExtended"
    );

    private string _appDataDirectory = DefaultAppDataDirectory;

    /// <summary>The directory holding Check Mods' app data (shared with logs and other local state).</summary>
    public string AppDataDirectory
    {
        get { return _appDataDirectory; }
        set { _appDataDirectory = string.IsNullOrWhiteSpace(value) ? DefaultAppDataDirectory : value; }
    }
}
