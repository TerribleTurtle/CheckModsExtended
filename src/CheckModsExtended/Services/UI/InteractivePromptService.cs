using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Spectre.Console;

namespace CheckModsExtended.Services.UI;

/// <summary>
/// Spectre.Console implementation of <see cref="IUserPromptService"/> that suppresses interactive prompts in headless mode.
/// </summary>
public sealed class InteractivePromptService : IUserPromptService
{
    private readonly RuntimeConfig _runtimeConfig;
    private readonly IAnsiConsole? _console;
    private readonly Func<bool> _isConsoleRedirected;

    /// <summary>
    /// Initializes a new instance of the <see cref="InteractivePromptService"/> class.
    /// </summary>
    /// <param name="runtimeConfig">The active runtime configuration controlling headless mode.</param>
    public InteractivePromptService(RuntimeConfig runtimeConfig)
    {
        _runtimeConfig = runtimeConfig;
        _console = null;
        _isConsoleRedirected = static () => Console.IsInputRedirected || Console.IsOutputRedirected;
    }

    internal InteractivePromptService(
        RuntimeConfig runtimeConfig,
        IAnsiConsole console,
        Func<bool>? isConsoleRedirected = null
    )
    {
        _runtimeConfig = runtimeConfig;
        _console = console;
        _isConsoleRedirected = isConsoleRedirected ?? (static () => false);
    }

    private IAnsiConsole ActiveConsole
    {
        get { return _console ?? AnsiConsole.Console; }
    }

    private bool ShouldSuppressPrompts()
    {
        return _runtimeConfig.IsHeadless
            || _runtimeConfig.SuppressPipelineOutput
            || CliOutputFormatter.IsStructured(_runtimeConfig.Format)
            || _isConsoleRedirected();
    }

    /// <inheritdoc />
    public bool PromptFetchRemoteIgnores()
    {
        if (ShouldSuppressPrompts())
        {
            return false;
        }

        return ActiveConsole.Prompt(
            new ConfirmationPrompt("Fetch the latest community ignore list from the Forge?") { DefaultValue = false }
        );
    }

    /// <inheritdoc />
    public EndOfRunChoice PromptEndOfRun(
        int openableUpdateCount,
        bool canManageIgnoredUpdates,
        int installableUpdateCount = 0
    )
    {
        if (ShouldSuppressPrompts())
        {
            return EndOfRunChoice.Exit;
        }

        DrainBufferedKeys();
        ActiveConsole.WriteLine();

        var prompt = new SelectionPrompt<EndOfRunChoice>()
            .Title("[grey]What would you like to do?[/]")
            .HighlightStyle(Style.Parse("blue"))
            .UseConverter(choice => FormatEndOfRunChoice(choice, openableUpdateCount, installableUpdateCount));

        if (installableUpdateCount > 0)
        {
            prompt.AddChoice(EndOfRunChoice.InstallSafeUpdates);
        }

        if (openableUpdateCount > 0)
        {
            prompt.AddChoice(EndOfRunChoice.OpenUpdatePages);
        }

        if (canManageIgnoredUpdates)
        {
            prompt.AddChoice(EndOfRunChoice.ManageIgnoredUpdates);
        }

        prompt.AddChoice(EndOfRunChoice.Rescan);
        prompt.AddChoice(EndOfRunChoice.LaunchWebGui);
        prompt.AddChoice(EndOfRunChoice.Exit);

        return ActiveConsole.Prompt(prompt);
    }

    /// <inheritdoc />
    public bool PromptConfirmInstallUpdates(IReadOnlyList<Mod> targets)
    {
        if (ShouldSuppressPrompts() || targets.Count == 0)
        {
            return false;
        }

        DrainBufferedKeys();
        ActiveConsole.WriteLine();
        ActiveConsole.MarkupLine("[bold yellow]Planned mod updates:[/]");

        foreach (var mod in targets)
        {
            var targetVersion = mod.Update.CompatibleVersionString ?? mod.Update.LatestVersion ?? "?";
            ActiveConsole.MarkupLine(
                $"  [grey]•[/] [white]{mod.DisplayName.EscapeMarkup()}[/] [grey]({mod.Local.LocalVersion.EscapeMarkup()} -> {targetVersion.EscapeMarkup()})[/]"
            );
        }

        return ActiveConsole.Prompt(
            new ConfirmationPrompt($"Install {targets.Count} mod update{(targets.Count == 1 ? "" : "s")}?")
            {
                DefaultValue = false,
            }
        );
    }

    /// <inheritdoc />
    public ModBackupEntry? SelectBackupToRestore(IReadOnlyList<ModBackupEntry> backups)
    {
        if (ShouldSuppressPrompts() || backups.Count == 0)
        {
            return null;
        }

        DrainBufferedKeys();
        ActiveConsole.WriteLine();

        var prompt = new SelectionPrompt<ModBackupEntry>()
            .Title("Select a backup archive to restore:")
            .PageSize(15)
            .HighlightStyle(Style.Parse("blue"))
            .UseConverter(FormatBackupChoice);

        foreach (var backup in backups)
        {
            prompt.AddChoice(backup);
        }

        return ActiveConsole.Prompt(prompt);
    }

    /// <inheritdoc />
    public bool PromptConfirmRollback(ModBackupEntry backup)
    {
        if (ShouldSuppressPrompts())
        {
            return false;
        }

        DrainBufferedKeys();
        ActiveConsole.WriteLine();

        return ActiveConsole.Prompt(
            new ConfirmationPrompt(
                $"[yellow]Restore backup for '[white]{backup.ModName.EscapeMarkup()}[/]' (v{backup.Version.EscapeMarkup()}, {backup.CreatedAtUtc:yyyy-MM-dd HH:mm:ss} UTC)?[/]"
            )
            {
                DefaultValue = false,
            }
        );
    }

    /// <inheritdoc />
    public IReadOnlyList<Mod> SelectUpdatesToIgnore(IReadOnlyList<Mod> candidates, ISet<int> preIgnoredApiModIds)
    {
        if (ShouldSuppressPrompts())
        {
            var results = new List<Mod>();
            foreach (var mod in candidates)
            {
                if (mod.Api.ApiModId.HasValue && preIgnoredApiModIds.Contains(mod.Api.ApiModId.Value))
                {
                    results.Add(mod);
                }
            }

            return results;
        }

        ActiveConsole.WriteLine();
        var prompt = new MultiSelectionPrompt<Mod>()
            .Title("Select the updates to [grey]ignore[/] (checked = treated as up to date):")
            .NotRequired()
            .PageSize(15)
            .MoreChoicesText("[grey](Move up and down to see more mods.)[/]")
            .InstructionsText("[grey](Space to toggle, enter to confirm. Checked entries are ignored.)[/]")
            .UseConverter(FormatIgnoreChoice);

        foreach (var mod in candidates)
        {
            var item = prompt.AddChoice(mod);
            if (mod.Api.ApiModId.HasValue && preIgnoredApiModIds.Contains(mod.Api.ApiModId.Value))
            {
                item.Select();
            }
        }

        return ActiveConsole.Prompt(prompt);
    }

    /// <inheritdoc />
    public bool PromptReportIgnores()
    {
        if (ShouldSuppressPrompts())
        {
            return false;
        }

        return ActiveConsole.Prompt(
            new ConfirmationPrompt("Report these ignored versions so other users benefit?") { DefaultValue = false }
        );
    }

    /// <inheritdoc />
    public async Task<bool> PromptForConfirmationAsync(
        PendingConfirmation confirmation,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ShouldSuppressPrompts())
        {
            return false;
        }

        var candidateUrl = !string.IsNullOrWhiteSpace(confirmation.ApiMatch.DetailUrl)
            ? confirmation.ApiMatch.DetailUrl
            : (
                confirmation.ApiMatch.Id > 0
                    ? ForgeUrls.ModPage(confirmation.ApiMatch.Id, confirmation.ApiMatch.Slug)
                    : null
            );

        if (!string.IsNullOrWhiteSpace(candidateUrl))
        {
            var linkMarkup = UiFormattingUtility.IsLinkUrlSafe(candidateUrl)
                ? $"[deepskyblue1 link={candidateUrl}]{candidateUrl.EscapeMarkup()}[/]"
                : $"[deepskyblue1]{candidateUrl.EscapeMarkup()}[/]";
            ActiveConsole.MarkupLine($"[grey]Candidate Forge URL:[/] {linkMarkup}");
        }

        var displayMod = confirmation.OriginalMod.Local;
        var prompt = new ConfirmationPrompt(
            $"[deepskyblue1]?[/] [yellow]Is '[white]{(displayMod.LocalName ?? "Unknown").EscapeMarkup()}[/]' by '[white]{(displayMod.LocalAuthor ?? "Unknown").EscapeMarkup()}[/]' the same as '[white]{(confirmation.ApiMatch.Name ?? "Unknown").EscapeMarkup()}[/]' by '[white]{(confirmation.ApiMatch.Owner?.Name ?? "N/A").EscapeMarkup()}[/]'? ([grey]Confidence: {confirmation.ConfidenceScore}%[/])[/]"
        )
        {
            DefaultValue = false,
        };

        return await prompt.ShowAsync(ActiveConsole, cancellationToken);
    }

    /// <inheritdoc />
    public bool PromptLoadFromCache(DateTimeOffset cacheTime)
    {
        if (ShouldSuppressPrompts())
        {
            return false;
        }

        DrainBufferedKeys();
        ActiveConsole.WriteLine();

        return ActiveConsole.Prompt(
            new ConfirmationPrompt(
                $"[yellow]A cache from {cacheTime.ToLocalTime():g} was found. Would you like to view the cached results?[/]"
            )
            {
                DefaultValue = true,
            }
        );
    }

    /// <inheritdoc />
    public bool PromptConfirmCleanAppData()
    {
        if (ShouldSuppressPrompts())
        {
            return true;
        }

        DrainBufferedKeys();
        return ActiveConsole.Prompt(
            new ConfirmationPrompt(
                "Clear cached scan data, logs, ignored updates, and confirmed matches? (Mod backups will be preserved)"
            )
            {
                DefaultValue = false,
            }
        );
    }

    /// <inheritdoc />
    public IReadOnlyList<Mod> SelectUpdatesToInstall(IReadOnlyList<Mod> candidates)
    {
        if (ShouldSuppressPrompts() || candidates.Count == 0)
        {
            return candidates;
        }

        DrainBufferedKeys();
        var prompt = new MultiSelectionPrompt<Mod>()
            .Title("Select updates to install:")
            .PageSize(15)
            .UseConverter(m =>
                $"{(m.DisplayName ?? "Unknown").EscapeMarkup()} [grey]{(m.Local.LocalVersion ?? "unknown").EscapeMarkup()} -> {(m.Update.CompatibleVersionString ?? m.Update.LatestVersion ?? "?").EscapeMarkup()}[/]"
            );

        foreach (var mod in candidates)
        {
            prompt.AddChoice(mod).Select();
        }

        return ActiveConsole.Prompt(prompt);
    }

    private static string FormatEndOfRunChoice(
        EndOfRunChoice choice,
        int openableUpdateCount,
        int installableUpdateCount
    )
    {
        return choice switch
        {
            EndOfRunChoice.InstallSafeUpdates =>
                $"Install {installableUpdateCount} safe mod update{(installableUpdateCount == 1 ? "" : "s")}",
            EndOfRunChoice.OpenUpdatePages =>
                $"Open {openableUpdateCount} mod page{(openableUpdateCount == 1 ? "" : "s")} with updates in your browser",
            EndOfRunChoice.ManageIgnoredUpdates => "Manage ignored updates",
            EndOfRunChoice.Rescan => "Rescan mods",
            EndOfRunChoice.LaunchWebGui => "Launch Web GUI",
            EndOfRunChoice.Exit => "Close CheckModsExtended",
            _ => choice.ToString(),
        };
    }

    private static string FormatBackupChoice(ModBackupEntry backup)
    {
        var fileName = Path.GetFileName(backup.BackupZipPath).EscapeMarkup();
        return $"{backup.ModName.EscapeMarkup()} [grey]v{backup.Version.EscapeMarkup()} ({backup.CreatedAtUtc:yyyy-MM-dd HH:mm:ss} UTC - {fileName})[/]";
    }

    private static string FormatIgnoreChoice(Mod mod)
    {
        var name = mod.DisplayName.EscapeMarkup();
        var local = mod.Local.LocalVersion.EscapeMarkup();
        var latest = (mod.Update.LatestVersion ?? "?").EscapeMarkup();
        return $"{name}  [grey]{local} -> {latest}[/]";
    }

    private void DrainBufferedKeys()
    {
        if (_console is not null || Console.IsInputRedirected)
        {
            return;
        }

        while (Console.KeyAvailable)
        {
            Console.ReadKey(intercept: true);
        }
    }
}
