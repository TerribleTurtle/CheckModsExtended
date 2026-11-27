using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using OneOf;

namespace CheckModsExtended.Tests.Fakes;

public class FakeSettingsService : ISettingsService
{
    private string _settingsJson = "{}";
    private string? _persistedSettingsJson = "{}";

    public string SettingsJson
    {
        get { return _settingsJson; }
        set
        {
            _settingsJson = value;
            _persistedSettingsJson = value;
        }
    }

    public string? PersistedSettingsJson
    {
        get { return _persistedSettingsJson; }
        set { _persistedSettingsJson = value; }
    }

    public int UpdateIgnoredOptionsCallCount { get; private set; }
    public bool? LastUpdatedUseCommunityList { get; private set; }

    public Task<string> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_settingsJson);
    }

    public Task<string?> GetPersistedSettingsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_persistedSettingsJson);
    }

    public Task<OneOf<string, ApiError>> UpdateSettingsAsync(
        string jsonPayload,
        CancellationToken cancellationToken = default
    )
    {
        SettingsJson = jsonPayload;
        return Task.FromResult<OneOf<string, ApiError>>("OK");
    }

    public Task<OneOf<string, ApiError>> UpdateIgnoredUpdateOptionsAsync(
        System.Action<IgnoredUpdateOptions> updateAction,
        CancellationToken cancellationToken = default
    )
    {
        UpdateIgnoredOptionsCallCount++;
        var opts = new IgnoredUpdateOptions();
        updateAction(opts);
        LastUpdatedUseCommunityList = opts.UseCommunityList;
        return Task.FromResult<OneOf<string, ApiError>>("OK");
    }
}
