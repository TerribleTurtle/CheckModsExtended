using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Utils;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to display the LICENSE file.
/// </summary>
public sealed class LicenseCommand : AsyncCommand<LicenseCommand.Settings>
{
    private readonly RuntimeConfig? _runtimeConfig;

    /// <summary>
    /// Initializes a new instance of the <see cref="LicenseCommand"/> class.
    /// </summary>
    public LicenseCommand(RuntimeConfig? runtimeConfig = null)
    {
        _runtimeConfig = runtimeConfig;
    }

    /// <summary>
    /// Settings for the license command.
    /// </summary>
    public sealed class Settings : GlobalSettings { }

    /// <summary>
    /// Executes the license command asynchronously.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The command settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous execution operation. The task result contains the exit code.</returns>
    public override Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        return ExecuteInternalAsync(context, settings, cancellationToken, null, _runtimeConfig?.Format);
    }

    /// <summary>
    /// Internal execution logic for the license command.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The command settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="assembly">Optional assembly containing the embedded license resource.</param>
    /// <param name="formatOverride">Optional output format override from runtime configuration.</param>
    /// <returns>A task that represents the asynchronous execution operation. The task result contains the exit code.</returns>
    internal static Task<int> ExecuteInternalAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken,
        Assembly? assembly = null,
        string? formatOverride = null
    )
    {
        assembly ??= Assembly.GetExecutingAssembly();
        var runtimeOverride = string.IsNullOrWhiteSpace(formatOverride)
            ? null
            : new RuntimeConfig { Format = formatOverride };
        var format = CliOutputFormatter.ResolveFormat(runtimeOverride, settings);
        var resourceName = "CheckModsExtended.LICENSE";

        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            RenderResult(new LicenseCommandResult(false, null, "LICENSE file not found in assembly."), format);
            return Task.FromResult(ExitCodes.Error);
        }

        using StreamReader reader = new StreamReader(stream);
        var licenseText = reader.ReadToEnd();
        RenderResult(new LicenseCommandResult(true, licenseText), format);

        return Task.FromResult(ExitCodes.Success);
    }

    private static void RenderResult(LicenseCommandResult result, string format)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                result,
                CheckModsExtendedJsonSerializerContext.Default.LicenseCommandResult
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        if (CliOutputFormatter.IsCsv(format))
        {
            CliOutputFormatter.WriteLineRaw("Success,LicenseText,ErrorMessage");
            CliOutputFormatter.WriteLineRaw(
                $"{result.Success.ToString().ToLowerInvariant()},{CliOutputFormatter.EscapeCsv(result.LicenseText)},{CliOutputFormatter.EscapeCsv(result.ErrorMessage)}"
            );
            return;
        }

        if (!result.Success)
        {
            AnsiConsole.MarkupLine($"[red]Error: {result.ErrorMessage?.EscapeMarkup()}[/]");
            return;
        }

        AnsiConsole.WriteLine(result.LicenseText ?? string.Empty);
    }
}
