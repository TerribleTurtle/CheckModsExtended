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
    private readonly IScanCacheService? _scanCacheService;
    private readonly IUserPromptService? _promptService;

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
    /// <param name="scanCacheService">The optional scan cache service to sync after installing updates.</param>
    /// <param name="promptService">The optional interactive prompt service for selecting updates.</param>
    public UpdateModsCommand(
        IUpdateWorkflowOrchestrator orchestrator,
        IModInstallerService installerService,
        RuntimeConfig? runtimeConfig = null,
        IScanCacheService? scanCacheService = null,
        IUserPromptService? promptService = null
    )
    {
        _orchestrator = orchestrator;
        _installerService = installerService;
        _runtimeConfig = runtimeConfig;
        _scanCacheService = scanCacheService;
        _promptService = promptService;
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
            Models.Pipeline.UpdateWorkflowContext? contextResult;
            try
            {
                contextResult = !isHeadless
                    ? await AnsiConsole
                        .Status()
                        .StartAsync(
                            "Checking for mod updates...",
                            async _ => await _orchestrator.RunPipelineAsync(args, cancellationToken)
                        )
                    : await _orchestrator.RunPipelineAsync(args, cancellationToken);
            }
            finally
            {
                if (_runtimeConfig is not null)
                {
                    _runtimeConfig.SuppressPipelineOutput = originalSuppress;
                }
            }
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
                    if (_promptService is not null)
                    {
                        candidates = _promptService.SelectUpdatesToInstall(candidates).ToList();
                    }
                    else
                    {
                        var fallbackPrompt = new Services.UI.InteractivePromptService(
                            _runtimeConfig ?? new RuntimeConfig()
                        );
                        candidates = fallbackPrompt.SelectUpdatesToInstall(candidates).ToList();
                    }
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

            if (!settings.DryRun && results.Any(r => r.Success) && _scanCacheService is not null)
            {
                await SyncCacheAfterUpdateAsync(contextResult, deduplicated, results, settings.Type, cancellationToken);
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

    private async Task SyncCacheAfterUpdateAsync(
        Models.Pipeline.UpdateWorkflowContext contextResult,
        IReadOnlyList<Mod> installedTargets,
        IReadOnlyList<ModInstallResult> results,
        string componentFilter,
        CancellationToken cancellationToken
    )
    {
        if (_scanCacheService is null || string.IsNullOrWhiteSpace(contextResult.SptPath))
        {
            return;
        }

        var succeededPairs = new List<(Mod Mod, ModInstallResult Result)>();
        var count = Math.Min(installedTargets.Count, results.Count);
        for (var i = 0; i < count; i++)
        {
            if (results[i].Success)
            {
                succeededPairs.Add((installedTargets[i], results[i]));
            }
        }

        if (succeededPairs.Count == 0)
        {
            return;
        }

        var isFullInstall =
            string.IsNullOrWhiteSpace(componentFilter)
            || string.Equals(componentFilter, "all", StringComparison.OrdinalIgnoreCase);

        if (isFullInstall)
        {
            var updatedMods = new List<Mod>(contextResult.Mods.Count);
            foreach (var mod in contextResult.Mods)
            {
                var match = succeededPairs.FirstOrDefault(p => IsSameMod(mod, p.Mod));
                if (match.Result is not null && !match.Result.AuthorUnbumpedVersionWarning)
                {
                    var installedCompat =
                        mod.Update.IsLocalSptIncompatible
                        && !string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString)
                        && string.Equals(
                            match.Result.NewVersion,
                            mod.Update.CompatibleVersionString,
                            StringComparison.OrdinalIgnoreCase
                        );
                    updatedMods.Add(
                        mod with
                        {
                            Local = mod.Local with { LocalVersion = match.Result.NewVersion },
                            Update = mod.Update with
                            {
                                LatestVersion = installedCompat ? match.Result.NewVersion : mod.Update.LatestVersion,
                                CompatibleVersionString = installedCompat ? null : mod.Update.CompatibleVersionString,
                                UpdateStatus = UpdateStatus.UpToDate,
                                IsLocalSptIncompatible = false,
                                IncompatibilityReason = null,
                                UpdateDependencyChanges = null,
                                UpdateSuppressed = false,
                                UpdateSuppressedSource = null,
                            },
                        }
                    );
                }
                else
                {
                    updatedMods.Add(mod);
                }
            }

            contextResult.Mods = updatedMods;
            await _scanCacheService.SaveCacheAsync(
                new ScanCacheRecord(
                    DateTimeOffset.UtcNow,
                    contextResult.SptPath,
                    ScanResponseMapper.Map(contextResult)
                ),
                cancellationToken
            );
            return;
        }

        var cached = await _scanCacheService.LoadCacheForPathAsync(contextResult.SptPath, cancellationToken);
        if (cached?.Response?.Mods is not { Count: > 0 } cachedMods)
        {
            return;
        }

        var updatedDtos = new List<ModDto>(cachedMods.Count);
        var changed = false;
        foreach (var dto in cachedMods)
        {
            var match = succeededPairs.FirstOrDefault(p =>
                (p.Mod.Api.ApiModId.HasValue && dto.Id == p.Mod.Api.ApiModId.Value)
                || (
                    !string.IsNullOrWhiteSpace(p.Mod.Local.Guid)
                    && string.Equals(dto.LocalGuid, p.Mod.Local.Guid, StringComparison.OrdinalIgnoreCase)
                )
                || string.Equals(dto.LocalName, p.Mod.Local.LocalName, StringComparison.OrdinalIgnoreCase)
            );
            if (match.Result is not null && !match.Result.AuthorUnbumpedVersionWarning)
            {
                var installedCompat =
                    !string.IsNullOrWhiteSpace(dto.CompatibleVersion)
                    && string.Equals(
                        match.Result.NewVersion,
                        dto.CompatibleVersion,
                        StringComparison.OrdinalIgnoreCase
                    );
                updatedDtos.Add(
                    dto with
                    {
                        LocalVersion = match.Result.NewVersion,
                        LatestVersion = installedCompat ? match.Result.NewVersion : dto.LatestVersion,
                        CompatibleVersion = installedCompat ? null : dto.CompatibleVersion,
                        Status = nameof(UpdateStatus.UpToDate),
                        IncompatibilityReason = null,
                        IsIgnored = false,
                        IgnoreSource = null,
                        AddedDependencies = null,
                        RemovedDependencies = null,
                    }
                );
                changed = true;
            }
            else
            {
                updatedDtos.Add(dto);
            }
        }

        if (changed)
        {
            await _scanCacheService.SaveCacheAsync(
                cached with
                {
                    CachedAtUtc = DateTimeOffset.UtcNow,
                    Response = cached.Response with { Mods = updatedDtos },
                },
                cancellationToken
            );
        }
    }

    private static bool IsSameMod(Mod left, Mod right)
    {
        if (left.Api.ApiModId.HasValue && right.Api.ApiModId.HasValue && left.Api.ApiModId == right.Api.ApiModId)
        {
            return true;
        }

        if (
            !string.IsNullOrWhiteSpace(left.Local.Guid)
            && string.Equals(left.Local.Guid, right.Local.Guid, StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        return string.Equals(left.Local.LocalName, right.Local.LocalName, StringComparison.OrdinalIgnoreCase);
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
