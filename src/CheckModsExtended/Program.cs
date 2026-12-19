using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Extensions;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended;

/// <summary>
/// Exit codes for the application.
/// </summary>
public static class ExitCodes
{
    /// <summary>
    /// Command completed successfully.
    /// </summary>
    public const int Success = 0;

    /// <summary>
    /// The specified SPT installation directory was invalid or not found.
    /// </summary>
    public const int InvalidPath = 1;

    /// <summary>
    /// A fatal error or unhandled exception occurred.
    /// </summary>
    public const int Error = 2;

    /// <summary>
    /// User requested to exit at the end-of-run prompt.
    /// </summary>
    public const int ExitRequested = 3;

    /// <summary>
    /// One or more mods are incompatible or have dependency conflicts.
    /// </summary>
    public const int IncompatibleMods = 4;

    /// <summary>
    /// Updates are available for one or more mods.
    /// </summary>
    public const int UpdatesAvailable = 5;

    /// <summary>
    /// Internal exit code requesting launch of the Web GUI.
    /// </summary>
    public const int LaunchWebGui = 42;
}

/// <summary>
/// Main entry point for the CheckModsExtended application.
/// </summary>
public sealed class Program
{
    private static CancellationTokenSource? _cts;
    private static bool _wasCancelled;
    private static bool _isStructuredOutput;

    /// <summary>
    /// Sets up dependency injection, determines the execution mode (CLI or Web GUI),
    /// runs the application, and handles any unhandled exceptions globally.
    /// </summary>
    /// <param name="args">
    /// Command line arguments passed to the application.
    ///
    /// Global Options:
    ///   -v, --verbose           Enables verbose logging output.
    ///   -d, --debug             Enables debug logging output, including full stack traces.
    ///   -y, --no-prompt         Runs in headless mode, skipping interactive prompts and inferring defaults.
    ///   -f, --format &lt;TYPE&gt;     Sets the output format (table, json, csv). Defaults to table.
    ///
    /// Execution Modes:
    ///   gui [SptPath] [options] Launches the local web UI dashboard (--host, --port, --no-browser).
    ///   cli [args]              Explicitly runs the application in CLI mode.
    ///
    /// Commands:
    ///   [SptPath]               (Default Command) Checks for mod updates in the specified SPT path (or current directory).
    ///   list [SptPath]          Lists locally installed mods without checking for updates.
    ///   update [SptPath]        Downloads and installs safe mod updates.
    ///   rollback [SptPath]      Restores previously backed up mod versions (or creates backups with --create).
    ///   license                 Displays the application license.
    ///   clean                   Clears the application data directory (configuration overrides, ignored updates, confirmed matches, scan cache, logs).
    ///   diag                    Zips and exports the application's log files for easy sharing (-o|--output).
    ///   ignore                  Manages the ignored updates list (subcommands: list, add, remove).
    /// </param>
    /// <returns>An exit code representing the execution result (<see cref="ExitCodes"/>).</returns>
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.CheckModsCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.CheckModsCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.GlobalSettings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.ListCommandSettings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.ListModsCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.ListModsCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.UpdateModsCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.UpdateModsCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.RollbackModsCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.RollbackModsCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.LicenseCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.LicenseCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.CleanCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.DiagCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.DiagCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.IgnoreListCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.IgnoreListCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.IgnoreAddCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.IgnoreAddCommand.Settings)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.IgnoreRemoveCommand)
    )]
    [System.Diagnostics.CodeAnalysis.DynamicDependency(
        System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All,
        typeof(Commands.IgnoreRemoveCommand.Settings)
    )]
    public static async Task<int> Main(string[] args)
    {
        int exitCode = ExitCodes.Success;

        var preParsedFormat = ResolveFormatFromArgs(args);
        _isStructuredOutput = CliOutputFormatter.IsStructured(preParsedFormat);
        _wasCancelled = false;
        _cts = new CancellationTokenSource();
        Console.CancelKeyPress += OnCancelKeyPress;

        WindowsConsoleHelper.TryEnableVirtualTerminalProcessing();

        if (!Console.IsOutputRedirected)
        {
            AnsiConsole.Profile.Capabilities.Ansi = true;
            AnsiConsole.Profile.Capabilities.ColorSystem = ColorSystem.Standard;
        }

        RuntimeConfig? runtimeConfig = null;
        string? finalLogPath = null;
        var isSubcommand = false;
        var runGui = false;

        try
        {
            runtimeConfig = new RuntimeConfig
            {
                IsVerbose = args.Contains("-v") || args.Contains("--verbose"),
                IsDebug = args.Contains("-d") || args.Contains("--debug"),
                Format = preParsedFormat,
                IsHeadless =
                    args.Contains("-y")
                    || args.Contains("--no-prompt")
                    || CliOutputFormatter.IsStructured(preParsedFormat),
            };
            var configArgs = SanitizeConfigurationArgs(args);
            var configuration = new ConfigurationBuilder()
                .AddJsonFile("appsettings.json", optional: true)
                .AddEnvironmentVariables()
                .AddCommandLine(configArgs)
                .Build();

            var loggingOptions =
                configuration.GetSection("LoggingOptions").Get<LoggingOptions>() ?? new LoggingOptions();
            var appPaths = configuration.GetSection("AppPaths").Get<AppPaths>() ?? new AppPaths();

            finalLogPath = CheckModsExtended.Extensions.LoggingServiceCollectionExtensions.ResolveLogFilePath(
                loggingOptions,
                appPaths
            );

            // Determine execution mode
            // In the Web build, default to GUI if no args are provided.
            runGui = args.Length == 0 || args[0].Equals("gui", StringComparison.OrdinalIgnoreCase);
            var cliArgs = args;

            if (args.Length > 0 && args[0].Equals("cli", StringComparison.OrdinalIgnoreCase))
            {
                runGui = false;
                cliArgs = args.Skip(1).ToArray();
            }

            isSubcommand = cliArgs.Any(a =>
                a.Equals("list", StringComparison.OrdinalIgnoreCase)
                || a.Equals("clean", StringComparison.OrdinalIgnoreCase)
                || a.Equals("diag", StringComparison.OrdinalIgnoreCase)
                || a.Equals("license", StringComparison.OrdinalIgnoreCase)
                || a.Equals("ignore", StringComparison.OrdinalIgnoreCase)
                || a.Equals("update", StringComparison.OrdinalIgnoreCase)
                || a.Equals("rollback", StringComparison.OrdinalIgnoreCase)
            );

            if (runGui)
            {
                var webArgs =
                    args.Length > 0 && args[0].Equals("gui", StringComparison.OrdinalIgnoreCase)
                        ? args.Skip(1).ToArray()
                        : args;
                if (
                    webArgs.Any(a =>
                        string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase)
                    )
                )
                {
                    PrintGuiHelp();
                    return ExitCodes.Success;
                }

                await WebManagerHost.RunAsync(webArgs, _cts.Token);
            }
            else
            {
                var services = new ServiceCollection();
                services.AddCheckModsExtendedServices(configuration, runtimeConfig);

                var registrar = new TypeRegistrar(services);
                var app = new CommandApp<CheckModsCommand>(registrar);
                app.WithDescription("Check installed SPT mods for updates against the Forge API.");

                app.Configure(config =>
                {
                    config.SetApplicationName("CheckModsExtended");
                    config.SetApplicationVersion(VersionInfo.SemVer);
                    config.SetInterceptor(new CheckModsInterceptor(runtimeConfig));

                    config.AddExample(["cli"]);
                    config.AddExample(["cli", @"C:\Games\SPT"]);
                    config.AddExample(["cli", "--fail-on", "incompatible"]);
                    config.AddExample(["cli", "--fail-on", "outdated", "-y"]);
                    config.AddExample(["cli", "-t", "server"]);
                    config.AddExample(["cli", "list", "-t", "server", "--sort", "name"]);
                    config.AddExample(["cli", "ignore", "list", "--source", "user"]);
                    config.AddExample(["cli", "update", @"C:\Games\SPT", "--all"]);
                    config.AddExample(["cli", "update", "--dry-run"]);
                    config.AddExample(["cli", "rollback", "--list"]);
                    config.AddExample(["cli", "rollback", "--create"]);
                    config.AddExample(["cli", "rollback", "-m", "1234"]);
                    config.AddExample(["cli", "diag"]);
                    config.AddExample(["cli", "diag", "-o", @"C:\Logs\diag.zip"]);

                    config
                        .AddCommand<ListModsCommand>("list")
                        .WithDescription("List locally installed mods without checking for updates.")
                        .WithExample(["cli", "list", "-t", "server", "--sort", "name"]);

                    config
                        .AddCommand<UpdateModsCommand>("update")
                        .WithDescription("Download and install safe mod updates.")
                        .WithExample(["cli", "update", @"C:\Games\SPT", "--all"])
                        .WithExample(["cli", "update", "--dry-run"]);

                    config
                        .AddCommand<RollbackModsCommand>("rollback")
                        .WithDescription("Restore previously backed-up mod versions or create new backups (--create).")
                        .WithExample(["cli", "rollback", "--list"])
                        .WithExample(["cli", "rollback", "--create"])
                        .WithExample(["cli", "rollback", "-m", "1234"]);

                    config.AddCommand<LicenseCommand>("license").WithDescription("Display the application license.");

                    config
                        .AddCommand<CleanCommand>("clean")
                        .WithDescription(
                            "Manage local app data (clears configuration overrides, ignored updates, confirmed matches, scan cache, and logs)."
                        );

                    config
                        .AddCommand<DiagCommand>("diag")
                        .WithDescription(
                            "Zip and export the application's log files from AppData for easy sharing (-o|--output <PATH>)."
                        )
                        .WithExample(["cli", "diag"])
                        .WithExample(["cli", "diag", "-o", @"C:\Logs\diag.zip"]);

                    config.AddBranch(
                        "ignore",
                        ignore =>
                        {
                            ignore.SetDescription("Manage the ignored updates list.");
                            ignore
                                .AddCommand<IgnoreListCommand>("list")
                                .WithDescription("List all ignored updates.")
                                .WithExample(["cli", "ignore", "list", "--source", "user"]);
                            ignore.AddCommand<IgnoreAddCommand>("add").WithDescription("Manually ignore an update.");
                            ignore
                                .AddCommand<IgnoreRemoveCommand>("remove")
                                .WithDescription("Remove an ignored update.");
                        }
                    );

                    config.SetExceptionHandler(
                        (ex, resolver) =>
                        {
                            var structured =
                                _isStructuredOutput
                                || CliOutputFormatter.IsStructured(runtimeConfig?.Format ?? preParsedFormat);
                            if (structured)
                            {
                                Console.Error.WriteLine(ex.Message);
                            }
                            else
                            {
                                AnsiConsole.WriteException(ex, ExceptionFormats.ShortenEverything);
                            }

                            return ExitCodes.Error;
                        }
                    );

                    config.PropagateExceptions(); // Let the try-catch block handle exceptions
                });

                exitCode = await app.RunAsync(cliArgs, _cts.Token);

                if (exitCode == ExitCodes.LaunchWebGui)
                {
                    AnsiConsole.MarkupLine("[grey]Switching to Web GUI mode...[/]");
                    var guiArgs = cliArgs.Append("--from-cli").ToArray();
                    await WebManagerHost.RunAsync(guiArgs, _cts.Token);
                    runGui = true;
                    exitCode = ExitCodes.Success;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Usually cancelled is a zero exit code
            exitCode = ExitCodes.Success;
        }
        catch (Exception ex)
        {
            var isStructured =
                _isStructuredOutput || CliOutputFormatter.IsStructured(runtimeConfig?.Format ?? preParsedFormat);
            if (isStructured)
            {
                WriteStructuredFatalError(ex, runtimeConfig?.IsDebug == true, finalLogPath, Console.Error);
            }
            else if (runtimeConfig?.IsDebug == true)
            {
                AnsiConsole.WriteException(ex, ExceptionFormats.ShortenPaths);
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]A fatal error occurred:[/] {ex.Message.EscapeMarkup()}");
                if (finalLogPath != null)
                {
                    AnsiConsole.MarkupLine(
                        $"[grey]Please check the log file for the full stack trace: {finalLogPath.EscapeMarkup()}[/]"
                    );
                }

                string reportUrl = CrashReportUrl.Build(ex, VersionInfo.SemVer);
                AnsiConsole.MarkupLine("[yellow]You can report this crash on GitHub:[/]");
                AnsiConsole.MarkupLine($"[link]{reportUrl.EscapeMarkup()}[/]");
            }
            exitCode = ExitCodes.Error;
        }
        finally
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
            _cts.Dispose();
            _cts = null;

            var resolvedFormat = runtimeConfig?.Format ?? preParsedFormat;
            var isTableOutput = string.Equals(resolvedFormat, "table", StringComparison.OrdinalIgnoreCase);

            if (isTableOutput)
            {
                AnsiConsole.WriteLine();

                AnsiConsole.MarkupLine(
                    $"[grey]CheckModsExtended v{VersionInfo.SemVer} (build {VersionInfo.GitHash})[/]"
                );
                if (finalLogPath != null)
                {
                    AnsiConsole.MarkupLine($"[grey]Log file: {finalLogPath.EscapeMarkup()}[/]");
                }
            }

            var isHeadless = DetermineIsHeadless(runtimeConfig, args);
            var isHelpOrVersion = args.Any(a =>
                string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)
                || string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase)
                || string.Equals(a, "--version", StringComparison.OrdinalIgnoreCase)
            );

            if (
                isTableOutput
                && !_wasCancelled
                && !isHeadless
                && !isSubcommand
                && !runGui
                && !isHelpOrVersion
                && exitCode != ExitCodes.ExitRequested
            )
            {
                while (Console.KeyAvailable)
                {
                    Console.ReadKey(intercept: true);
                }

                AnsiConsole.MarkupLine("[grey]Press any key to exit...[/]");
                Console.ReadKey();
            }
        }

        if (exitCode == ExitCodes.ExitRequested)
        {
            exitCode = ExitCodes.Success;
        }

        return exitCode;
    }

    private static void PrintGuiHelp()
    {
        AnsiConsole.MarkupLine("[yellow]DESCRIPTION:[/]");
        AnsiConsole.WriteLine("Launch the CheckModsExtended local Web Manager dashboard.");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[yellow]USAGE:[/]");
        AnsiConsole.WriteLine("    CheckModsExtended gui [SptPath] [options]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[yellow]ARGUMENTS:[/]");
        AnsiConsole.WriteLine(
            "    [SptPath]    The path to your SPT installation directory. Defaults to the current directory."
        );
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[yellow]OPTIONS:[/]");
        AnsiConsole.WriteLine("        --host <HOST>              Bind address (default: 127.0.0.1).");
        AnsiConsole.WriteLine(
            "        --allowed-hosts <HOSTS>    Comma-separated allowed Host headers for non-loopback binds."
        );
        AnsiConsole.WriteLine("    -p, --port <PORT>              Listen port (default: 37194-37204).");
        AnsiConsole.WriteLine("        --no-browser               Do not automatically open the Web UI in a browser.");
        AnsiConsole.WriteLine("    -t, --type <TYPE>              Initial component filter (all, server, client).");
        AnsiConsole.WriteLine("    -v, --verbose                  Enable verbose logging output.");
        AnsiConsole.WriteLine("    -d, --debug                    Enable debug logging output.");
        AnsiConsole.WriteLine("    -h, --help                     Prints help information.");
    }

    private static void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        _wasCancelled = true;
        _cts?.Cancel();
        WriteCancellationMessage(_isStructuredOutput, Console.Error);
    }

    internal static void WriteCancellationMessage(bool isStructured, System.IO.TextWriter errorWriter)
    {
        if (isStructured)
        {
            errorWriter.WriteLine("Cancellation requested. Shutting down gracefully...");
        }
        else
        {
            AnsiConsole.MarkupLine("[yellow]Cancellation requested. Shutting down gracefully...[/]");
        }
    }

    internal static void WriteStructuredFatalError(
        Exception ex,
        bool isDebug,
        string? finalLogPath,
        System.IO.TextWriter errorWriter
    )
    {
        if (isDebug)
        {
            errorWriter.WriteLine(ex.ToString());
            return;
        }

        errorWriter.WriteLine($"A fatal error occurred: {ex.Message}");
        if (!string.IsNullOrWhiteSpace(finalLogPath))
        {
            errorWriter.WriteLine($"Please check the log file for the full stack trace: {finalLogPath}");
        }
    }

    internal static string ResolveFormatFromArgs(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (
                string.Equals(arg, "-f", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "--format", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return args[i + 1].Trim();
                }
            }
            else if (arg.StartsWith("--format=", StringComparison.OrdinalIgnoreCase))
            {
                var value = arg["--format=".Length..].Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            else if (arg.StartsWith("-f=", StringComparison.OrdinalIgnoreCase))
            {
                var value = arg["-f=".Length..].Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return "table";
    }

    /// <summary>
    /// Determines whether headless execution should be used.
    /// </summary>
    /// <param name="runtimeConfig">The runtime configuration.</param>
    /// <param name="args">The command line arguments.</param>
    /// <returns><c>true</c> if headless mode should be used; otherwise, <c>false</c>.</returns>
    internal static bool DetermineIsHeadless(RuntimeConfig? runtimeConfig, string[] args)
    {
        var resolvedFormat =
            runtimeConfig is not null
            && !string.IsNullOrWhiteSpace(runtimeConfig.Format)
            && !string.Equals(runtimeConfig.Format, "table", StringComparison.OrdinalIgnoreCase)
                ? runtimeConfig.Format
                : ResolveFormatFromArgs(args);

        return (runtimeConfig?.IsHeadless == true)
            || CliOutputFormatter.IsStructured(resolvedFormat)
            || Console.IsInputRedirected
            || Console.IsOutputRedirected
            || args.Contains("--no-prompt")
            || args.Contains("-y");
    }

    internal static string[] SanitizeConfigurationArgs(string[] args)
    {
        return args.Where(a => !(a.StartsWith('-') && !a.StartsWith("--") && a.Contains('='))).ToArray();
    }
}
