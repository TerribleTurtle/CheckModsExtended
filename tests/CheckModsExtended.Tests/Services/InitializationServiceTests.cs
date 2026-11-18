using System;
using System.IO;
using System.Threading.Tasks;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class InitializationServiceTests
{
    private readonly FakeModCheckReporter _reporter = new();
    private readonly FakeLogger<InitializationService> _logger = new();
    private readonly FakeFileSystem _fileSystem = new();
    private readonly InitializationService _sut;

    public InitializationServiceTests()
    {
        _sut = new InitializationService(
            _reporter,
            _logger,
            Microsoft.Extensions.Options.Options.Create(new CheckModsExtended.Configuration.AppPaths()),
            _fileSystem
        );
    }

    [Fact]
    public async Task Remove_legacy_api_key_file_does_not_throw_if_file_missing()
    {
        // Act
        await _sut.RemoveLegacyApiKeyFileAsync();

        // Assert
        Assert.Empty(_logger.LoggedMessages);
    }

    [Fact]
    public async Task Remove_legacy_api_key_file_honors_cancellation_token()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _sut.RemoveLegacyApiKeyFileAsync(cts.Token));
    }

    [Fact]
    public async Task Remove_legacy_api_key_file_deletes_file_if_present()
    {
        // Arrange
        var appData = Path.GetFullPath("AppDataTest");
        _fileSystem.CreateDirectory(appData);
        var apiKeyFile = Path.Combine(appData, "apikey.txt");
        _fileSystem.Files[apiKeyFile] = [];

        var sut = new InitializationService(
            _reporter,
            _logger,
            Microsoft.Extensions.Options.Options.Create(
                new CheckModsExtended.Configuration.AppPaths { AppDataDirectory = appData }
            ),
            _fileSystem
        );

        // Act
        await sut.RemoveLegacyApiKeyFileAsync();

        // Assert
        Assert.False(_fileSystem.FileExists(apiKeyFile));
    }

    [Fact]
    public void Get_validated_spt_path_returns_current_directory_if_no_args()
    {
        // Arrange
        _fileSystem.CreateDirectory(_fileSystem.GetCurrentDirectory());

        // Act
        var result = _sut.GetValidatedSptPath([]);

        // Assert
        Assert.Equal(_fileSystem.GetCurrentDirectory(), result);
    }

    [Fact]
    public void Get_validated_spt_path_returns_null_if_path_invalid()
    {
        // Act
        // Invalid path chars usually make GetFullPath throw or SecurityHelper return null.
        // Or we just pass an empty string, or string with null char.
        var result = _sut.GetValidatedSptPath([""]);

        // Assert
        Assert.Null(result);
        Assert.Contains("Error: Invalid path provided.", _reporter.Errors);
    }

    [Fact]
    public void Get_validated_spt_path_returns_null_if_directory_does_not_exist()
    {
        // Arrange
        var nonExistentPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

        // Act
        var result = _sut.GetValidatedSptPath([nonExistentPath]);

        // Assert
        Assert.Null(result);
        Assert.Contains(_reporter.Errors, e => e.StartsWith("DirectoryDoesNotExist:"));
    }

    [Fact]
    public void Get_validated_spt_path_returns_path_if_directory_exists()
    {
        // Arrange
        var tempDirectory = Path.GetFullPath("InitTests");
        _fileSystem.CreateDirectory(tempDirectory);

        // Act
        var result = _sut.GetValidatedSptPath([tempDirectory]);

        // Assert
        Assert.Equal(Path.GetFullPath(tempDirectory), result);
    }

    [Fact]
    public void Resolve_spt_path_resolves_nested_directory_without_reporting_to_console()
    {
        // Arrange
        var baseDirectory = Path.GetFullPath("SplitSptRoot");
        var nestedDirectory = Path.Combine(baseDirectory, "SPT");
        _fileSystem.CreateDirectory(baseDirectory);
        _fileSystem.CreateDirectory(nestedDirectory);
        _fileSystem.Files[Path.Combine(nestedDirectory, "SPT.Server.exe")] = [];

        // Act
        var result = _sut.ResolveSptPath([baseDirectory]);

        // Assert
        Assert.Equal(nestedDirectory, result);
        Assert.Empty(_reporter.Headings);
        Assert.Empty(_reporter.Warnings);
        Assert.Empty(_reporter.Errors);
    }

    [Fact]
    public void Resolve_spt_path_resolves_nested_directory_with_linux_server_binary()
    {
        // Arrange
        var baseDirectory = Path.GetFullPath("SplitLinuxSptRoot");
        var nestedDirectory = Path.Combine(baseDirectory, "SPT_Runtime");
        _fileSystem.CreateDirectory(baseDirectory);
        _fileSystem.CreateDirectory(nestedDirectory);
        _fileSystem.Files[Path.Combine(nestedDirectory, "SPT.Server.Linux")] = [];

        // Act
        var result = _sut.ResolveSptPath([baseDirectory]);

        // Assert
        Assert.Equal(nestedDirectory, result);
    }

    [Fact]
    public void Get_validated_spt_path_trims_trailing_directory_separator()
    {
        var baseDirectory = Path.Combine(Path.GetTempPath(), "TrailingSlashSpt_" + Guid.NewGuid().ToString("N"));
        _fileSystem.CreateDirectory(baseDirectory);
        _fileSystem.Files[Path.Combine(baseDirectory, "SPT.Server.exe")] = [];

        var result = _sut.GetValidatedSptPath([baseDirectory + Path.DirectorySeparatorChar]);

        Assert.Equal(baseDirectory, result);
    }
}
