using System.Collections.Generic;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using SPTarkov.DI.Annotations;

namespace CheckModsExtended.Services;

/// <inheritdoc />
[Injectable(InjectionType.Singleton)]
public sealed class PendingScanState : IPendingScanState
{
    private readonly object _lock = new();
    private List<Mod> _mods = [];
    private List<PendingConfirmation> _pendingConfirmations = [];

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
    public void UpdateState(IReadOnlyList<Mod> mods, IReadOnlyList<PendingConfirmation> pendingConfirmations)
    {
        lock (_lock)
        {
            _mods = mods.ToList();
            _pendingConfirmations = pendingConfirmations.ToList();
        }
    }

    /// <inheritdoc />
    public bool RemoveConfirmation(string localGuid)
    {
        lock (_lock)
        {
            var conf = _pendingConfirmations.FirstOrDefault(c => c.OriginalMod.Local.Guid == localGuid);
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
            confirmation = _pendingConfirmations.FirstOrDefault(c => c.OriginalMod.Local.Guid == localGuid);
            return confirmation != null;
        }
    }

    /// <inheritdoc />
    public void UpdateMod(Mod mod)
    {
        lock (_lock)
        {
            var index = _mods.FindIndex(m => m.Local.Guid == mod.Local.Guid);
            if (index >= 0)
            {
                _mods[index] = mod;
            }
        }
    }
}
