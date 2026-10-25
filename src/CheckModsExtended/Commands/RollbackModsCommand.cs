using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to rollback or restore previously backed-up mod versions.
/// </summary>
[Description("Restore previously backed-up mod versions.")]
public sealed class RollbackModsCommand : AsyncCommand<RollbackModsCommand.Settings>
{
    private readonly IInitializationService _initializationService;
    private readonly IModBackupService _backupService;
    private readonly RuntimeConfig? _runtimeConfig;

    /// <summary>
    /// Command-line settings for the rollback command.
    /// </summary>
    public sealed class Settings : GlobalSettings
    {
        /// <summary>
        /// Gets or sets the path to the SPT installation directory.
        /// </summary>
        [CommandArgument(0, "[SptPath]")]
        [Description("The path to your SPT installation directory. Defaults to the current directory.")]
        public string? SptPath { get; set; }

        /// <summary>
        /// Gets or sets the mod Forge API ID or name to roll back.
        /// </summary>
        [CommandOption("-m|--mod <ID_OR_NAME>")]
        [Description("Mod Forge API ID or name to roll back. If omitted, restores the most recent backup.")]
        public string? ModFilter { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to only list available backups without restoring.
        /// </summary>
        [CommandOption("--list")]
        [Description("List available backups without restoring.")]
        public bool ListOnly { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RollbackModsCommand"/> class.
    /// </summary>
    /// <param name="initializationService">The initialization service.</param>
    /// <param name="backupService">The mod backup service.</param>
    /// <param name="runtimeConfig">The optional runtime configuration.</param>
    public RollbackModsCommand(
        IInitializationService initializationService,
        IModBackupService backupService,
        RuntimeConfig? runtimeConfig = null
    )
    {
        _initializationService = initializationService;
        _backupService = backupService;
        _runtimeConfig = runtimeConfig;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        var args = string.IsNullOrWhiteSpace(settings.SptPath) ? [] : new[] { settings.SptPath };
        var sptPath = _initializationService.GetValidatedSptPath(args);

        if (!settings.ListOnly && sptPath is null)
        {
            return ExitCodes.InvalidPath;
        }

        var backups = await _backupService.GetBackupsAsync(settings.ModFilter, cancellationToken);
        var format = !string.IsNullOrWhiteSpace(_runtimeConfig?.Format) ? _runtimeConfig.Format : settings.Format;

        if (settings.ListOnly)
        {
            RenderBackupsList(backups, format);
            return ExitCodes.Success;
        }

        if (backups.Count == 0)
        {
            if (
                string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
                || string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
            )
            {
                RenderBackupsList([], format);
            }
            else
            {
                AnsiConsole.MarkupLine("[red]No matching mod backups found to restore.[/]");
            }

            return ExitCodes.Error;
        }

        var newestBackup = backups[0];
        var restoreResult = await _backupService.RestoreBackupAsync(newestBackup, sptPath!, cancellationToken);

        if (
            string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
        )
        {
            RenderBackupsList(restoreResult.IsT0 ? [newestBackup] : [], format);
            return restoreResult.IsT0 ? ExitCodes.Success : ExitCodes.Error;
        }

        return restoreResult.Match(
            success =>
            {
                AnsiConsole.MarkupLine(
                    $"[green]Successfully restored backup for '[white]{newestBackup.ModName.EscapeMarkup()}[/]' (v{newestBackup.Version.EscapeMarkup()}).[/]"
                );
                return ExitCodes.Success;
            },
            error =>
            {
                AnsiConsole.MarkupLine(
                    $"[red]Failed to restore backup for '{error.ModName.EscapeMarkup()}': {error.Message.EscapeMarkup()}[/]"
                );
                return ExitCodes.Error;
            }
        );
    }

    private static void RenderBackupsList(IReadOnlyList<ModBackupEntry> backups, string format)
    {
        if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            var json = JsonSerializer.Serialize(
                backups,
                CheckModsExtendedJsonSerializerContext.Default.IReadOnlyListModBackupEntry
            );
#pragma warning disable Spectre1000 // Use AnsiConsole instead of System.Console
            Console.WriteLine(json);
#pragma warning restore Spectre1000
            return;
        }

        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
#pragma warning disable Spectre1000
            Console.WriteLine("ModName,ApiModId,Version,CreatedAtUtc,BackupZipPath");
            foreach (var b in backups)
            {
                Console.WriteLine(
                    $"{EscapeCsv(b.ModName)},{b.ApiModId?.ToString() ?? ""},{EscapeCsv(b.Version)},{b.CreatedAtUtc:O},{EscapeCsv(b.BackupZipPath)}"
                );
            }
#pragma warning restore Spectre1000
            return;
        }

        if (backups.Count == 0)
        {
            AnsiConsole.MarkupLine("[grey]No mod backups found.[/]");
            return;
        }

        var table = new Table();
        table.Border(TableBorder.Rounded);
        table.AddColumn("Mod Name");
        table.AddColumn("API ID");
        table.AddColumn("Version");
        table.AddColumn("Created (UTC)");
        table.AddColumn("Backup File");

        foreach (var b in backups)
        {
            table.AddRow(
                b.ModName.EscapeMarkup(),
                b.ApiModId?.ToString() ?? "[grey]N/A[/]",
                b.Version.EscapeMarkup(),
                b.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                Path.GetFileName(b.BackupZipPath).EscapeMarkup()
            );
        }

        AnsiConsole.Write(table);
    }

    private static string EscapeCsv(string? value)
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
}
