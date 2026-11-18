using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Tests.Fakes;

public class FakeConfirmedMatchStore : IConfirmedMatchStore
{
    public Dictionary<string, int> Matches { get; } = new(System.StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyDictionary<string, int>> LoadAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyDictionary<string, int>>(Matches);
    }

    public Task SaveConfirmationAsync(string localGuid, int apiModId, CancellationToken cancellationToken = default)
    {
        Matches[localGuid] = apiModId;
        return Task.CompletedTask;
    }

    public Task<bool> RemoveConfirmationAsync(string localGuid, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Matches.Remove(localGuid));
    }

    public void ClearCache()
    {
        Matches.Clear();
    }
}
