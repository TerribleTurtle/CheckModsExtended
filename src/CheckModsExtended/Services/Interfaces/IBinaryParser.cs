using System.Collections.Generic;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Parses .NET assembly metadata from client plugin and server mod DLL files without loading them for execution.
/// </summary>
public interface IBinaryParser
{
    /// <summary>
    /// Extracts the <see cref="BepInPluginAttribute"/> metadata from a BepInEx plugin DLL.
    /// </summary>
    /// <param name="dllPath">The absolute path to the plugin DLL.</param>
    /// <returns>The extracted <see cref="BepInPluginAttribute"/>, or <see langword="null"/> if not found.</returns>
    BepInPluginAttribute? ExtractBepInPlugin(string dllPath);

    /// <summary>
    /// Reads plugin attribute metadata, assembly name, and referenced assembly names from a plugin DLL.
    /// </summary>
    /// <param name="dllPath">The absolute path to the plugin DLL.</param>
    /// <returns>
    /// A tuple containing the extracted <see cref="BepInPluginAttribute"/>, assembly name, and referenced assembly names.
    /// </returns>
    (BepInPluginAttribute? Plugin, string? AssemblyName, HashSet<string>? ReferencedNames) ReadPluginDllInfo(
        string dllPath
    );

    /// <summary>
    /// Extracts SPT server mod metadata from a server mod DLL implementing <c>AbstractModMetadata</c>.
    /// </summary>
    /// <param name="dllPath">The absolute path to the server mod DLL.</param>
    /// <returns>The extracted <see cref="ServerModBinaryInfo"/>, or <see langword="null"/> if not a server mod DLL.</returns>
    ServerModBinaryInfo? ExtractServerModMetadata(string dllPath);
}
