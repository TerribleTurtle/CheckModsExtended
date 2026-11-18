using System;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;

namespace CheckModsExtended.Utils;

/// <summary>
/// Helper utilities for consistent structured output formatting (<c>json</c>/<c>csv</c>) across CLI commands.
/// </summary>
public static class CliOutputFormatter
{
    /// <summary>
    /// Resolves the effective output format from runtime configuration and command settings.
    /// </summary>
    /// <param name="runtimeConfig">Optional runtime configuration populated by the CLI interceptor.</param>
    /// <param name="settings">The command settings.</param>
    /// <returns>The resolved output format string.</returns>
    public static string ResolveFormat(RuntimeConfig? runtimeConfig, GlobalSettings? settings)
    {
        if (
            !string.IsNullOrWhiteSpace(settings?.Format)
            && !string.Equals(settings.Format, "table", StringComparison.OrdinalIgnoreCase)
        )
        {
            return settings.Format;
        }

        if (!string.IsNullOrWhiteSpace(runtimeConfig?.Format))
        {
            return runtimeConfig.Format;
        }

        if (!string.IsNullOrWhiteSpace(settings?.Format))
        {
            return settings.Format;
        }

        return "table";
    }

    /// <summary>
    /// Returns true if the format specifies JSON output.
    /// </summary>
    /// <param name="format">The output format string.</param>
    /// <returns>True when format is <c>json</c>.</returns>
    public static bool IsJson(string? format)
    {
        return string.Equals(format, "json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true if the format specifies CSV output.
    /// </summary>
    /// <param name="format">The output format string.</param>
    /// <returns>True when format is <c>csv</c>.</returns>
    public static bool IsCsv(string? format)
    {
        return string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true if the format requests a structured output format (<c>json</c> or <c>csv</c>).
    /// </summary>
    /// <param name="format">The output format string.</param>
    /// <returns>True when structured output is requested.</returns>
    public static bool IsStructured(string? format)
    {
        return IsJson(format) || IsCsv(format);
    }

    /// <summary>
    /// Escapes a CSV field according to RFC 4180.
    /// </summary>
    /// <param name="value">The raw string value.</param>
    /// <returns>A CSV-safe representation.</returns>
    public static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }

    /// <summary>
    /// Writes a line directly to standard output for machine-readable output formats without Spectre line wrapping.
    /// </summary>
    /// <param name="line">The line to write.</param>
    public static void WriteLineRaw(string line)
    {
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
        Console.WriteLine(line);
#pragma warning restore Spectre1000 // Use AnsiConsole instead of System.Console
    }
}
