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

    [Fact]
    public async Task ExecuteAsync_with_json_and_csv_formats_outputs_structured_payloads()
    {
        var command = new LicenseCommand();
        var originalOut = System.Console.Out;
        var sw = new System.IO.StringWriter();
        System.Console.SetOut(sw);

        try
        {
            var jsonExit = await LicenseCommand.ExecuteInternalAsync(
                null!,
                new LicenseCommand.Settings { Format = "json" },
                CancellationToken.None,
                typeof(object).Assembly
            );
            Assert.Equal(ExitCodes.Error, jsonExit);

            using var errDoc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
            Assert.False(errDoc.RootElement.GetProperty("success").GetBoolean());

            sw.GetStringBuilder().Clear();
            var okJsonExit = await command.ExecuteAsync(
                null!,
                new LicenseCommand.Settings { Format = "json" },
                CancellationToken.None
            );
            if (okJsonExit == ExitCodes.Success)
            {
                using var okDoc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
                Assert.True(okDoc.RootElement.GetProperty("success").GetBoolean());
                Assert.False(string.IsNullOrWhiteSpace(okDoc.RootElement.GetProperty("licenseText").GetString()));
            }

            sw.GetStringBuilder().Clear();
            var csvExit = await LicenseCommand.ExecuteInternalAsync(
                null!,
                new LicenseCommand.Settings { Format = "csv" },
                CancellationToken.None,
                typeof(object).Assembly
            );
            Assert.Equal(ExitCodes.Error, csvExit);
            var lines = sw.ToString().Split(["\r\n", "\n"], System.StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("Success,LicenseText,ErrorMessage", lines[0]);
            Assert.StartsWith("false,", lines[1], System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            System.Console.SetOut(originalOut);
        }
    }
}
