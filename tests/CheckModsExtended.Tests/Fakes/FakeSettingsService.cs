using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using OneOf;

namespace CheckModsExtended.Tests.Fakes;

public class FakeSettingsService : ISettingsService
{
    public string SettingsJson { get; set; } = "{}";
    public int UpdateIgnoredOptionsCallCount { get; private set; }
    public bool? LastUpdatedUseCommunityList { get; private set; }

    public Task<string> GetSettingsAsync(CancellationToken token = default)
    {
        return Task.FromResult(SettingsJson);
    }

    public Task<OneOf<MessageResponse, ApiError>> UpdateSettingsAsync(
        string jsonPayload,
        CancellationToken token = default
    )
    {
        SettingsJson = jsonPayload;
        return Task.FromResult<OneOf<MessageResponse, ApiError>>(new MessageResponse("OK"));
    }

    public Task<OneOf<MessageResponse, ApiError>> UpdateIgnoredUpdateOptionsAsync(
        System.Action<IgnoredUpdateOptions> updateAction,
        CancellationToken token = default
    )
    {
        UpdateIgnoredOptionsCallCount++;
        var opts = new IgnoredUpdateOptions();
        updateAction(opts);
        LastUpdatedUseCommunityList = opts.UseCommunityList;
        return Task.FromResult<OneOf<MessageResponse, ApiError>>(new MessageResponse("OK"));
    }
}
