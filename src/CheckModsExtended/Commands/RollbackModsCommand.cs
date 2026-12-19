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
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Utils;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to rollback, restore, or create mod backups.
/// </summary>
[Description("Restore previously backed-up mod versions or create new backups.")]
public sealed class RollbackModsCommand : AsyncCommand<RollbackModsCommand.Settings>
{
    private readonly IInitializationService _initializationService;
    private readonly IModBackupService _backupService;
    private readonly IModScannerService? _scannerService;
    private readonly IModReconciliationService? _reconciliationService;
    private readonly RuntimeConfig? _runtimeConfig;
    private readonly IScanCacheService? _scanCacheService;
    private readonly IMisplacedModAnalyzerService? _misplacedModAnalyzer;
    private readonly IUserPromptService? _promptService;
    private readonly IIgnoredUpdateStore? _ignoredUpdateStore;

    internal Func<bool> IsConsoleRedirected { get; set; } =
        static () => Console.IsInputRedirected || Console.IsOutputRedirected;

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
        /// Gets or sets the mod Forge API ID or name to roll back or back up.
        /// </summary>
        [CommandOption("-m|--mod <ID_OR_NAME>")]
        [Description("Mod Forge API ID or name to roll back or back up. If omitted, restores the most recent backup.")]
        public string? ModFilter { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to only list available backups without restoring.
        /// </summary>
        [CommandOption("--list")]
        [Description("List available backups without restoring.")]
        public bool ListOnly { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to create backups of currently installed mods.
        /// </summary>
        [CommandOption("-c|--create")]
        [Description("Create backup(s) of currently installed mod(s).")]
        public bool Create { get; init; }

        /// <summary>
        /// Gets or sets a specific backup archive file path to restore.
        /// </summary>
        [CommandOption("--file <PATH>")]
        [Description("Specific backup archive file path to restore.")]
        public string? FilePath { get; init; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RollbackModsCommand"/> class.
    /// </summary>
    public RollbackModsCommand(
        IInitializationService initializationService,
        IModBackupService backupService,
        RuntimeConfig? runtimeConfig = null
    )
        : this(initializationService, backupService, null, null, runtimeConfig, null, null, null, null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="RollbackModsCommand"/> class with scanner, cache, analyzer, prompt, and ignore store dependencies.
    /// </summary>
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public RollbackModsCommand(
        IInitializationService initializationService,
        IModBackupService backupService,
        IModScannerService? scannerService,
        IModReconciliationService? reconciliationService,
        RuntimeConfig? runtimeConfig = null,
        IScanCacheService? scanCacheService = null,
        IMisplacedModAnalyzerService? misplacedModAnalyzer = null,
        IUserPromptService? promptService = null,
        IIgnoredUpdateStore? ignoredUpdateStore = null
    )
    {
        _initializationService = initializationService;
        _backupService = backupService;
        _scannerService = scannerService;
        _reconciliationService = reconciliationService;
        _runtimeConfig = runtimeConfig;
        _scanCacheService = scanCacheService;
        _misplacedModAnalyzer = misplacedModAnalyzer;
        _promptService = promptService;
        _ignoredUpdateStore = ignoredUpdateStore;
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

        if ((settings.Create || !settings.ListOnly) && sptPath is null)
        {
            return ExitCodes.InvalidPath;
        }

        var format = CliOutputFormatter.ResolveFormat(_runtimeConfig, settings);

        if (settings.Create)
        {
            return await ExecuteCreateAsync(sptPath!, settings, format, cancellationToken);
        }

        var backups = await _backupService.GetBackupsAsync(settings.ModFilter, sptPath, cancellationToken);

        if (settings.ListOnly)
        {
            RenderBackupsList(backups, format);
            return ExitCodes.Success;
        }

        var isHeadless =
            (_runtimeConfig?.IsHeadless == true)
            || settings.NoPrompt
            || IsConsoleRedirected()
            || CliOutputFormatter.IsStructured(format);

        ModBackupEntry targetBackup;
        if (!string.IsNullOrWhiteSpace(settings.FilePath))
        {
            var normalizedInput = settings
                .FilePath.Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
            var match = backups.FirstOrDefault(b =>
            {
                var normalizedBackup = b
                    .BackupZipPath.Replace('/', Path.DirectorySeparatorChar)
                    .Replace('\\', Path.DirectorySeparatorChar);
                return string.Equals(normalizedBackup, normalizedInput, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(
                        Path.GetFileName(normalizedBackup),
                        Path.GetFileName(normalizedInput),
                        StringComparison.OrdinalIgnoreCase
                    )
                    || (
                        Path.IsPathRooted(normalizedBackup)
                        && Path.IsPathRooted(normalizedInput)
                        && string.Equals(
                            Path.GetFullPath(normalizedBackup),
                            Path.GetFullPath(normalizedInput),
                            StringComparison.OrdinalIgnoreCase
                        )
                    );
            });

            if (match is null)
            {
                if (CliOutputFormatter.IsStructured(format))
                {
                    RenderBackupsList([], format);
                }
                else
                {
                    AnsiConsole.MarkupLine(
                        $"[red]No backup found matching file path: {settings.FilePath.EscapeMarkup()}[/]"
                    );
                }

                return ExitCodes.Error;
            }

            targetBackup = match;
        }
        else
        {
            if (backups.Count == 0)
            {
                if (CliOutputFormatter.IsStructured(format))
                {
                    RenderBackupsList([], format);
                }
                else
                {
                    AnsiConsole.MarkupLine("[red]No matching mod backups found to restore.[/]");
                }

                return ExitCodes.Error;
            }

            if (!string.IsNullOrWhiteSpace(settings.ModFilter) && ModBackupService.HasAmbiguousModTargets(backups))
            {
                if (CliOutputFormatter.IsStructured(format))
                {
                    RenderBackupsList([], format);
                }
                else
                {
                    AnsiConsole.MarkupLine(
                        $"[red]Ambiguous backup filter '[white]{settings.ModFilter.EscapeMarkup()}[/]' matched multiple mods. Specify an exact mod name, API ID, or --file path.[/]"
                    );
                }

                return ExitCodes.Error;
            }

            targetBackup = backups[0];
        }

        if (_promptService is not null && !isHeadless)
        {
            if (string.IsNullOrWhiteSpace(settings.FilePath) && string.IsNullOrWhiteSpace(settings.ModFilter))
            {
                var picked = _promptService.SelectBackupToRestore(backups);
                if (picked is null)
                {
                    return ExitCodes.Success;
                }

                targetBackup = picked;
            }

            if (!_promptService.PromptConfirmRollback(targetBackup))
            {
                AnsiConsole.MarkupLine("[grey]Rollback cancelled.[/]");
                return ExitCodes.Success;
            }
        }

        var restoreResult = await _backupService.RestoreBackupAsync(targetBackup, sptPath!, cancellationToken);

        if (restoreResult.IsT0 && _scanCacheService is not null)
        {
            await SyncCacheAfterRollbackAsync(targetBackup, sptPath!, cancellationToken);
        }

        if (CliOutputFormatter.IsStructured(format))
        {
            RenderBackupsList(restoreResult.IsT0 ? [targetBackup] : [], format);
            return restoreResult.IsT0 ? ExitCodes.Success : ExitCodes.Error;
        }

        return restoreResult.Match(
            success =>
            {
                AnsiConsole.MarkupLine(
                    $"[green]Successfully restored backup for '[white]{targetBackup.ModName.EscapeMarkup()}[/]' (v{targetBackup.Version.EscapeMarkup()}).[/]"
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

    private async Task<int> ExecuteCreateAsync(
        string sptPath,
        Settings settings,
        string format,
        CancellationToken cancellationToken
    )
    {
        if (_scannerService is null || _reconciliationService is null)
        {
            throw new InvalidOperationException(
                "Scanner and reconciliation services must be provided to create backups."
            );
        }

        List<Mod> serverMods;
        List<Mod> clientMods;
        if (_misplacedModAnalyzer is not null)
        {
            var misplacedReport = await _scannerService.DetectMisplacedModsAsync(sptPath, cancellationToken);
            (serverMods, clientMods) = await _misplacedModAnalyzer.ScanAndExcludeMisplacedAsync(
                _scannerService,
                sptPath,
                misplacedReport,
                cancellationToken
            );
        }
        else
        {
            (serverMods, clientMods) = await _scannerService.ScanAllModsAsync(sptPath, cancellationToken);
        }

        var reconciliationResult = _reconciliationService.ReconcileMods(serverMods, clientMods);
        var candidateMods = await EnrichModsFromCacheAsync(
            reconciliationResult.Mods.ToList(),
            sptPath,
            cancellationToken
        );

        var filtered = ModTargetSelector.FilterByQuery(candidateMods, settings.ModFilter);
        var targetMods = ModTargetSelector.Deduplicate(filtered, collapseSharedApiModId: false);

        if (targetMods.Count == 0)
        {
            if (CliOutputFormatter.IsStructured(format))
            {
                RenderBackupsList([], format);
            }
            else
            {
                AnsiConsole.MarkupLine(
                    string.IsNullOrWhiteSpace(settings.ModFilter)
                        ? "[yellow]No installed mods found to back up.[/]"
                        : $"[red]No matching mods found to back up for filter: {settings.ModFilter.EscapeMarkup()}[/]"
                );
            }

            return ExitCodes.Error;
        }

        var created = new List<ModBackupEntry>();
        var errors = new List<string>();

        foreach (var mod in targetMods)
        {
            var relPaths = _backupService.CollectModRelativePaths(mod, sptPath);
            if (relPaths.Count == 0 && !string.IsNullOrWhiteSpace(mod.Local?.FilePath))
            {
                relPaths = [Path.GetRelativePath(sptPath, mod.Local.FilePath)];
            }

            var result = await _backupService.CreateBackupAsync(mod, sptPath, relPaths, cancellationToken);
            result.Switch(entry => created.Add(entry), err => errors.Add($"{mod.DisplayName}: {err.Message}"));
        }

        if (CliOutputFormatter.IsStructured(format))
        {
            RenderBackupsList(created, format);
        }
        else
        {
            foreach (var entry in created)
            {
                AnsiConsole.MarkupLine(
                    $"[green]Successfully created backup for '[white]{entry.ModName.EscapeMarkup()}[/]' (v{entry.Version.EscapeMarkup()}) at [grey]{entry.BackupZipPath.EscapeMarkup()}[/][/]"
                );
            }

            foreach (var err in errors)
            {
                AnsiConsole.MarkupLine($"[red]{err.EscapeMarkup()}[/]");
            }
        }

        return (errors.Count == 0 && created.Count > 0) ? ExitCodes.Success : ExitCodes.Error;
    }

    private static void RenderBackupsList(IReadOnlyList<ModBackupEntry> backups, string format)
    {
        if (CliOutputFormatter.IsJson(format))
        {
            var json = JsonSerializer.Serialize(
                backups,
                CheckModsExtendedJsonSerializerContext.Default.IReadOnlyListModBackupEntry
            );
            CliOutputFormatter.WriteLineRaw(json);
            return;
        }

        if (CliOutputFormatter.IsCsv(format))
        {
            CliOutputFormatter.WriteLineRaw("ModName,ApiModId,Version,CreatedAtUtc,BackupZipPath");
            foreach (var b in backups)
            {
                CliOutputFormatter.WriteLineRaw(
                    $"{CsvFormatter.Escape(b.ModName)},{b.ApiModId?.ToString() ?? ""},{CsvFormatter.Escape(b.Version)},{b.CreatedAtUtc:O},{CsvFormatter.Escape(b.BackupZipPath)}"
                );
            }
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

    private async Task<List<Mod>> EnrichModsFromCacheAsync(
        List<Mod> candidateMods,
        string sptPath,
        CancellationToken cancellationToken
    )
    {
        if (_scanCacheService is null || candidateMods.Count == 0)
        {
            return candidateMods;
        }

        var cached = await _scanCacheService.LoadCacheForPathAsync(sptPath, cancellationToken);
        if (cached?.Response?.Mods is not { Count: > 0 } cachedMods)
        {
            return candidateMods;
        }

        var byGuid = new Dictionary<string, ModDto>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, ModDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var dto in cachedMods)
        {
            if (dto.Id is not > 0)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(dto.LocalGuid))
            {
                byGuid.TryAdd(dto.LocalGuid, dto);
            }

            if (!string.IsNullOrWhiteSpace(dto.LocalName))
            {
                byName.TryAdd(dto.LocalName, dto);
            }
        }

        var enriched = new List<Mod>(candidateMods.Count);
        foreach (var mod in candidateMods)
        {
            if (mod.Api.ApiModId.HasValue)
            {
                enriched.Add(mod);
                continue;
            }

            ModDto? match = null;
            if (!string.IsNullOrWhiteSpace(mod.Local.Guid))
            {
                byGuid.TryGetValue(mod.Local.Guid, out match);
            }

            if (match is null && mod.Local.AlternateGuids.Count > 0)
            {
                foreach (var alt in mod.Local.AlternateGuids)
                {
                    if (byGuid.TryGetValue(alt, out match))
                    {
                        break;
                    }
                }
            }

            if (match is null && !string.IsNullOrWhiteSpace(mod.Local.LocalName))
            {
                byName.TryGetValue(mod.Local.LocalName, out match);
            }

            if (match?.Id is > 0)
            {
                enriched.Add(
                    mod with
                    {
                        Api = mod.Api with
                        {
                            ApiModId = match.Id,
                            ApiName = string.IsNullOrWhiteSpace(match.Name) ? mod.Api.ApiName : match.Name,
                        },
                    }
                );
            }
            else
            {
                enriched.Add(mod);
            }
        }

        return enriched;
    }

    private async Task SyncCacheAfterRollbackAsync(
        ModBackupEntry targetBackup,
        string sptPath,
        CancellationToken cancellationToken
    )
    {
        if (_scanCacheService is null)
        {
            return;
        }

        var cached = await _scanCacheService.LoadCacheForPathAsync(sptPath, cancellationToken);
        if (cached?.Response?.Mods is not { Count: > 0 } cachedMods)
        {
            return;
        }

        var updatedDtos = new List<ModDto>(cachedMods.Count);
        var changed = false;
        IReadOnlyList<IgnoredUpdate>? ignores = null;

        foreach (var dto in cachedMods)
        {
            var isMatch =
                (targetBackup.ApiModId.HasValue && dto.Id == targetBackup.ApiModId.Value)
                || string.Equals(dto.Name, targetBackup.ModName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(dto.LocalName, targetBackup.ModName, StringComparison.OrdinalIgnoreCase);

            if (!isMatch)
            {
                updatedDtos.Add(dto);
                continue;
            }

            var hasKnownLatestVersion =
                !string.IsNullOrWhiteSpace(dto.LatestVersion)
                && !string.Equals(dto.LatestVersion.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase);

            UpdateStatus nextStatus;
            if (!hasKnownLatestVersion)
            {
                nextStatus = UpdateStatus.Unknown;
            }
            else if (SemVer.AreVersionsEquivalent(targetBackup.Version, dto.LatestVersion!))
            {
                nextStatus = UpdateStatus.UpToDate;
            }
            else if (SemVer.CompareVersions(targetBackup.Version, dto.LatestVersion!) > 0)
            {
                nextStatus = UpdateStatus.NewerInstalled;
            }
            else if (!string.IsNullOrWhiteSpace(dto.BlockReason))
            {
                nextStatus = UpdateStatus.UpdateBlocked;
            }
            else
            {
                nextStatus = UpdateStatus.UpdateAvailable;
            }

            IgnoredUpdate? matchedIgnore = null;
            if (
                nextStatus == UpdateStatus.UpdateAvailable
                && hasKnownLatestVersion
                && dto.Id is > 0
                && _ignoredUpdateStore is not null
            )
            {
                ignores ??= await _ignoredUpdateStore.LoadAsync(cancellationToken);
                matchedIgnore = ignores.FirstOrDefault(i =>
                    i.ApiModId == dto.Id.Value
                    && SemVer.AreVersionsEquivalent(i.LocalVersion, targetBackup.Version)
                    && SemVer.AreVersionsEquivalent(i.IgnoredLatestVersion, dto.LatestVersion!)
                );
            }

            updatedDtos.Add(
                dto with
                {
                    LocalVersion = targetBackup.Version,
                    LocalSptVersion = null,
                    Status = nextStatus.ToString(),
                    IncompatibilityReason = null,
                    IsIgnored = matchedIgnore is not null,
                    IgnoreSource = matchedIgnore?.Source.ToString(),
                    AddedDependencies = null,
                    RemovedDependencies = null,
                }
            );
            changed = true;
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
}
