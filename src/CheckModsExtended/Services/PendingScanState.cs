using System;
using System.Collections.Generic;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Services;

/// <inheritdoc />
public sealed class PendingScanState : IPendingScanState
{
    private readonly object _lock = new();
    private List<Mod> _mods = [];
    private List<PendingConfirmation> _pendingConfirmations = [];
    private SemanticVersioning.Version? _sptVersion;
    private MisplacedModReport? _misplacedReport;
    private string? _activeSptPath;

    /// <inheritdoc />
    public IReadOnlyList<Mod> Mods
    {
        get
        {
            lock (_lock)
            {
                return _mods.ToList();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<PendingConfirmation> PendingConfirmations
    {
        get
        {
            lock (_lock)
            {
                return _pendingConfirmations.ToList();
            }
        }
    }

    /// <inheritdoc />
    public SemanticVersioning.Version? SptVersion
    {
        get
        {
            lock (_lock)
            {
                return _sptVersion;
            }
        }
    }

    /// <inheritdoc />
    public MisplacedModReport? MisplacedReport
    {
        get
        {
            lock (_lock)
            {
                return _misplacedReport;
            }
        }
    }

    /// <inheritdoc />
    public string? ActiveSptPath
    {
        get
        {
            lock (_lock)
            {
                return _activeSptPath;
            }
        }
    }

    /// <inheritdoc />
    public void SetActiveSptPath(string? sptPath)
    {
        lock (_lock)
        {
            _activeSptPath = string.IsNullOrWhiteSpace(sptPath) ? null : sptPath;
        }
    }

    /// <inheritdoc />
    public void UpdateState(
        IReadOnlyList<Mod> mods,
        IReadOnlyList<PendingConfirmation> pendingConfirmations,
        SemanticVersioning.Version? sptVersion = null,
        MisplacedModReport? misplacedReport = null
    )
    {
        lock (_lock)
        {
            _mods = mods.ToList();
            _pendingConfirmations = pendingConfirmations.ToList();
            _sptVersion = sptVersion;
            _misplacedReport = misplacedReport;
        }
    }

    /// <inheritdoc />
    public bool RemoveConfirmation(string localGuid)
    {
        lock (_lock)
        {
            var conf = _pendingConfirmations.FirstOrDefault(c =>
                string.Equals(c.OriginalMod.Local.Guid, localGuid, StringComparison.OrdinalIgnoreCase)
            );
            if (conf != null)
            {
                _pendingConfirmations.Remove(conf);
                return true;
            }
            return false;
        }
    }

    /// <inheritdoc />
    public bool TryGetConfirmation(string localGuid, out PendingConfirmation? confirmation)
    {
        lock (_lock)
        {
            confirmation = _pendingConfirmations.FirstOrDefault(c =>
                string.Equals(c.OriginalMod.Local.Guid, localGuid, StringComparison.OrdinalIgnoreCase)
            );
            return confirmation != null;
        }
    }

    /// <inheritdoc />
    public void UpdateMod(Mod mod)
    {
        lock (_lock)
        {
            var index = -1;

            if (!string.IsNullOrWhiteSpace(mod.Local.FilePath))
            {
                index = _mods.FindIndex(m =>
                    string.Equals(m.Local.Guid, mod.Local.Guid, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(m.Local.FilePath, mod.Local.FilePath, StringComparison.OrdinalIgnoreCase)
                );
            }

            if (index < 0)
            {
                index = _mods.FindIndex(m =>
                    string.Equals(m.Local.Guid, mod.Local.Guid, StringComparison.OrdinalIgnoreCase)
                    && m.Local.IsServerMod == mod.Local.IsServerMod
                    && string.Equals(m.Local.LocalName, mod.Local.LocalName, StringComparison.OrdinalIgnoreCase)
                );
            }

            if (index < 0)
            {
                index = _mods.FindIndex(m =>
                    string.Equals(m.Local.Guid, mod.Local.Guid, StringComparison.OrdinalIgnoreCase)
                );
            }

            if (index >= 0)
            {
                _mods[index] = mod;
            }
        }
    }
}
