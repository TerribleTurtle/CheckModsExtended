using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to download and install safe mod updates.
/// </summary>
[Description("Download and install safe mod updates.")]
public sealed class UpdateModsCommand : AsyncCommand<UpdateModsCommand.Settings>
{
    private readonly IUpdateWorkflowOrchestrator _orchestrator;
    private readonly IModInstallerService _installerService;
    private readonly RuntimeConfig? _runtimeConfig;

    internal Func<bool> IsConsoleRedirected { get; set; } =
        static () => Console.IsInputRedirected || Console.IsOutputRedirected;

    /// <summary>
    /// Command-line settings for the update command.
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
        /// Gets or sets a value indicating whether to install all safe updates.
        /// </summary>
        [CommandOption("-a|--all")]
        [Description("Install all safe mod updates.")]
        public bool All { get; set; }

        /// <summary>
        /// Gets or sets a filter for updating a specific mod by Forge API ID, GUID, or name.
        /// </summary>
        [CommandOption("-m|--mod <ID_OR_NAME>")]
        [Description("Update a specific mod by Forge API ID, GUID, or name.")]
        public string? ModFilter { get; set; }

        /// <summary>
        /// Gets or sets the component filter (all, server, or client).
        /// </summary>
        [CommandOption("-t|--type <TYPE>")]
        [Description("Component filter: all, server, or client. Defaults to all.")]
        [DefaultValue("all")]
        public string Type { get; set; } = "all";

        /// <summary>
        /// Gets or sets a value indicating whether to preview file actions without writing to disk.
        /// </summary>
        [CommandOption("--dry-run")]
        [Description("Preview planned file actions and config preservation without modifying disk.")]
        public bool DryRun { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to keep extra files when extracting.
        /// </summary>
        [CommandOption("--keep-extra-files|--in-place")]
        [Description("Extract on top of existing mod directory without removing old unmatched files.")]
        public bool KeepExtraFiles { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to skip creating a pre-update backup archive.
        /// </summary>
        [CommandOption("--no-backup")]
        [Description("Skip creating a pre-update backup archive.")]
        public bool NoBackup { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateModsCommand"/> class.
    /// </summary>
    /// <param name="orchestrator">The update workflow orchestrator.</param>
    /// <param name="installerService">The mod installer service.</param>
    /// <param name="runtimeConfig">The optional runtime configuration.</param>
    public UpdateModsCommand(
        IUpdateWorkflowOrchestrator orchestrator,
        IModInstallerService installerService,
        RuntimeConfig? runtimeConfig = null
    )
    {
        _orchestrator = orchestrator;
        _installerService = installerService;
        _runtimeConfig = runtimeConfig;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        var originalSuppress = _runtimeConfig?.SuppressPipelineOutput ?? false;
        var originalComponentFilter = _runtimeConfig?.ComponentFilter;
        if (_runtimeConfig is not null)
        {
            _runtimeConfig.SuppressPipelineOutput = true;
        }

        try
        {
            if (_runtimeConfig is not null && !string.IsNullOrWhiteSpace(settings.Type))
            {
                _runtimeConfig.ComponentFilter = settings.Type;
            }

            var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);
            var isHeadless =
                (_runtimeConfig?.IsHeadless == true)
                || settings.NoPrompt
                || IsConsoleRedirected()
                || CliOutputFormatter.IsStructured(format);
            var args = string.IsNullOrWhiteSpace(settings.SptPath) ? [] : new[] { settings.SptPath };
            var contextResult = !isHeadless
                ? await AnsiConsole
                    .Status()
                    .StartAsync(
                        "Checking for mod updates...",
                        async _ => await _orchestrator.RunPipelineAsync(args, cancellationToken)
                    )
                : await _orchestrator.RunPipelineAsync(args, cancellationToken);
            if (contextResult?.SptPath is null || contextResult.IsInvalidSptInstallation)
            {
                if (!CliOutputFormatter.IsStructured(format))
                {
                    if (contextResult?.SptPath is null)
                    {
                        var targetDisplay = string.IsNullOrWhiteSpace(settings.SptPath)
                            ? "current directory"
                            : settings.SptPath;
                        AnsiConsole.MarkupLine(
                            $"[red]Error: Invalid or non-existent SPT directory: {targetDisplay.EscapeMarkup()}[/]"
                        );
                    }
                    else
                    {
                        AnsiConsole.MarkupLine(
                            $"[red]Error: Could not validate SPT installation at {contextResult.SptPath.EscapeMarkup()}.[/]"
                        );
                    }
                }

                return ExitCodes.InvalidPath;
            }

            var candidates = (contextResult.Mods ?? []).Where(m => m.IsEligibleForInstall()).ToList();

            if (!string.IsNullOrWhiteSpace(settings.ModFilter))
            {
                candidates = ModTargetSelector.FilterByQuery(candidates, settings.ModFilter);
            }
            else
            {
                if (!settings.All && !isHeadless && candidates.Count > 0)
                {
                    var prompt = new MultiSelectionPrompt<Mod>()
                        .Title("Select updates to install:")
                        .PageSize(15)
                        .UseConverter(m =>
                            $"{m.DisplayName.EscapeMarkup()} [grey]{m.Local.LocalVersion.EscapeMarkup()} -> {(m.Update.CompatibleVersionString ?? m.Update.LatestVersion ?? "?").EscapeMarkup()}[/]"
                        );

                    foreach (var mod in candidates)
                    {
                        prompt.AddChoice(mod).Select();
                    }

                    candidates = AnsiConsole.Prompt(prompt);
                }
            }

            var deduplicated = ModTargetSelector.Deduplicate(candidates, collapseSharedApiModId: true);

            if (!string.IsNullOrWhiteSpace(settings.ModFilter) && deduplicated.Count == 0)
            {
                if (CliOutputFormatter.IsStructured(format))
                {
                    RenderResults([], format);
                }
                else
                {
                    AnsiConsole.MarkupLine(
                        $"[yellow]No candidate updates found matching filter '[white]{settings.ModFilter.EscapeMarkup()}[/]'.[/]"
                    );
                }

                return ExitCodes.Error;
            }

            var installOptions = new ModInstallOptions(
                ComponentFilter: settings.Type,
                DryRun: settings.DryRun,
                KeepExtraFiles: settings.KeepExtraFiles,
                CreateBackup: !settings.NoBackup
            );

            var results = new List<ModInstallResult>();
            if (!isHeadless && deduplicated.Count > 0)
            {
                await AnsiConsole
                    .Progress()
                    .AutoClear(false)
                    .StartAsync(async ctx =>
                    {
                        var progressTask = ctx.AddTask(
                            "[cyan]Installing mod updates...[/]",
                            maxValue: deduplicated.Count
                        );
                        foreach (var mod in deduplicated)
                        {
                            progressTask.Description = $"[cyan]Installing {mod.DisplayName.EscapeMarkup()}...[/]";
                            var result = await _installerService.InstallModUpdateAsync(
                                mod,
                                contextResult.SptPath,
                                installOptions,
                                cancellationToken
                            );
                            results.Add(result);
                            progressTask.Increment(1);
                        }

                        progressTask.Description = "[green]Installed mod updates[/]";
                    });
            }
            else
            {
                foreach (var mod in deduplicated)
                {
                    var result = await _installerService.InstallModUpdateAsync(
                        mod,
                        contextResult.SptPath,
                        installOptions,
                        cancellationToken
                    );
                    results.Add(result);
                }
            }

            RenderResults(results, format);

            return results.All(r => r.Success) ? ExitCodes.Success : ExitCodes.Error;
        }
        finally
        {
            if (_runtimeConfig is not null)
            {
                _runtimeConfig.SuppressPipelineOutput = originalSuppress;
                _runtimeConfig.ComponentFilter = originalComponentFilter ?? "all";
            }
        }
    }

    internal static void RenderResults(IReadOnlyList<ModInstallResult> results, string format)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                results,
                CheckModsExtendedJsonSerializerContext.Default.IReadOnlyListModInstallResult
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        if (CliOutputFormatter.IsCsv(format))
        {
            CliOutputFormatter.WriteLineRaw("ModName,ApiModId,OldVersion,NewVersion,Success,RolledBack,ErrorMessage");
            foreach (var r in results)
            {
                CliOutputFormatter.WriteLineRaw(
                    $"{CsvFormatter.Escape(r.ModName)},{r.ApiModId?.ToString() ?? ""},{CsvFormatter.Escape(r.OldVersion)},{CsvFormatter.Escape(r.NewVersion)},{r.Success},{r.RolledBack},{CsvFormatter.Escape(r.ErrorMessage ?? "")}"
                );
            }
            return;
        }

        if (results.Count == 0)
        {
            AnsiConsole.MarkupLine("[grey]No mod updates were installed.[/]");
            return;
        }

        var table = new Table();
        table.Border(TableBorder.Rounded);
        table.AddColumn("Mod");
        table.AddColumn("Old -> New");
        table.AddColumn("Status");
        table.AddColumn("Backup");
        table.AddColumn("Config Notices");

        foreach (var r in results)
        {
            var statusMarkup = r.Success
                ? "[green]Success[/]"
                : (r.RolledBack ? "[red]Failed (Rolled Back)[/]" : "[red]Failed[/]");

            if (r.AuthorUnbumpedVersionWarning)
            {
                statusMarkup += " [yellow](Unbumped version)[/]";
            }

            if (!r.Success && !string.IsNullOrWhiteSpace(r.ErrorMessage))
            {
                statusMarkup += $"\n[grey]{r.ErrorMessage.EscapeMarkup()}[/]";
            }

            var backupDisplay = !string.IsNullOrEmpty(r.BackupPath)
                ? Path.GetFileName(r.BackupPath).EscapeMarkup()
                : "[grey]None[/]";

            var noticesDisplay =
                r.ConfigNotices.Count > 0
                    ? string.Join(
                        "\n",
                        r.ConfigNotices.Select(n =>
                            (
                                n.AddedKeysOrSections.Count > 0
                                    ? $"{Path.GetFileName(n.DotNewPath)} (+{string.Join(", ", n.AddedKeysOrSections)})"
                                    : $"{Path.GetFileName(n.DotNewPath)} created"
                            ).EscapeMarkup()
                        )
                    )
                    : "[grey]None[/]";

            table.AddRow(
                r.ModName.EscapeMarkup(),
                $"{r.OldVersion.EscapeMarkup()} -> {r.NewVersion.EscapeMarkup()}",
                statusMarkup,
                backupDisplay,
                noticesDisplay
            );
        }

        AnsiConsole.Write(table);
    }
}
