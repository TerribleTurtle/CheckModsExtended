using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Tests.Fakes;

/// <summary>
/// Fake implementation of <see cref="IIgnoredUpdateStore"/>.
/// </summary>
public sealed class FakeIgnoredUpdateStore : IIgnoredUpdateStore
{
    private readonly List<IgnoredUpdate> _store = [];

    /// <summary>
    /// Helper to arrange the store in tests.
    /// </summary>
    public List<IgnoredUpdate> Store
    {
        get { return _store.ToList(); }
        set
        {
            _store.Clear();
            _store.AddRange(value);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<IgnoredUpdate>> LoadAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<IgnoredUpdate>>(_store.ToList());
    }

    /// <inheritdoc />
    public async Task<bool> IsIgnoredAsync(Mod mod, CancellationToken cancellationToken = default)
    {
        return await GetIgnoredUpdateAsync(mod, cancellationToken) is not null;
    }

    /// <inheritdoc />
    public Task<IgnoredUpdate?> GetIgnoredUpdateAsync(Mod mod, CancellationToken cancellationToken = default)
    {
        if (!mod.Api.ApiModId.HasValue || mod.Api.ApiModId.Value <= 0 || mod.Update.LatestVersion is null)
        {
            return Task.FromResult<IgnoredUpdate?>(null);
        }

        var exact = _store.FirstOrDefault(x =>
            x.ApiModId == mod.Api.ApiModId.Value
            && StringComparer.OrdinalIgnoreCase.Equals(x.LocalVersion, mod.Local.LocalVersion)
            && StringComparer.OrdinalIgnoreCase.Equals(x.IgnoredLatestVersion, mod.Update.LatestVersion)
        );
        if (exact is not null)
        {
            return Task.FromResult<IgnoredUpdate?>(exact);
        }

        return Task.FromResult(
            _store.FirstOrDefault(x =>
                x.ApiModId == mod.Api.ApiModId.Value
                && SemVer.AreVersionsEquivalent(x.LocalVersion, mod.Local.LocalVersion)
                && SemVer.AreVersionsEquivalent(x.IgnoredLatestVersion, mod.Update.LatestVersion)
            )
        );
    }

    /// <inheritdoc />
    public Task SaveAsync(IReadOnlyList<IgnoredUpdate> entries, CancellationToken cancellationToken = default)
    {
        _store.Clear();
        _store.AddRange(entries);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<int> SyncRemoteIgnoresAsync(
        IReadOnlyList<IgnoredUpdate> incoming,
        CancellationToken cancellationToken = default
    )
    {
        return Task.FromResult(0);
    }

    /// <inheritdoc />
    public void ClearCache()
    {
        _store.Clear();
    }

    public Task<int> MergeWithoutOverwriteAsync(
        IReadOnlyList<IgnoredUpdate> incoming,
        CancellationToken cancellationToken = default
    )
    {
        int added = 0;
        foreach (var entry in incoming)
        {
            if (
                !_store.Any(x =>
                    x.ApiModId == entry.ApiModId
                    && StringComparer.OrdinalIgnoreCase.Equals(x.LocalVersion, entry.LocalVersion)
                    && StringComparer.OrdinalIgnoreCase.Equals(x.IgnoredLatestVersion, entry.IgnoredLatestVersion)
                )
            )
            {
                _store.Add(entry);
                added++;
            }
        }
        return Task.FromResult(added);
    }
}
