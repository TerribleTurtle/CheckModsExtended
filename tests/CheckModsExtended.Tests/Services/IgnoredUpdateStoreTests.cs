using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fixtures;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Tests.Services;

/// <summary>
/// Tests for <see cref="IgnoredUpdateStore"/>: file round-tripping, the match predicate (including that a genuinely
/// newer Forge version is NOT suppressed), corruption handling, and the non-overwriting merge.
/// </summary>
public sealed class IgnoredUpdateStoreTests : IDisposable
{
    private readonly FakeFileSystem _fileSystem;
    private readonly string _path;

    public IgnoredUpdateStoreTests()
    {
        _fileSystem = new FakeFileSystem();
        _path = "/mock/ignored-updates.json";
    }

    public void Dispose() { }

    private IgnoredUpdateStore CreateStore()
    {
        return new IgnoredUpdateStore(
            Options.Create(new IgnoredUpdateOptions { FilePath = _path, RemoteUrl = null }),
            Options.Create(new AppPaths { AppDataDirectory = "/mock" }),
            _fileSystem
        );
    }

    private static IgnoredUpdate Entry(int id, string local, string latest, IgnoreSource source = IgnoreSource.User)
    {
        return new IgnoredUpdate(id, local, latest, Name: $"Mod {id}", Source: source);
    }

    [Fact]
    public async Task Load_returns_empty_when_file_missing()
    {
        Assert.Empty(await CreateStore().LoadAsync());
    }

    [Fact]
    public async Task Save_then_load_round_trips_entries()
    {
        await CreateStore().SaveAsync([Entry(1, "1.0.0", "1.0.1"), Entry(2, "2.0.0", "2.1.0")]);

        // New store instance reads from disk.
        var reloaded = await CreateStore().LoadAsync();

        Assert.Equal(2, reloaded.Count);
        Assert.Contains(reloaded, e => e.ApiModId == 1 && e.IgnoredLatestVersion == "1.0.1");
    }

    [Fact]
    public async Task Isignored_matches_on_id_and_both_versions()
    {
        var store = CreateStore();
        await store.SaveAsync([Entry(1, "1.0.0", "1.0.1")]);

        Assert.True(await store.IsIgnoredAsync(1, "1.0.0", "1.0.1"));
        // A genuinely newer Forge release (different latest) must NOT be suppressed.
        Assert.False(await store.IsIgnoredAsync(1, "1.0.0", "1.0.2"));
        // A different mod id is unrelated.
        Assert.False(await store.IsIgnoredAsync(99, "1.0.0", "1.0.1"));
    }

    [Fact]
    public async Task Isignored_is_case_insensitive_on_versions()
    {
        var store = CreateStore();
        await store.SaveAsync([Entry(1, "1.0.0-BETA", "1.0.1-RC")]);

        Assert.True(await store.IsIgnoredAsync(1, "1.0.0-beta", "1.0.1-rc"));
    }

    [Fact]
    public async Task LoadAsync_returns_empty_list_when_json_file_is_corrupt_or_zero_bytes()
    {
        await _fileSystem.WriteAllTextAsync(_path, "{ this is not valid json ");
        Assert.Empty(await CreateStore().LoadAsync());

        await _fileSystem.WriteAllTextAsync(_path, string.Empty);
        Assert.Empty(await CreateStore().LoadAsync());
    }

    [Fact]
    public async Task Mergewithoutoverwrite_adds_new_and_preserves_existing()
    {
        await CreateStore().SaveAsync([Entry(1, "1.0.0", "1.0.1", IgnoreSource.User)]);

        var added = await CreateStore()
            .MergeWithoutOverwriteAsync([
                Entry(1, "1.0.0", "1.0.1", IgnoreSource.User), // duplicate key -> skipped
                Entry(2, "2.0.0", "2.1.0", IgnoreSource.User), // new -> added as Remote
            ]);

        Assert.Equal(1, added);

        var all = await CreateStore().LoadAsync();
        Assert.Equal(2, all.Count);
        Assert.Equal(IgnoreSource.User, all.Single(e => e.ApiModId == 1).Source); // existing not overwritten
        Assert.Equal(IgnoreSource.Remote, all.Single(e => e.ApiModId == 2).Source); // addition tagged remote
    }

    [Fact]
    public async Task Save_does_not_leave_temp_file()
    {
        await CreateStore().SaveAsync([Entry(1, "1.0.0", "1.0.1")]);

        Assert.False(_fileSystem.FileExists(_path + ".tmp"));
        Assert.Empty(
            _fileSystem.GetFiles(
                System.IO.Path.GetDirectoryName(_path)!,
                "*.tmp",
                System.IO.SearchOption.TopDirectoryOnly
            )
        );
    }

    [Fact]
    public async Task Save_cleans_up_unique_temp_file_when_move_throws()
    {
        var failingMoveFs = new FailingMoveWrapper(_fileSystem);
        var store = new IgnoredUpdateStore(
            Options.Create(new IgnoredUpdateOptions { FilePath = _path }),
            Options.Create(new AppPaths()),
            failingMoveFs
        );

        await Assert.ThrowsAsync<System.IO.IOException>(() => store.SaveAsync([Entry(1, "1.0.0", "1.0.1")]));

        Assert.True(failingMoveFs.MoveAttempted);
        Assert.Empty(
            _fileSystem.GetFiles(
                System.IO.Path.GetDirectoryName(_path)!,
                "*.tmp",
                System.IO.SearchOption.TopDirectoryOnly
            )
        );
    }

    private sealed class FailingMoveWrapper(CheckModsExtended.Tests.Fixtures.FakeFileSystem inner)
        : CheckModsExtended.Utils.IFileSystem
    {
        public bool MoveAttempted { get; private set; }

        public bool FileExists(string path)
        {
            return inner.FileExists(path);
        }

        public System.IO.Stream OpenRead(string path)
        {
            return inner.OpenRead(path);
        }

        public System.IO.Stream Open(
            string path,
            System.IO.FileMode mode,
            System.IO.FileAccess access,
            System.IO.FileShare share
        )
        {
            return inner.Open(path, mode, access, share);
        }

        public void DeleteFile(string path)
        {
            inner.DeleteFile(path);
        }

        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
        {
            return inner.ReadAllTextAsync(path, cancellationToken);
        }

        public Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default)
        {
            return inner.WriteAllTextAsync(path, contents, cancellationToken);
        }

        public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
        {
            MoveAttempted = true;
            Assert.True(inner.FileExists(sourceFileName));
            throw new System.IO.IOException("Simulated move failure after temp write");
        }

        public void CreateDirectory(string path)
        {
            inner.CreateDirectory(path);
        }

        public bool DirectoryExists(string path)
        {
            return inner.DirectoryExists(path);
        }

        public void DeleteDirectory(string path, bool recursive)
        {
            inner.DeleteDirectory(path, recursive);
        }

        public string[] GetDirectories(string path)
        {
            return inner.GetDirectories(path);
        }

        public string[] GetFiles(string path, string searchPattern, System.IO.SearchOption searchOption)
        {
            return inner.GetFiles(path, searchPattern, searchOption);
        }

        public string GetCurrentDirectory()
        {
            return inner.GetCurrentDirectory();
        }

        public string? GetFileVersion(string path)
        {
            return inner.GetFileVersion(path);
        }

        public long GetFileLength(string path)
        {
            return inner.GetFileLength(path);
        }
    }

    [Fact]
    public async Task SyncRemoteIgnoresAsync_deduplicates_semantically_equivalent_user_versions()
    {
        var store = CreateStore();
        await store.SaveAsync([Entry(1, "1.0.0.0", "1.0.1.0", IgnoreSource.User)]);

        var added = await store.SyncRemoteIgnoresAsync([
            Entry(1, "1.0.0", "1.0.1", IgnoreSource.Remote),
            Entry(2, "2.0.0", "2.1.0", IgnoreSource.Remote),
        ]);

        Assert.Equal(1, added);
        var loaded = await store.LoadAsync();
        Assert.Equal(2, loaded.Count);
        Assert.Single(loaded, e => e.ApiModId == 1);
        Assert.Equal(IgnoreSource.User, loaded.Single(e => e.ApiModId == 1).Source);
    }

    [Fact]
    public async Task ClearCache_forces_reload_from_disk_on_next_load()
    {
        var store = CreateStore();
        await store.SaveAsync([Entry(1, "1.0.0", "1.0.1")]);
        Assert.Single(await store.LoadAsync());

        _fileSystem.DeleteFile(_path);
        Assert.Single(await store.LoadAsync());

        store.ClearCache();
        Assert.Empty(await store.LoadAsync());
    }
}
