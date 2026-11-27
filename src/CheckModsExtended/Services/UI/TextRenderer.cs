using System;
using System.Collections.Generic;
using System.IO;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using SemanticVersioning;
using Spectre.Console;

namespace CheckModsExtended.Services.UI;

/// <summary>
/// Spectre.Console implementation of <see cref="ITextRenderer"/>.
/// </summary>
public sealed class TextRenderer : ITextRenderer
{
    private readonly RuntimeConfig _runtimeConfig;
    private bool _bannerRendered;

    /// <summary>
    /// Initializes a new instance of the <see cref="TextRenderer"/> class.
    /// </summary>
    /// <param name="runtimeConfig">The active runtime configuration controlling debug output.</param>
    public TextRenderer(RuntimeConfig runtimeConfig)
    {
        _runtimeConfig = runtimeConfig;
    }

    /// <inheritdoc />
    public void Banner()
    {
        if (_bannerRendered)
        {
            return;
        }

        _bannerRendered = true;
        var tagline = BannerTaglineProvider.GetRandomTagline();

        AnsiConsole.Write(new FigletText("CheckModsExtended").LeftJustified().Color(Color.Blue));
        AnsiConsole.MarkupLine("[fuchsia]A tool to check for mod issues and updates.[/]");
        AnsiConsole.MarkupLine($"[grey]{tagline}[/]");
        AnsiConsole.MarkupLine("[link]https://sp-mod.com[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule().RuleStyle("grey"));
        AnsiConsole.WriteLine();
    }

    /// <inheritdoc />
    public void Rule()
    {
        AnsiConsole.Write(new Rule().RuleStyle("grey"));
    }

    /// <inheritdoc />
    public void Blank()
    {
        AnsiConsole.WriteLine();
    }

    /// <inheritdoc />
    public void Heading(string text)
    {
        AnsiConsole.MarkupLine($"[bold blue]{text.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void Status(string text)
    {
        AnsiConsole.MarkupLine($"[grey]{text.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void Success(string text)
    {
        AnsiConsole.MarkupLine($"[green]{text.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void Warning(string text)
    {
        AnsiConsole.MarkupLine($"[yellow]{text.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void ApiError(CheckModsExtended.Models.ApiError error)
    {
        if (error.StatusCode == 429)
        {
            Warning("Rate limit exceeded. Please wait a moment and try again.");
        }
        else
        {
            Error($"Network error: {error.Message}");
        }
    }

    /// <inheritdoc />
    public void Error(string text)
    {
        AnsiConsole.MarkupLine($"[red]{text.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void Exception(Exception ex)
    {
        AnsiConsole.MarkupLine($"[red]Exception:[/] {ex.Message.EscapeMarkup()}");
        if (_runtimeConfig.IsDebug)
        {
            if (ex.StackTrace != null)
            {
                AnsiConsole.MarkupLine($"[grey]{ex.StackTrace.EscapeMarkup()}[/]");
            }
        }
        else
        {
            AnsiConsole.MarkupLine("[grey]Please check the log file for more details.[/]");
        }
    }

    /// <inheritdoc />
    public void CouldNotReadModDll(string fileName, string reason)
    {
        AnsiConsole.MarkupLine(
            $"[orange1]Warning:[/] Could not read mod DLL [grey]{fileName.EscapeMarkup()}[/]. Reason: {reason.EscapeMarkup()}"
        );
    }

    /// <inheritdoc />
    public void CouldNotReadSptVersion(string reason)
    {
        AnsiConsole.MarkupLine($"[orange1]Warning:[/] Could not read SPT version. Reason: {reason.EscapeMarkup()}");
    }

    /// <inheritdoc />
    public void PluginsDirectoryNotFound(string path)
    {
        AnsiConsole.MarkupLine($"[grey]BepInEx plugins directory not found: {path.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void UsingPath(string path)
    {
        AnsiConsole.MarkupLine($"[grey]Using Path:[/] {path.EscapeMarkup()}");
    }

    /// <inheritdoc />
    public void DirectoryDoesNotExist(string path)
    {
        AnsiConsole.MarkupLine($"[red]Error: Directory does not exist: {path.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void ValidatingSptVersion(string version)
    {
        AnsiConsole.Markup(
            $"Found local SPT version [bold blue]{version.EscapeMarkup()}[/]. Validating with Forge API... "
        );
    }

    /// <inheritdoc />
    public void SptVersionValidated(string version)
    {
        AnsiConsole.MarkupLine($"[green]Successfully validated SPT Version:[/] [bold]{version.EscapeMarkup()}[/]");
    }

    /// <inheritdoc />
    public void SptUpdateAvailable(SptVersionResult latest)
    {
        var versionDisplay = $"[bold]{latest.Version.EscapeMarkup()}[/]";

        if (latest.ModCount > 0)
        {
            versionDisplay += $" [grey]({latest.ModCount} mods)[/]";
        }

        AnsiConsole.MarkupLine($"[yellow]SPT update available:[/] {versionDisplay}");

        if (!string.IsNullOrWhiteSpace(latest.Link))
        {
            AnsiConsole.MarkupLine(
                $"[grey]Download:[/] {UiFormattingUtility.FormatShortLink(latest.Link, "Download release")}"
            );
        }
    }

    /// <inheritdoc />
    public void CheckModsExtendedUpdate(
        CheckModsExtendedUpdateResult result,
        SemanticVersioning.Version? sptVersion = null
    )
    {
        switch (result.Status)
        {
            case CheckModsExtendedUpdateStatus.UpdateAvailable:
                AnsiConsole.MarkupLine(
                    $"[yellow]A new version of CheckModsExtended is available:[/] [bold]v{(result.LatestVersion ?? "?").EscapeMarkup()}[/] [grey](you have v{result.CurrentVersion.EscapeMarkup()})[/]"
                );
                if (!string.IsNullOrWhiteSpace(result.DownloadLink))
                {
                    AnsiConsole.MarkupLine(
                        $"[grey]Download:[/] {UiFormattingUtility.FormatShortLink(result.DownloadLink, "Download release")}"
                    );
                }
                break;

            case CheckModsExtendedUpdateStatus.UpToDate:
                AnsiConsole.MarkupLine(
                    $"[green]CheckModsExtended is up to date (v{result.CurrentVersion.EscapeMarkup()}).[/]"
                );
                break;

            case CheckModsExtendedUpdateStatus.IncompatibleWithSpt:
                AnsiConsole.MarkupLine(
                    sptVersion is not null
                        ? $"[grey]A newer version of CheckModsExtended exists but isn't compatible with SPT {sptVersion.ToString().EscapeMarkup()}.[/]"
                        : "[grey]A newer version of CheckModsExtended exists but isn't compatible with your SPT version.[/]"
                );
                break;

            case CheckModsExtendedUpdateStatus.UnrecognizedBuild:
                AnsiConsole.MarkupLine(
                    $"[grey]You're running an unrecognized CheckModsExtended build (v{result.CurrentVersion.EscapeMarkup()}). Consider the stable version on GitHub Releases: v{(result.LatestVersion ?? "?").EscapeMarkup()}.[/]"
                );
                if (!string.IsNullOrWhiteSpace(result.DownloadLink))
                {
                    AnsiConsole.MarkupLine(
                        $"[grey]Download:[/] {UiFormattingUtility.FormatShortLink(result.DownloadLink, "Download release")}"
                    );
                }
                break;

            default:
                AnsiConsole.MarkupLine("[grey]Could not check for CheckModsExtended updates.[/]");
                break;
        }

        AnsiConsole.WriteLine();
        Rule();
    }

    /// <inheritdoc />
    public void NoModsFound()
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[yellow]No mods found.[/]");
        AnsiConsole.MarkupLine("[grey]Server mods should be located in:[/] SPT/user/mods");
        AnsiConsole.MarkupLine("[grey]Client mods should be located in:[/] BepInEx/plugins");
        AnsiConsole.WriteLine();
    }

    /// <inheritdoc />
    public void RemoteIgnoresMerged(int added)
    {
        AnsiConsole.MarkupLine(
            added > 0
                ? $"[green]Added {added} ignored version(s) from the community list.[/]"
                : "[grey]Your ignore list is already up to date.[/]"
        );
    }

    /// <inheritdoc />
    public void RemoteIgnoresUnavailable()
    {
        AnsiConsole.MarkupLine("[red]Couldn't fetch the community ignore list; your local entries are unchanged.[/]");
    }

    /// <inheritdoc />
    public void UpdatePagesOpened(int opened, int total)
    {
        if (total == 0)
        {
            return;
        }

        if (opened == total)
        {
            Success($"Opened {opened} mod page{Plural(opened)} in your browser.");
        }
        else if (opened == 0)
        {
            Error("Couldn't open your browser. The mod pages are listed as clickable links in the summary above.");
        }
        else
        {
            Warning(
                $"Opened {opened} of {total} mod pages; couldn't open the rest. The remaining pages are listed as clickable links above."
            );
        }
    }

    /// <inheritdoc />
    public void IgnoreReportOpened(string url, bool browserOpened, bool prefilled)
    {
        if (browserOpened)
        {
            AnsiConsole.MarkupLine("[green]Opening your browser to file the report. Thank you for contributing![/]");
        }
        else
        {
            AnsiConsole.MarkupLine(
                "[yellow]Couldn't open your browser automatically. Use this link to file the report:[/]"
            );
            AnsiConsole.MarkupLine($"[grey]{url.EscapeMarkup()}[/]");
        }

        if (!prefilled)
        {
            AnsiConsole.MarkupLine(
                "[grey]Your list was too large to pre-fill; paste the contents of your ignored-updates.json into the issue.[/]"
            );
        }
    }

    /// <inheritdoc />
    public void ApplicationFooter(string version, string hash, string logFilePath)
    {
        AnsiConsole.MarkupLine($"[grey]CheckModsExtended v{version.EscapeMarkup()} (build {hash.EscapeMarkup()})[/]");
        AnsiConsole.MarkupLine($"[grey]Log file: {logFilePath.EscapeMarkup()}[/]");
    }

    private static string Plural(int count)
    {
        return count == 1 ? string.Empty : "s";
    }

    /// <inheritdoc />
    public void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion)
    {
        AnsiConsole.MarkupLine(
            $"[yellow]Update is already ignored (ID: {apiModId}, {localVersion.EscapeMarkup()} -> {latestVersion.EscapeMarkup()}).[/]"
        );
    }

    /// <inheritdoc />
    public void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion)
    {
        AnsiConsole.MarkupLine(
            $"[green]Successfully ignored update for API Mod ID {apiModId} ({localVersion.EscapeMarkup()} -> {latestVersion.EscapeMarkup()}).[/]"
        );
    }

    /// <inheritdoc />
    public void IgnoreRemoveNotFound(int apiModId)
    {
        AnsiConsole.MarkupLine($"[yellow]No ignored updates found for API Mod ID {apiModId}.[/]");
    }

    /// <inheritdoc />
    public void IgnoreRemoveSuccess(int removedCount, int apiModId)
    {
        AnsiConsole.MarkupLine(
            $"[green]Successfully removed {removedCount} ignored update(s) for API Mod ID {apiModId}.[/]"
        );
    }
}
