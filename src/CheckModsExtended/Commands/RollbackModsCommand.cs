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
using CheckModsExtended.Services.Pipeline.Steps;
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
    private readonly IFileSystem? _fileSystem;
    private readonly RuntimeConfig? _runtimeConfig;
    private readonly IScanCacheService? _scanCacheService;
    private readonly IMisplacedModAnalyzerService? _misplacedModAnalyzer;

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
        : this(initializationService, backupService, null, null, null, runtimeConfig, null, null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="RollbackModsCommand"/> class with scanner, cache, and analyzer dependencies.
    /// </summary>
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public RollbackModsCommand(
        IInitializationService initializationService,
        IModBackupService backupService,
        IModScannerService? scannerService,
        IModReconciliationService? reconciliationService,
        IFileSystem? fileSystem = null,
        RuntimeConfig? runtimeConfig = null,
        IScanCacheService? scanCacheService = null,
        IMisplacedModAnalyzerService? misplacedModAnalyzer = null
    )
    {
        _initializationService = initializationService;
        _backupService = backupService;
        _scannerService = scannerService;
        _reconciliationService = reconciliationService;
        _fileSystem = fileSystem;
        _runtimeConfig = runtimeConfig;
        _scanCacheService = scanCacheService;
        _misplacedModAnalyzer = misplacedModAnalyzer;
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

        var format = !string.IsNullOrWhiteSpace(_runtimeConfig?.Format) ? _runtimeConfig.Format : settings.Format;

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
                if (
                    string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
                )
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

            targetBackup = backups[0];
        }

        var restoreResult = await _backupService.RestoreBackupAsync(targetBackup, sptPath!, cancellationToken);

        if (
            string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
        )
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
            (serverMods, clientMods) = await ScanAndReconcileModsStep.ScanAndExcludeMisplacedAsync(
                _scannerService,
                _misplacedModAnalyzer,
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

        IEnumerable<Mod> filtered = candidateMods;
        if (!string.IsNullOrWhiteSpace(settings.ModFilter))
        {
            var filter = settings.ModFilter.Trim();
            var isId = int.TryParse(filter, out var id);
            var exactMatches = candidateMods
                .Where(m =>
                    (isId && m.Api.ApiModId == id)
                    || string.Equals(m.DisplayName, filter, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Local?.LocalName, filter, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Local?.Guid, filter, StringComparison.OrdinalIgnoreCase)
                    || (
                        m.Local?.AlternateGuids.Any(g => string.Equals(g, filter, StringComparison.OrdinalIgnoreCase))
                        == true
                    )
                )
                .ToList();

            filtered =
                exactMatches.Count > 0
                    ? exactMatches
                    : candidateMods.Where(m =>
                        (m.DisplayName?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true)
                        || (m.Local?.LocalName?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true)
                    );
        }

        var seenMods = new HashSet<Mod>(ReferenceEqualityComparer.Instance);
        var targetMods = new List<Mod>();
        foreach (var mod in filtered)
        {
            if (seenMods.Add(mod))
            {
                targetMods.Add(mod);
            }
        }

        if (targetMods.Count == 0)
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
            var relPaths = ModBackupService.CollectModRelativePaths(mod, sptPath, _fileSystem);
            if (relPaths.Count == 0 && !string.IsNullOrWhiteSpace(mod.Local?.FilePath))
            {
                relPaths = [Path.GetRelativePath(sptPath, mod.Local.FilePath)];
            }

            var result = await _backupService.CreateBackupAsync(mod, sptPath, relPaths, cancellationToken);
            result.Switch(entry => created.Add(entry), err => errors.Add($"{mod.DisplayName}: {err.Message}"));
        }

        if (
            string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
        )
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

        var byGuid = new Dictionary<string, Services.Web.ModDto>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, Services.Web.ModDto>(StringComparer.OrdinalIgnoreCase);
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

            Services.Web.ModDto? match = null;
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
