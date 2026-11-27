using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

public interface IJsonManifestParser
{
    Task<ServerModManifestInfo?> ParseServerModManifestAsync(
        string packagePath,
        CancellationToken cancellationToken = default
    );
}
