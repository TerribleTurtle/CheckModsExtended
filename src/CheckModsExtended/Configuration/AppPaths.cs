using System;
using System.IO;
using CheckModsExtended.Utils;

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

    /// <summary>The directory holding CheckModsExtended's app data (shared with logs and other local state).</summary>
    public string AppDataDirectory
    {
        get { return _appDataDirectory; }
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                _appDataDirectory = DefaultAppDataDirectory;
                return;
            }

            if (SecurityHelper.ContainsTraversalSegment(value) || SecurityHelper.GetSafePath(value) is null)
            {
                throw new ArgumentException("Invalid AppDataDirectory path.", nameof(value));
            }

            _appDataDirectory = value;
        }
    }
}
