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
public class DiagCommandTests
{
    private sealed class FakeDiagnosticService : IDiagnosticService
    {
        public bool WasExportCalled { get; private set; }

        public Task<string?> ExportLogsAsync(CancellationToken cancellationToken = default)
        {
            WasExportCalled = true;
            return Task.FromResult<string?>("dummy.zip");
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
        var settings = new GlobalSettings();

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
        var settings = new GlobalSettings();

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
        var settings = new GlobalSettings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(ExitCodes.Error, result);
    }
}
