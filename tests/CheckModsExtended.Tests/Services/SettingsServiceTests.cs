using System;
using System.Text.Json;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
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

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(validJson);

        Assert.True(result.IsT0);
        Assert.NotNull(result.AsT0);

        string writtenContent = await _fileSystem.ReadAllTextAsync("appsettings.json");
        Assert.Equal(validJson, writtenContent);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_IfJsonIsInvalid()
    {
        string invalidJson = "{ invalid json";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(invalidJson);

        Assert.True(result.IsT1);
        Assert.IsType<ApiError>(result.AsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenPayloadExceedsMaxLength()
    {
        string largePayload = "{\"key\": \"" + new string('x', 70000) + "\"}";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(largePayload);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenJsonRootIsNotObject()
    {
        string arrayJson = "[1, 2, 3]";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(arrayJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenAppDataDirectoryContainsTraversal()
    {
        string traversalJson = "{\"AppPaths\": {\"AppDataDirectory\": \"../escape/path\"}}";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(traversalJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenAppDataDirectoryFailsGetSafePath()
    {
        string invalidPathJson = "{\"AppPaths\": {\"AppDataDirectory\": \"invalid\0path\"}}";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(invalidPathJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsSuccess_WhenAppDataDirectoryIsValid()
    {
        string validJson = "{\"AppPaths\": {\"AppDataDirectory\": \"C:\\\\Valid\\\\AppData\"}}";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(validJson);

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

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(traversalJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsApiError_WhenLogFilePathFailsGetSafePath()
    {
        string uncJson = "{\"LoggingOptions\": {\"LogFilePath\": \"\\\\\\\\remote\\\\share\\\\log.txt\"}}";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(uncJson);

        Assert.True(result.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));
    }

    [Fact]
    public async Task UpdateSettingsAsync_ReturnsSuccess_WhenLogFilePathIsValid()
    {
        string validJson = "{\"LoggingOptions\": {\"LogFilePath\": \"C:\\\\Valid\\\\log.txt\"}}";

        OneOf.OneOf<string, ApiError> result = await _settingsService.UpdateSettingsAsync(validJson);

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

    [Fact]
    public async Task UpdateIgnoredUpdateOptionsAsync_writes_canonical_pascal_case_and_purges_legacy_camel_case_keys()
    {
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            """
            {
              "ignoredUpdateOptions": {
                "filePath": "legacy-ignores.json",
                "useCommunityList": false,
                "remoteUrl": "https://example.com/community-ignores.json",
                "remoteTimeoutSeconds": 25
              }
            }
            """
        );

        var result = await _settingsService.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.UseCommunityList = true;
        });

        Assert.True(result.IsT0);

        var savedJson = await _fileSystem.ReadAllTextAsync("appsettings.json");
        using var doc = JsonDocument.Parse(savedJson);
        Assert.False(doc.RootElement.TryGetProperty("ignoredUpdateOptions", out _));
        var ignored = doc.RootElement.GetProperty("IgnoredUpdateOptions");
        Assert.Equal("legacy-ignores.json", ignored.GetProperty("FilePath").GetString());
        Assert.True(ignored.GetProperty("UseCommunityList").GetBoolean());
        Assert.Equal("https://example.com/community-ignores.json", ignored.GetProperty("RemoteUrl").GetString());
        Assert.Equal(25, ignored.GetProperty("RemoteTimeoutSeconds").GetInt32());
        Assert.False(ignored.TryGetProperty("filePath", out _));
        Assert.False(ignored.TryGetProperty("useCommunityList", out _));
        Assert.False(ignored.TryGetProperty("remoteUrl", out _));
        Assert.False(ignored.TryGetProperty("remoteTimeoutSeconds", out _));
    }

    [Fact]
    public async Task UpdateIgnoredUpdateOptionsAsync_overlays_legacy_and_duplicate_keys_without_throwing_preferring_exact_pascal_case()
    {
        // 1. CamelCase before PascalCase + duplicate exact keys in IgnoredUpdateOptions and sibling section
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            """
            {
              "ForgeApiOptions": {
                "BaseUrl": "https://old.example/api/",
                "BaseUrl": "https://sp-mod.com/api/v0/"
              },
              "IgnoredUpdateOptions": {
                "useCommunityList": false,
                "UseCommunityList": false,
                "UseCommunityList": true,
                "remoteUrl": "https://old.example/ignores.json",
                "RemoteUrl": "https://new.example/ignores.json",
                "remoteTimeoutSeconds": 5
              }
            }
            """
        );

        var result1 = await _settingsService.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.RemoteTimeoutSeconds = 30;
        });

        Assert.True(result1.IsT0);

        var savedJson1 = await _fileSystem.ReadAllTextAsync("appsettings.json");
        using (var doc1 = JsonDocument.Parse(savedJson1))
        {
            var ignored1 = doc1.RootElement.GetProperty("IgnoredUpdateOptions");
            Assert.True(ignored1.GetProperty("UseCommunityList").GetBoolean());
            Assert.Equal("https://new.example/ignores.json", ignored1.GetProperty("RemoteUrl").GetString());
            Assert.Equal(30, ignored1.GetProperty("RemoteTimeoutSeconds").GetInt32());
            Assert.False(ignored1.TryGetProperty("useCommunityList", out _));
            Assert.False(ignored1.TryGetProperty("remoteUrl", out _));
            Assert.False(ignored1.TryGetProperty("remoteTimeoutSeconds", out _));
            Assert.Equal(
                "https://sp-mod.com/api/v0/",
                doc1.RootElement.GetProperty("ForgeApiOptions").GetProperty("BaseUrl").GetString()
            );
        }

        // 2. PascalCase before camelCase + non-Ordinal section appearing AFTER exact PascalCase section
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            """
            {
              "IgnoredUpdateOptions": {
                "UseCommunityList": true,
                "useCommunityList": false,
                "RemoteUrl": "https://canonical.example/ignores.json",
                "remoteUrl": "https://legacy.example/ignores.json"
              },
              "ignoredUpdateOptions": {
                "UseCommunityList": false,
                "filePath": "from-legacy-section.json"
              }
            }
            """
        );

        var result2 = await _settingsService.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.RemoteTimeoutSeconds = 15;
        });

        Assert.True(result2.IsT0);

        var savedJson2 = await _fileSystem.ReadAllTextAsync("appsettings.json");
        using (var doc2 = JsonDocument.Parse(savedJson2))
        {
            Assert.False(doc2.RootElement.TryGetProperty("ignoredUpdateOptions", out _));
            var ignored2 = doc2.RootElement.GetProperty("IgnoredUpdateOptions");
            Assert.Equal("from-legacy-section.json", ignored2.GetProperty("FilePath").GetString());
            Assert.True(ignored2.GetProperty("UseCommunityList").GetBoolean());
            Assert.Equal("https://canonical.example/ignores.json", ignored2.GetProperty("RemoteUrl").GetString());
            Assert.Equal(15, ignored2.GetProperty("RemoteTimeoutSeconds").GetInt32());
            Assert.False(ignored2.TryGetProperty("useCommunityList", out _));
            Assert.False(ignored2.TryGetProperty("remoteUrl", out _));
        }

        // 3. Explicit PascalCase null resets legacy camelCase true
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            """
            {
              "IgnoredUpdateOptions": {
                "useCommunityList": true,
                "UseCommunityList": null
              }
            }
            """
        );

        var result3 = await _settingsService.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.RemoteTimeoutSeconds = 20;
        });

        Assert.True(result3.IsT0);

        var savedJson3 = await _fileSystem.ReadAllTextAsync("appsettings.json");
        using (var doc3 = JsonDocument.Parse(savedJson3))
        {
            var ignored3 = doc3.RootElement.GetProperty("IgnoredUpdateOptions");
            Assert.Equal(JsonValueKind.Null, ignored3.GetProperty("UseCommunityList").ValueKind);
            Assert.Equal(20, ignored3.GetProperty("RemoteTimeoutSeconds").GetInt32());
        }
    }

    [Fact]
    public async Task UpdateIgnoredUpdateOptionsAsync_preserves_valid_siblings_when_file_path_or_timeout_is_null()
    {
        _fileSystem.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            """
            {
              "IgnoredUpdateOptions": {
                "FilePath": null,
                "RemoteUrl": "https://custom.example/ignores.json",
                "RemoteTimeoutSeconds": null
              }
            }
            """
        );

        var result = await _settingsService.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.UseCommunityList = true;
        });

        Assert.True(result.IsT0);

        var savedJson = await _fileSystem.ReadAllTextAsync("appsettings.json");
        using var doc = JsonDocument.Parse(savedJson);
        var ignored = doc.RootElement.GetProperty("IgnoredUpdateOptions");
        Assert.Equal("ignored-updates.json", ignored.GetProperty("FilePath").GetString());
        Assert.True(ignored.GetProperty("UseCommunityList").GetBoolean());
        Assert.Equal("https://custom.example/ignores.json", ignored.GetProperty("RemoteUrl").GetString());
        Assert.Equal(10, ignored.GetProperty("RemoteTimeoutSeconds").GetInt32());
    }

    [Fact]
    public async Task UpdateSettingsAsync_rejects_cleartext_non_loopback_urls_while_allowing_https_and_loopback_http()
    {
        var nonLoopbackForge = """{"ForgeApiOptions": {"BaseUrl": "http://evil.example.com/api/v0/"}}""";
        Assert.True((await _settingsService.UpdateSettingsAsync(nonLoopbackForge)).IsT1);

        var flatNonLoopbackForge = """{"ForgeApiOptions:BaseUrl": "http://192.168.1.10/api/v0/"}""";
        Assert.True((await _settingsService.UpdateSettingsAsync(flatNonLoopbackForge)).IsT1);

        var nonLoopbackRemote = """{"IgnoredUpdateOptions": {"RemoteUrl": "http://evil.example.com/ignores.json"}}""";
        Assert.True((await _settingsService.UpdateSettingsAsync(nonLoopbackRemote)).IsT1);

        var fileSchemeRemote = """{"IgnoredUpdateOptions:RemoteUrl": "file:///C:/Temp/ignores.json"}""";
        Assert.True((await _settingsService.UpdateSettingsAsync(fileSchemeRemote)).IsT1);

        var updateActionBadUrl = await _settingsService.UpdateIgnoredUpdateOptionsAsync(o =>
        {
            o.RemoteUrl = "http://evil.example.com/ignores.json";
        });
        Assert.True(updateActionBadUrl.IsT1);
        Assert.False(_fileSystem.FileExists("appsettings.json"));

        var loopbackAndHttps = """
            {
              "ForgeApiOptions": { "BaseUrl": "http://127.0.0.1:18080/api/v0/" },
              "IgnoredUpdateOptions": { "RemoteUrl": "https://example.com/ignores.json" }
            }
            """;
        Assert.True((await _settingsService.UpdateSettingsAsync(loopbackAndHttps)).IsT0);

        var emptyRemote = """{"IgnoredUpdateOptions": {"RemoteUrl": ""}}""";
        Assert.True((await _settingsService.UpdateSettingsAsync(emptyRemote)).IsT0);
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
