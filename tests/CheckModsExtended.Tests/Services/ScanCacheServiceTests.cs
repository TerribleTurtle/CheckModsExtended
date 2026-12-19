using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public class ScanCacheServiceTests
{
    private readonly string _appDataDir;
    private readonly FakeFileSystem _fileSystem;
    private readonly ScanCacheService _service;

    public ScanCacheServiceTests()
    {
        _fileSystem = new FakeFileSystem();
        _appDataDir = Path.Combine(Path.GetTempPath(), "AppData");
        var options = Options.Create(new AppPaths { AppDataDirectory = _appDataDir });
        _service = new ScanCacheService(_fileSystem, NullLogger<ScanCacheService>.Instance, options);
    }

    [Fact]
    public async Task LoadCacheAsync_ReturnsNull_WhenFileDoesNotExist()
    {
        var result = await _service.LoadCacheAsync();
        Assert.Null(result);
    }

    [Fact]
    public async Task SaveAndLoadCacheAsync_WorksCorrectly()
    {
        var response = new ScanResponse(new List<ModDto>(), null, "3.8.0");
        var record = new ScanCacheRecord(TimeProvider.System.GetUtcNow(), null, response);

        await _service.SaveCacheAsync(record);

        var loaded = await _service.LoadCacheAsync();

        Assert.NotNull(loaded);
        Assert.Equal("3.8.0", loaded.Response.SptVersion);
        Assert.Null(loaded.SptPath);
    }

    [Fact]
    public async Task SaveAndLoadCacheAsync_WithSptPath_WorksCorrectly()
    {
        var response = new ScanResponse(new List<ModDto>(), null, "3.8.0");
        var sptPath = Path.Combine(Path.GetTempPath(), "Games", "SPT");
        var record = new ScanCacheRecord(TimeProvider.System.GetUtcNow(), sptPath, response);

        await _service.SaveCacheAsync(record);

        var loaded = await _service.LoadCacheAsync();

        Assert.NotNull(loaded);
        Assert.Equal(sptPath, loaded.SptPath);
    }

    [Fact]
    public async Task LoadCacheForPathAsync_IsolatesCachesPerSptFolder()
    {
        var pathA = Path.Combine(Path.GetTempPath(), "Games", "SPT_40");
        var pathB = Path.Combine(Path.GetTempPath(), "Games", "SPT_41");
        var pathUnscanned = Path.Combine(Path.GetTempPath(), "Games", "SPT_Unscanned");

        var recordA = new ScanCacheRecord(
            TimeProvider.System.GetUtcNow(),
            pathA,
            new ScanResponse(new List<ModDto>(), null, "4.0.13")
        );
        var recordB = new ScanCacheRecord(
            TimeProvider.System.GetUtcNow(),
            pathB,
            new ScanResponse(new List<ModDto>(), null, "4.1.6")
        );

        await _service.SaveCacheAsync(recordA);
        await _service.SaveCacheAsync(recordB);

        var loadedA = await _service.LoadCacheForPathAsync(pathA);
        var loadedB = await _service.LoadCacheForPathAsync(pathB);
        var loadedUnscanned = await _service.LoadCacheForPathAsync(pathUnscanned);

        Assert.NotNull(loadedA);
        Assert.Equal("4.0.13", loadedA.Response.SptVersion);
        Assert.NotNull(loadedB);
        Assert.Equal("4.1.6", loadedB.Response.SptVersion);
        Assert.Null(loadedUnscanned);
    }

    [Fact]
    public async Task SaveCacheAsync_SwallowsExceptions_AndLogsWarning()
    {
        _fileSystem.UnauthorizedPaths.Add(Path.Combine(_appDataDir, "scan_cache.json.tmp"));
        _fileSystem.UnauthorizedPaths.Add(Path.Combine(_appDataDir, "scan_cache.json"));
        var response = new ScanResponse(new List<ModDto>(), null, "3.8.0");
        var record = new ScanCacheRecord(TimeProvider.System.GetUtcNow(), null, response);

        // Should not throw and must clean up any staged .<guid>.tmp file
        await _service.SaveCacheAsync(record);
        Assert.Empty(_fileSystem.GetFiles(_appDataDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ConfirmedMatchStore_SaveConfirmationAsync_cleans_up_unique_tmp_file_when_move_fails()
    {
        var failingMoveFs = new FailingMoveWrapper(_fileSystem);
        using var store = new ConfirmedMatchStore(
            failingMoveFs,
            NullLogger<ConfirmedMatchStore>.Instance,
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir })
        );

        await store.SaveConfirmationAsync("com.test.guid", 123);

        Assert.True(failingMoveFs.MoveAttempted);
        Assert.Empty(_fileSystem.GetFiles(_appDataDir, "*.tmp", SearchOption.AllDirectories));
    }

    private sealed class FailingMoveWrapper(FakeFileSystem inner) : CheckModsExtended.Utils.IFileSystem
    {
        public bool MoveAttempted { get; private set; }

        public bool FileExists(string path)
        {
            return inner.FileExists(path);
        }

        public Stream OpenRead(string path)
        {
            return inner.OpenRead(path);
        }

        public Stream Open(string path, FileMode mode, FileAccess access, FileShare share)
        {
            return inner.Open(path, mode, access, share);
        }

        public void DeleteFile(string path)
        {
            inner.DeleteFile(path);
        }

        public Task<string> ReadAllTextAsync(
            string path,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.ReadAllTextAsync(path, cancellationToken);
        }

        public Task WriteAllTextAsync(
            string path,
            string contents,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.WriteAllTextAsync(path, contents, cancellationToken);
        }

        public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
        {
            MoveAttempted = true;
            Assert.True(inner.FileExists(sourceFileName));
            throw new IOException("Simulated move failure after temp write");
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

        public string[] GetFiles(string path, string searchPattern, SearchOption searchOption)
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
    public async Task LoadCacheAsync_SwallowsExceptions_AndReturnsNull()
    {
        var cacheFilePath = Path.Combine(_appDataDir, "scan_cache.json");
        await _fileSystem.WriteAllTextAsync(cacheFilePath, "{}");
        _fileSystem.UnauthorizedPaths.Add(cacheFilePath);

        // Should not throw
        var loaded = await _service.LoadCacheAsync();
        Assert.Null(loaded);
    }
}
