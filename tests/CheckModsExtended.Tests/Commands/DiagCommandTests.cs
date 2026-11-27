using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Options;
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
        public string? LastDestinationPath { get; private set; }
        public string? ZipPathToReturn { get; set; } = "dummy.zip";

        public Task<string?> ExportLogsAsync(
            string? destinationPath = null,
            CancellationToken cancellationToken = default
        )
        {
            WasExportCalled = true;
            LastDestinationPath = destinationPath;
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

        public Task<string?> ExportLogsAsync(
            string? destinationPath = null,
            CancellationToken cancellationToken = default
        )
        {
            throw _exceptionToThrow;
        }
    }

    private static DiagnosticService CreateRealDiagnosticService(string appDataDir)
    {
        var logsDir = Path.Combine(appDataDir, "logs");
        Directory.CreateDirectory(logsDir);
        File.WriteAllText(Path.Combine(logsDir, "checkmod.log"), "diag-log-content");
        return new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = appDataDir }),
            Options.Create(new LoggingOptions()),
            new FileSystem()
        );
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
        Assert.Null(fakeService.LastDestinationPath);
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
    /// Verifies that when OutputPath is a directory, the exported archive is written into that directory.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenOutputPathIsDirectory_MovesZipFileToDirectory()
    {
        var tempAppDataDir = Path.Combine(Path.GetTempPath(), "diag_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempAppDataDir);

        try
        {
            var service = CreateRealDiagnosticService(tempAppDataDir);
            var command = new DiagCommand(service);
            var settings = new DiagCommand.Settings { OutputPath = tempDestDir };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

            Assert.Equal(ExitCodes.Success, result);
            var exportedFiles = Directory.GetFiles(tempDestDir, "*.zip");
            Assert.Single(exportedFiles);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempAppDataDir))
                {
                    Directory.Delete(tempAppDataDir, true);
                }
                if (Directory.Exists(tempDestDir))
                {
                    Directory.Delete(tempDestDir, true);
                }
            }
            catch (IOException) { }
        }
    }

    /// <summary>
    /// Verifies that when OutputPath is a .zip file path, the exported archive is written to that specific file path.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenOutputPathIsZipFile_MovesZipFileToCustomPath()
    {
        var tempAppDataDir = Path.Combine(Path.GetTempPath(), "diag_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempAppDataDir);
        var customZip = Path.Combine(tempDestDir, "custom_archive.zip");

        try
        {
            var service = CreateRealDiagnosticService(tempAppDataDir);
            var command = new DiagCommand(service);
            var settings = new DiagCommand.Settings { OutputPath = customZip };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

            Assert.Equal(ExitCodes.Success, result);
            Assert.True(File.Exists(customZip));
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempAppDataDir))
                {
                    Directory.Delete(tempAppDataDir, true);
                }
                if (Directory.Exists(tempDestDir))
                {
                    Directory.Delete(tempDestDir, true);
                }
            }
            catch (IOException) { }
        }
    }

    /// <summary>
    /// Verifies that ExecuteAsync rejects traversal or UNC OutputPath values before running diagnostics export.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenOutputPathContainsTraversalOrUnc_ReturnsErrorWithoutCallingExport()
    {
        var fakeService = new FakeDiagnosticService();
        var command = new DiagCommand(fakeService);
        var traversalSettings = new DiagCommand.Settings { OutputPath = "../outside/diag.zip" };
        var uncSettings = new DiagCommand.Settings { OutputPath = @"\\server\share\diag.zip" };

        var traversalResult = await command.ExecuteInternalAsync(null!, traversalSettings, CancellationToken.None);
        var uncResult = await command.ExecuteInternalAsync(null!, uncSettings, CancellationToken.None);

        Assert.Equal(ExitCodes.Error, traversalResult);
        Assert.Equal(ExitCodes.Error, uncResult);
        Assert.False(fakeService.WasExportCalled);
    }

    /// <summary>
    /// Verifies that ExecuteAsync escapes Spectre markup characters in diagnostic output paths.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenOutputPathContainsBrackets_EscapesMarkupAndSucceeds()
    {
        var tempAppDataDir = Path.Combine(Path.GetTempPath(), "diag_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_[test]_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempAppDataDir);

        try
        {
            var service = CreateRealDiagnosticService(tempAppDataDir);
            var command = new DiagCommand(service);
            var settings = new DiagCommand.Settings { OutputPath = tempDestDir };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

            Assert.Equal(ExitCodes.Success, result);
            Assert.Single(Directory.GetFiles(tempDestDir, "*.zip"));
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempAppDataDir))
                {
                    Directory.Delete(tempAppDataDir, true);
                }
                if (Directory.Exists(tempDestDir))
                {
                    Directory.Delete(tempDestDir, true);
                }
            }
            catch (IOException) { }
        }
    }

    /// <summary>
    /// Verifies that ExecuteAsync outputs structured JSON and CSV payloads for both success and error cases.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_with_json_and_csv_formats_outputs_structured_payloads()
    {
        var fakeService = new FakeDiagnosticService { ZipPathToReturn = "diag_export.zip" };
        var command = new DiagCommand(fakeService);
        var originalOut = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);

        try
        {
            var jsonExit = await command.ExecuteInternalAsync(
                null!,
                new DiagCommand.Settings { Format = "json" },
                CancellationToken.None
            );
            Assert.Equal(ExitCodes.Success, jsonExit);
            using var okDoc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
            Assert.True(okDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("diag_export.zip", okDoc.RootElement.GetProperty("archivePath").GetString());

            sw.GetStringBuilder().Clear();
            var csvExit = await command.ExecuteInternalAsync(
                null!,
                new DiagCommand.Settings { Format = "csv" },
                CancellationToken.None
            );
            Assert.Equal(ExitCodes.Success, csvExit);
            var okLines = sw.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("Success,ArchivePath,Message", okLines[0]);
            Assert.StartsWith("true,diag_export.zip,", okLines[1], StringComparison.OrdinalIgnoreCase);

            sw.GetStringBuilder().Clear();
            var invalidExit = await command.ExecuteInternalAsync(
                null!,
                new DiagCommand.Settings { OutputPath = "../bad.zip", Format = "json" },
                CancellationToken.None
            );
            Assert.Equal(ExitCodes.Error, invalidExit);
            using var errDoc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
            Assert.False(errDoc.RootElement.GetProperty("success").GetBoolean());
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task ExecuteAsync_WhenOutputPathHasSurroundingWhitespace_TrimsPathAndMovesZip()
    {
        var tempAppDataDir = Path.Combine(Path.GetTempPath(), "diag_trim_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_trim_dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempAppDataDir);
        var customZip = Path.Combine(tempDestDir, "trimmed_archive.zip");

        try
        {
            var fakeService = new FakeDiagnosticService { ZipPathToReturn = customZip };
            var fakeCommand = new DiagCommand(fakeService);
            var fakeResult = await fakeCommand.ExecuteInternalAsync(
                null!,
                new DiagCommand.Settings { OutputPath = $"  {customZip}  " },
                CancellationToken.None
            );
            Assert.Equal(ExitCodes.Success, fakeResult);
            Assert.Equal(customZip, fakeService.LastDestinationPath);

            var service = CreateRealDiagnosticService(tempAppDataDir);
            var command = new DiagCommand(service);
            var settings = new DiagCommand.Settings { OutputPath = $"  {customZip}  " };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

            Assert.Equal(ExitCodes.Success, result);
            Assert.True(File.Exists(customZip));
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempAppDataDir))
                {
                    Directory.Delete(tempAppDataDir, true);
                }
                if (Directory.Exists(tempDestDir))
                {
                    Directory.Delete(tempDestDir, true);
                }
            }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task ExecuteAsync_WhenMoveFails_DeletesOrphanedSourceZip()
    {
        var tempAppDataDir = Path.Combine(Path.GetTempPath(), "diag_orphan_src_" + Guid.NewGuid().ToString("N"));
        var tempDestDir = Path.Combine(Path.GetTempPath(), "diag_orphan_dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempAppDataDir);
        // Create a directory at the exact target file path so MoveFile fails with IOException/UnauthorizedAccessException
        var blockingTargetZipPath = Path.Combine(tempDestDir, "exported_diag.zip");
        Directory.CreateDirectory(blockingTargetZipPath);

        try
        {
            var beforeTempZips = Directory.GetFiles(Path.GetTempPath(), "cme-diag-*.zip");
            var service = CreateRealDiagnosticService(tempAppDataDir);
            var command = new DiagCommand(service);
            var settings = new DiagCommand.Settings { OutputPath = blockingTargetZipPath };

            var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);
            var afterTempZips = Directory.GetFiles(Path.GetTempPath(), "cme-diag-*.zip");

            Assert.Equal(ExitCodes.Error, result);
            Assert.Equal(beforeTempZips.Length, afterTempZips.Length);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempAppDataDir))
                {
                    Directory.Delete(tempAppDataDir, true);
                }
                if (Directory.Exists(tempDestDir))
                {
                    Directory.Delete(tempDestDir, true);
                }
            }
            catch (IOException) { }
        }
    }
}
