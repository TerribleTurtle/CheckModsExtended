using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console.Cli;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="CleanCommand"/>.
/// </summary>
[Collection("Sequential")]
public class CleanCommandTests
{
    private sealed class FakeMaintenanceService : IMaintenanceService
    {
        public bool WasCleanCalled { get; private set; }

        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            WasCleanCalled = true;
            return Task.FromResult(true);
        }
    }

    private sealed class NonExistentMaintenanceService : IMaintenanceService
    {
        public bool WasCleanCalled { get; private set; }

        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            WasCleanCalled = true;
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// Verifies that ExecuteAsync calls CleanAppDataAsync and returns 0 when app data is cleared.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_CallsCleanAppDataAsync()
    {
        // Arrange
        var fakeService = new FakeMaintenanceService();
        var command = new CleanCommand(fakeService);
        var settings = new GlobalSettings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(0, result);
        Assert.True(fakeService.WasCleanCalled);
    }

    /// <summary>
    /// Verifies that ExecuteAsync handles when the app data directory does not exist (cleaned == false) and returns 0.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenDirectoryDoesNotExist_ReturnsSuccess()
    {
        // Arrange
        var fakeService = new NonExistentMaintenanceService();
        var command = new CleanCommand(fakeService);
        var settings = new GlobalSettings();

        // Act
        var result = await command.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.Equal(0, result);
        Assert.True(fakeService.WasCleanCalled);
    }
}
