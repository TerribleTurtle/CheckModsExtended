using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended;
using CheckModsExtended.Commands;
using Spectre.Console.Cli;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="LicenseCommand"/>.
/// </summary>
[Collection("Sequential")]
public class LicenseCommandTests
{
    /// <summary>
    /// Verifies that ExecuteAsync returns success or error without throwing exceptions.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ReturnsSuccess_Or_Error_DependingOnResource()
    {
        // Arrange
        var command = new LicenseCommand();
        var settings = new LicenseCommand.Settings();

        // Act
        var result = await LicenseCommand.ExecuteInternalAsync(null!, settings, CancellationToken.None);

        // Assert
        Assert.True(result == ExitCodes.Success || result == ExitCodes.Error);
    }

    /// <summary>
    /// Verifies that ExecuteAsync returns ExitCodes.Error when the license resource is not found in the assembly.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhenResourceNotFound_ReturnsExitCodeError()
    {
        // Arrange
        var settings = new LicenseCommand.Settings();
        var emptyAssembly = typeof(object).Assembly;

        // Act
        var result = await LicenseCommand.ExecuteInternalAsync(null!, settings, CancellationToken.None, emptyAssembly);

        // Assert
        Assert.Equal(ExitCodes.Error, result);
    }
}
