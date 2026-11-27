using System.ComponentModel;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Global command settings shared across all commands.
/// </summary>
public class GlobalSettings : CommandSettings
{
    /// <summary>
    /// Gets or sets a value indicating whether interactive prompts are skipped.
    /// </summary>
    [CommandOption("-y|--no-prompt")]
    [Description("Run in headless mode and skip interactive prompts. Also infers all defaults.")]
    public bool NoPrompt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether verbose logging is enabled.
    /// </summary>
    [CommandOption("-v|--verbose")]
    [Description("Enable verbose logging output.")]
    public bool Verbose { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether debug logging (including stack traces) is enabled.
    /// </summary>
    [CommandOption("-d|--debug")]
    [Description("Enable debug logging output (includes stack traces).")]
    public bool Debug { get; set; }

    /// <summary>
    /// Gets or sets the CLI output format (<c>table</c>, <c>json</c>, or <c>csv</c>).
    /// </summary>
    [CommandOption("-f|--format <TYPE>")]
    [Description("Sets the output format. Valid values: table, json, csv. Defaults to table.")]
    [DefaultValue("table")]
    public string Format { get; set; } = "table";
}
