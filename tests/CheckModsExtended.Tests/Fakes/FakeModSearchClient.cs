using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using OneOf;
using SemanticVersioning;

namespace CheckModsExtended.Tests.Fakes;

internal sealed class FakeModSearchClient : IModSearchClient
{
    public Func<string, OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>>? OnGetModByGuid { get; set; }
    public Func<string, OneOf<List<ModSearchResult>, ApiError>>? OnSearch { get; set; }
    public Func<
        string,
        SemanticVersioning.Version?,
        OneOf<List<ModSearchResult>, ApiError>
    >? OnSearchWithVersion { get; set; }
    public Func<int, OneOf<ModSearchResult, NotFound, InvalidInput, ApiError>>? OnGetModById { get; set; }
    public Action<IReadOnlyList<string>, SemanticVersioning.Version>? OnPrefetchModsByGuids { get; set; }
    public int PrefetchCallCount { get; private set; }
    public List<string> LastPrefetchedGuids { get; private set; } = [];

    public Task<OneOf<List<ModSearchResult>, ApiError>> SearchModsAsync(
        string modName,
        SemanticVersioning.Version? sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (OnSearchWithVersion is not null)
        {
            return Task.FromResult(OnSearchWithVersion(modName, sptVersion));
        }

        OneOf<List<ModSearchResult>, ApiError> result = OnSearch is not null
            ? OnSearch(modName)
            : new List<ModSearchResult>();
        return Task.FromResult(result);
    }

    public Task<OneOf<ModSearchResult, NotFound, InvalidInput, ApiError>> GetModByIdAsync(
        int modId,
        CancellationToken cancellationToken = default
    )
    {
        if (OnGetModById is null)
        {
            throw new NotSupportedException();
        }

        return Task.FromResult(OnGetModById(modId));
    }

    public Task<OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>> GetModByGuidAsync(
        string modGuid,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError> result = OnGetModByGuid is not null
            ? OnGetModByGuid(modGuid)
            : new NotFound();
        return Task.FromResult(result);
    }

    public async Task<
        OneOf<Dictionary<string, OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>>, ApiError>
    > GetModsByGuidsAsync(
        IEnumerable<string> modGuids,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = new Dictionary<string, OneOf<ModSearchResult, NotFound, NoCompatibleVersion, ApiError>>(
            StringComparer.OrdinalIgnoreCase
        );

        foreach (var guid in modGuids)
        {
            var singleResult = await GetModByGuidAsync(guid, sptVersion, cancellationToken);
            if (singleResult.IsT3)
            {
                return singleResult.AsT3;
            }

            results[guid] = singleResult;
        }

        return results;
    }

    public Task PrefetchModsByGuidsAsync(
        IEnumerable<string> modGuids,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        PrefetchCallCount++;
        LastPrefetchedGuids = [.. modGuids];
        OnPrefetchModsByGuids?.Invoke(LastPrefetchedGuids, sptVersion);
        return Task.CompletedTask;
    }
}
