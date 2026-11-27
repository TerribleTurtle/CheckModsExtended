using System.Collections.Generic;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// In-memory cache storing discovered client plugin DLL records per scanned directory.
/// </summary>
public interface IPluginScanCache
{
    /// <summary>
    /// Stores the scanned plugins for the specified directory.
    /// </summary>
    /// <param name="directory">The scanned plugins directory path.</param>
    /// <param name="plugins">The discovered plugin DLL records.</param>
    void AddPlugins(string directory, IReadOnlyList<PluginDll> plugins);

    /// <summary>
    /// Attempts to retrieve cached plugin records for the specified directory.
    /// </summary>
    /// <param name="directory">The plugins directory path.</param>
    /// <param name="plugins">When this method returns <see langword="true"/>, contains the cached plugin list.</param>
    /// <returns><see langword="true"/> if cached plugins were found; otherwise, <see langword="false"/>.</returns>
    bool TryGetPlugins(string directory, out IReadOnlyList<PluginDll>? plugins);

    /// <summary>
    /// Clears all cached plugin scan results.
    /// </summary>
    void Clear();
}
