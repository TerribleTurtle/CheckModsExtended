using System.IO;
using CheckModsExtended.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;

namespace CheckModsExtended.Extensions;

/// <summary>
/// Extension methods for configuring Serilog file logging and resolving log file paths.
/// </summary>
public static class LoggingServiceCollectionExtensions
{
    /// <summary>
    /// Resolves the effective log file path from <see cref="LoggingOptions"/> and <see cref="AppPaths"/>.
    /// Fully qualified paths are preserved (appending <c>checkmod.log</c> when ending in a directory separator);
    /// relative and drive-relative paths are resolved under <c>&lt;AppDataDirectory&gt;/logs</c>.
    /// </summary>
    /// <param name="loggingOptions">The logging configuration options.</param>
    /// <param name="appPaths">The application data path options.</param>
    /// <returns>The resolved log file path.</returns>
    public static string ResolveLogFilePath(LoggingOptions loggingOptions, AppPaths appPaths)
    {
        return ResolveLogFileCore(loggingOptions, appPaths).ResolvedPath;
    }

    internal static (string ResolvedPath, bool IsCustomFullyQualified) ResolveLogFileCore(
        LoggingOptions loggingOptions,
        AppPaths appPaths
    )
    {
        var rawLogPath = string.IsNullOrWhiteSpace(loggingOptions.LogFilePath)
            ? "checkmod.log"
            : loggingOptions.LogFilePath.Trim();

        var normalized = rawLogPath
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);

        if (Path.IsPathFullyQualified(normalized))
        {
            if (Path.EndsInDirectorySeparator(normalized) || string.IsNullOrWhiteSpace(Path.GetFileName(normalized)))
            {
                return (Path.Combine(normalized, "checkmod.log"), true);
            }

            return (normalized, true);
        }

        var pathRoot = Path.GetPathRoot(normalized);
        if (!string.IsNullOrEmpty(pathRoot))
        {
            normalized = normalized.Substring(pathRoot.Length);
        }

        if (string.IsNullOrWhiteSpace(normalized))
        {
            normalized = "checkmod.log";
        }
        else if (Path.EndsInDirectorySeparator(normalized))
        {
            normalized = Path.Combine(normalized, "checkmod.log");
        }

        return (Path.Combine(appPaths.AppDataDirectory, "logs", normalized), false);
    }

    /// <summary>
    /// Registers infrastructure logging providers and optional Serilog file logging into the service collection.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="runtimeConfig">The active runtime configuration flags.</param>
    /// <returns>The updated <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddInfrastructureLogging(
        this IServiceCollection services,
        IConfiguration configuration,
        RuntimeConfig runtimeConfig
    )
    {
        services.AddLogging(builder =>
        {
            // Suppress verbose HttpClient logging and Polly execution attempt logs.
            builder.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
            builder.AddFilter("Polly", LogLevel.None);

            var loggingOptions =
                configuration.GetSection("LoggingOptions").Get<LoggingOptions>() ?? new LoggingOptions();

            var appPaths = configuration.GetSection("AppPaths").Get<AppPaths>() ?? new AppPaths();

            if (runtimeConfig.IsVerbose)
            {
                loggingOptions.MinimumLogLevel = LogLevel.Debug;
            }

            if (loggingOptions.EnableFileLogging)
            {
                var logPath = ResolveLogFilePath(loggingOptions, appPaths);
                LogEventLevel serilogLevel = loggingOptions.MinimumLogLevel switch
                {
                    LogLevel.Trace => LogEventLevel.Verbose,
                    LogLevel.Debug => LogEventLevel.Debug,
                    LogLevel.Information => LogEventLevel.Information,
                    LogLevel.Warning => LogEventLevel.Warning,
                    LogLevel.Error => LogEventLevel.Error,
                    LogLevel.Critical => LogEventLevel.Fatal,
                    _ => LogEventLevel.Information,
                };

                var serilogLogger = new Serilog.LoggerConfiguration()
                    .MinimumLevel.Is(serilogLevel)
                    .WriteTo.File(
                        logPath,
                        fileSizeLimitBytes: loggingOptions.MaxFileSizeBytes,
                        rollOnFileSizeLimit: true,
                        retainedFileCountLimit: loggingOptions.RetainedFileCount,
                        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"
                    )
                    .CreateLogger();

                builder.AddSerilog(serilogLogger, dispose: true);
            }
        });

        return services;
    }
}
