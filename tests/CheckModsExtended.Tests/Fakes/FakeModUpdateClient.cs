using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using OneOf;
using SemanticVersioning;

namespace CheckModsExtended.Tests.Fakes;

internal sealed class FakeModUpdateClient : IModUpdateClient
{
    public List<(int ModId, string CurrentVersion)> LastRequestedModUpdates { get; private set; } = [];
    public Func<OneOf<ModUpdatesData, NotFound, ApiError>>? OnGetModUpdates { get; set; }
    public Func<string, OneOf<List<ModDependency>, NotFound, ApiError>>? OnGetModDependencies { get; set; }
    public Func<
        (string Identifier, string Version),
        OneOf<List<ModDependency>, NotFound, ApiError>
    >? OnGetModDependenciesVersioned { get; set; }

    public bool ReturnInvalidSptVersionWhenNull { get; set; }

    public Task<OneOf<ModUpdatesData, NotFound, ApiError>> GetModUpdatesAsync(
        IEnumerable<(int ModId, string CurrentVersion)> modUpdates,
        SemanticVersioning.Version sptVersion,
        CancellationToken cancellationToken = default
    )
    {
        LastRequestedModUpdates = modUpdates.ToList();

        if (OnGetModUpdates is null)
        {
            throw new NotSupportedException();
        }

        return Task.FromResult(OnGetModUpdates());
    }

    public Task<
        OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>
    > GetModDependenciesAsync(
        IEnumerable<(string Identifier, string Version)> modVersions,
        SemanticVersioning.Version? sptVersion = null,
        CancellationToken cancellationToken = default
    )
    {
        var versionsList = modVersions.ToList();
        if (versionsList.Count == 0)
        {
            return Task.FromResult<
                OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>
            >(new NotFound());
        }

        if (ReturnInvalidSptVersionWhenNull && sptVersion is null)
        {
            return Task.FromResult<
                OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>
            >(new InvalidSptVersion());
        }

        var results = new Dictionary<string, List<ModDependency>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawIdentifier, rawVersion) in versionsList)
        {
            var identifier = rawIdentifier ?? string.Empty;
            var version = rawVersion ?? string.Empty;

            OneOf<List<ModDependency>, NotFound, ApiError> singleResult;
            if (OnGetModDependenciesVersioned is not null)
            {
                singleResult = OnGetModDependenciesVersioned((identifier, version));
            }
            else if (OnGetModDependencies is not null)
            {
                singleResult = OnGetModDependencies(identifier);
            }
            else
            {
                throw new NotSupportedException();
            }

            if (singleResult.IsT1)
            {
                return Task.FromResult<
                    OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>
                >(singleResult.AsT1);
            }

            if (singleResult.IsT2)
            {
                return Task.FromResult<
                    OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>
                >(singleResult.AsT2);
            }

            results[$"{identifier}:{version}"] = singleResult.AsT0;
        }

        return Task.FromResult<OneOf<Dictionary<string, List<ModDependency>>, NotFound, InvalidSptVersion, ApiError>>(
            results
        );
    }
}
