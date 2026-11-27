using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Services;

/// <summary>
/// Thread-safe in-memory <see cref="IPluginScanCache"/> keyed by plugins directory path.
/// </summary>
public sealed class PluginScanCache : IPluginScanCache
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<PluginDll>> _cache = new(
        StringComparer.OrdinalIgnoreCase
    );

    /// <inheritdoc />
    public void AddPlugins(string directory, IReadOnlyList<PluginDll> plugins)
    {
        _cache[directory] = plugins;
    }

    /// <inheritdoc />
    public bool TryGetPlugins(string directory, out IReadOnlyList<PluginDll>? plugins)
    {
        return _cache.TryGetValue(directory, out plugins);
    }

    /// <inheritdoc />
    public void Clear()
    {
        _cache.Clear();
    }
}
