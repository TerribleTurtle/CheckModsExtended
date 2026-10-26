using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended;
using CheckModsExtended.Commands;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console.Cli;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="DiagCommand"/>.
/// </summary>
[Collection("Sequential")]
public class DiagCommandTests
{
    private sealed class FakeDiagnosticService : IDiagnosticService
    {
        public bool WasExportCalled { get; private set; }
        public string? ZipPathToReturn { get; set; } = "dummy.zip";

        public Task<string?> ExportLogsAsync(CancellationToken cancellationToken = default)
        {
            WasExportCalled = true;
            return Task.FromResult(ZipPathToReturn);
        }
    }

    private sealed class FailingDiagnosticService : IDiagnosticService
    {
        private readonly System.Exception _exceptionToThrow;

        public FailingDiagnosticService(System.Exception exceptionToThrow)
        {
            _exceptionToThrow = exceptionToThrow;
        }

        public Task<string?> ExportLogsAsync(CancellationToken cancellationToken = default)
        {
            throw _exceptionToThrow;
        }
    }

    /// <summary>
    /// Verifies that ExecuteAsync calls ExportLogsAsync and returns 0 on success.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_CallsExportLogsAsync()
    {
        // Arrange
        var fakeService = new FakeDiagnosticService();
        var command = new DiagCommand(fakeService);
        var settings = new DiagCommand.Settings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.Success, result);
        Assert.True(fakeService.WasExportCalled);
    }

    /// <summary>
    /// Verifies that ExecuteAsync returns ExitCodes.Error when export throws an IOException.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenExportThrowsIOException_ReturnsExitCodeError()
    {
        // Arrange
        var fakeService = new FailingDiagnosticService(new IOException("Disk full"));
        var command = new DiagCommand(fakeService);
        var settings = new DiagCommand.Settings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.Error, result);
    }

    /// <summary>
    /// Verifies that ExecuteAsync returns ExitCodes.Error when export throws an UnauthorizedAccessException.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenExportThrowsUnauthorizedAccessException_ReturnsExitCodeError()
    {
        // Arrange
        var fakeService = new FailingDiagnosticService(new System.UnauthorizedAccessException("Permission denied"));
        var command = new DiagCommand(fakeService);
        var settings = new DiagCommand.Settings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.Error, result);
    }

    /// <summary>
    /// Verifies that when OutputPath is a directory, the exported archive is moved into that directory.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenOutputPathIsDirectory_MovesZipFileToDirectory()
    {
        var tempSourceDir = Path.Combine(Path.GetTempPath(), "diag_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempSourceDir);
        var sourceZip = Path.Combine(tempSourceDir, "exported_diag.zip");
        await File.WriteAllTextAsync(sourceZip, "zip-content");

        try
        {
            var fakeService = new FakeDiagnosticService { ZipPathToReturn = sourceZip };
            var command = new DiagCommand(fakeService);
            var settings = new DiagCommand.Settings { OutputPath = tempDestDir };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

            Assert.Equal(ExitCodes.Success, result);
            var expectedFile = Path.Combine(tempDestDir, "exported_diag.zip");
            Assert.True(File.Exists(expectedFile));
            Assert.False(File.Exists(sourceZip));
        }
        finally
        {
            if (Directory.Exists(tempSourceDir))
            {
                Directory.Delete(tempSourceDir, true);
            }
            if (Directory.Exists(tempDestDir))
            {
                Directory.Delete(tempDestDir, true);
            }
        }
    }

    /// <summary>
    /// Verifies that when OutputPath is a .zip file path, the exported archive is moved to that specific file path.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenOutputPathIsZipFile_MovesZipFileToCustomPath()
    {
        var tempSourceDir = Path.Combine(Path.GetTempPath(), "diag_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempSourceDir);
        var sourceZip = Path.Combine(tempSourceDir, "exported_diag.zip");
        await File.WriteAllTextAsync(sourceZip, "zip-content");
        var customZip = Path.Combine(tempDestDir, "custom_archive.zip");

        try
        {
            var fakeService = new FakeDiagnosticService { ZipPathToReturn = sourceZip };
            var command = new DiagCommand(fakeService);
            var settings = new DiagCommand.Settings { OutputPath = customZip };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

            Assert.Equal(ExitCodes.Success, result);
            Assert.True(File.Exists(customZip));
            Assert.False(File.Exists(sourceZip));
        }
        finally
        {
            if (Directory.Exists(tempSourceDir))
            {
                Directory.Delete(tempSourceDir, true);
            }
            if (Directory.Exists(tempDestDir))
            {
                Directory.Delete(tempDestDir, true);
            }
        }
    }
}
