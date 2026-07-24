using System.IO;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ConfirmedMatchStoreTests
{
    private readonly FakeFileSystem _fileSystem;
    private readonly ConfirmedMatchStore _store;
    private readonly string _cacheFilePath;

    public ConfirmedMatchStoreTests()
    {
        _fileSystem = new FakeFileSystem();
        var appPaths = new AppPaths { AppDataDirectory = "C:\\mock\\appdata" };
        _cacheFilePath = Path.Combine(appPaths.AppDataDirectory, "confirmed_matches.json");
        var options = Options.Create(appPaths);

        _store = new ConfirmedMatchStore(_fileSystem, NullLogger<ConfirmedMatchStore>.Instance, options);
    }

    [Fact]
    public async Task Returns_empty_when_file_missing()
    {
        var result = await _store.LoadAsync();
        Assert.Empty(result);
    }

    [Fact]
    public async Task Saves_and_loads_round_trip()
    {
        await _store.SaveConfirmationAsync("local_guid", 12345);

        // Load into a new store to ensure it reads from disk
        var appPaths = new AppPaths { AppDataDirectory = "C:\\mock\\appdata" };
        var options = Options.Create(appPaths);
        var newStore = new ConfirmedMatchStore(_fileSystem, NullLogger<ConfirmedMatchStore>.Instance, options);

        var result = await newStore.LoadAsync();
        
        Assert.Single(result);
        Assert.Contains(result, kvp => kvp.Key == "local_guid" && kvp.Value == 12345);
    }

    [Fact]
    public async Task Handles_corrupted_file_gracefully()
    {
        await _fileSystem.WriteAllTextAsync(_cacheFilePath, "{ INVALID JSON }");

        var result = await _store.LoadAsync();

        Assert.Empty(result);
    }
}
