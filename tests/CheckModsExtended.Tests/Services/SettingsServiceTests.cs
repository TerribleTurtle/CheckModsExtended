using System;
using System.Text.Json;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fixtures;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class SettingsServiceTests
{
    private readonly FakeFileSystem _fileSystem;
    private readonly SettingsService _settingsService;

    public SettingsServiceTests()
    {
        _fileSystem = new FakeFileSystem();
        _settingsService = new SettingsService(_fileSystem);
    }

    [Fact]
    public async Task GetSettingsAsync_FallsBackToExample_IfAppSettingsIsMissing()
    {
        string exampleJson = "{\"setting\": \"example\"}";
        _fileSystem.Files["appsettings.example.json"] = System.Text.Encoding.UTF8.GetBytes(exampleJson);

        string result = await _settingsService.GetSettingsAsync();

        Assert.Equal(exampleJson, result);
    }

    [Fact]
    public async Task GetSettingsAsync_ReturnsEmptyObject_IfBothAreMissing()
    {
        string result = await _settingsService.GetSettingsAsync();

        Assert.Equal("{}", result);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsSuccess_IfJsonIsValid()
    {
        string validJson = "{\"setting\": \"new value\"}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(validJson);

        Assert.True(result.IsT0);
        Assert.NotNull(result.AsT0.Message);

        string writtenContent = await _fileSystem.ReadAllTextAsync("appsettings.json");
        Assert.Equal(validJson, writtenContent);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_IfJsonIsInvalid()
    {
        string invalidJson = "{ invalid json";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(invalidJson);

        Assert.True(result.IsT1);
        Assert.IsType<ApiError>(result.AsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenPayloadExceedsMaxLength()
    {
        string largePayload = "{\"key\": \"" + new string('x', 70000) + "\"}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(largePayload);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenJsonRootIsNotObject()
    {
        string arrayJson = "[1, 2, 3]";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(arrayJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenAppDataDirectoryContainsTraversal()
    {
        string traversalJson = "{\"AppPaths\": {\"AppDataDirectory\": \"../escape/path\"}}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(traversalJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenAppDataDirectoryFailsGetSafePath()
    {
        string invalidPathJson = "{\"AppPaths\": {\"AppDataDirectory\": \"invalid\0path\"}}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(invalidPathJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsSuccess_WhenAppDataDirectoryIsValid()
    {
        string validJson = "{\"AppPaths\": {\"AppDataDirectory\": \"C:\\\\Valid\\\\AppData\"}}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(validJson);

        Assert.True(result.IsT0);
        Assert.True(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public void AppPaths_AppDataDirectory_ThrowsArgumentException_WhenPathContainsTraversal()
    {
        var appPaths = new AppPaths();

        Assert.Throws<ArgumentException>(() =>
        {
            appPaths.AppDataDirectory = "../traversal";
        });
    }

    [Fact]
    public void AppPaths_AppDataDirectory_ThrowsArgumentException_WhenPathFailsGetSafePath()
    {
        var appPaths = new AppPaths();

        Assert.Throws<ArgumentException>(() =>
        {
            appPaths.AppDataDirectory = "invalid\0path";
        });
    }

    [Fact]
    public void AppPaths_AppDataDirectory_AcceptsValidPath()
    {
        var appPaths = new AppPaths();
        appPaths.AppDataDirectory = @"C:\Valid\Path";

        Assert.Equal(@"C:\Valid\Path", appPaths.AppDataDirectory);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenLogFilePathContainsTraversal()
    {
        string traversalJson = "{\"LoggingOptions\": {\"LogFilePath\": \"../escape/log.txt\"}}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(traversalJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenLogFilePathFailsGetSafePath()
    {
        string uncJson = "{\"LoggingOptions\": {\"LogFilePath\": \"\\\\\\\\remote\\\\share\\\\log.txt\"}}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(uncJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsSuccess_WhenLogFilePathIsValid()
    {
        string validJson = "{\"LoggingOptions\": {\"LogFilePath\": \"C:\\\\Valid\\\\log.txt\"}}";

        OneOf.OneOf<MessageResponse, ApiError> result = await _settingsService.UpdateSettingsAsync(validJson);

        Assert.True(result.IsT0);
        Assert.True(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_CleansUpTempFile_WhenMoveFails()
    {
        var fakeFs = new FakeFileSystem();
        var failingFs = new FailingMoveFileSystem(fakeFs);
        var service = new SettingsService(failingFs);

        await Assert.ThrowsAsync<System.IO.IOException>(async () =>
        {
            await service.UpdateSettingsAsync("{\"setting\": \"val\"}");
        });

        Assert.False(fakeFs.FileExists("appsettings.json.tmp"));
    }

    [Fact]
    public async Task UpdateIgnoredUpdateOptionsAsync_DoesNotThrow_WhenSettingsJsonIsArray()
    {
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes("[1, 2, 3]");

        var result = await _settingsService.UpdateIgnoredUpdateOptionsAsync(options =>
        {
            options.UseCommunityList = true;
        });

        Assert.True(result.IsT0);
    }

    [Fact]
    public async Task UpdateIgnoredUpdateOptionsAsync_DoesNotThrow_WhenSettingsJsonIsPrimitive()
    {
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes("\"plain text\"");

        var result = await _settingsService.UpdateIgnoredUpdateOptionsAsync(options =>
        {
            options.UseCommunityList = true;
        });

        Assert.True(result.IsT0);
    }

    [Fact]
    public async Task UpdateSettingsAsync_RejectsTraversalOrUncInIgnoredFilePathFlatColonKeysAndDuplicateKeys()
    {
        var ignoredTraversal = "{\"IgnoredUpdateOptions\": {\"FilePath\": \"../escape.json\"}}";
        var res1 = await _settingsService.UpdateSettingsAsync(ignoredTraversal);
        Assert.True(res1.IsT1);

        var flatColonUnc = "{\"AppPaths:AppDataDirectory\": \"\\\\\\\\evil-server\\\\share\"}";
        var res2 = await _settingsService.UpdateSettingsAsync(flatColonUnc);
        Assert.True(res2.IsT1);

        var duplicateSecondMalicious =
            "{\"AppPaths\": {\"AppDataDirectory\": \"C:\\\\Safe\", \"AppDataDirectory\": \"../bad\"}}";
        var res3 = await _settingsService.UpdateSettingsAsync(duplicateSecondMalicious);
        Assert.True(res3.IsT1);

        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateIgnoredUpdateOptionsAsync_serializes_concurrent_updates_without_losing_changes()
    {
        var innerFs = new FakeFileSystem();
        innerFs.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes("{}");
        var delayedFs = new DelayedReadFileSystem(innerFs, delayMs: 40);
        var service = new SettingsService(delayedFs);

        var taskA = service.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.UseCommunityList = true;
        });
        var taskB = service.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.FilePath = "custom-ignores.json";
        });

        var results = await Task.WhenAll(taskA, taskB);
        Assert.All(results, r => Assert.True(r.IsT0));

        var savedJson = await innerFs.ReadAllTextAsync("appsettings.json");
        using var doc = System.Text.Json.JsonDocument.Parse(savedJson);
        var ignored = doc.RootElement.GetProperty("IgnoredUpdateOptions");
        Assert.True(ignored.GetProperty("UseCommunityList").GetBoolean());
        Assert.Equal("custom-ignores.json", ignored.GetProperty("FilePath").GetString());
    }

    private sealed class DelayedReadFileSystem(FakeFileSystem inner, int delayMs) : CheckModsExtended.Utils.IFileSystem
    {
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

        public System.Threading.Tasks.Task DeleteFileAsync(
            string path,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.DeleteFileAsync(path, cancellationToken);
        }

        public async System.Threading.Tasks.Task<string> ReadAllTextAsync(
            string path,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            var text = await inner.ReadAllTextAsync(path, cancellationToken);
            await System.Threading.Tasks.Task.Delay(delayMs, cancellationToken);
            return text;
        }

        public System.Threading.Tasks.Task WriteAllTextAsync(
            string path,
            string contents,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.WriteAllTextAsync(path, contents, cancellationToken);
        }

        public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
        {
            inner.MoveFile(sourceFileName, destFileName, overwrite);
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

    private sealed class FailingMoveFileSystem(FakeFileSystem inner) : CheckModsExtended.Utils.IFileSystem
    {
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

        public System.Threading.Tasks.Task DeleteFileAsync(
            string path,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.DeleteFileAsync(path, cancellationToken);
        }

        public System.Threading.Tasks.Task<string> ReadAllTextAsync(
            string path,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.ReadAllTextAsync(path, cancellationToken);
        }

        public System.Threading.Tasks.Task WriteAllTextAsync(
            string path,
            string contents,
            System.Threading.CancellationToken cancellationToken = default
        )
        {
            return inner.WriteAllTextAsync(path, contents, cancellationToken);
        }

        public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
        {
            throw new System.IO.IOException("Simulated disk error during move");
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
}
