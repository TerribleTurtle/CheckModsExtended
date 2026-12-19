using System.Collections.Generic;
using System.Linq;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using SemanticVersioning;
using Spectre.Console;

namespace CheckModsExtended.Services.UI;

/// <inheritdoc />
public sealed class VersionTableUiRenderer(ITextRenderer textRenderer) : IVersionTableUiRenderer
{
    /// <inheritdoc />
    public void VersionCompatibilityResults(List<Mod> mods, SemanticVersioning.Version sptVersion)
    {
        var incompatibleMods = mods.Where(m =>
                m.Update.IsLocalSptIncompatible || m.Update.UpdateStatus == UpdateStatus.Incompatible
            )
            .ToList();

        if (incompatibleMods.Count == 0)
        {
            AnsiConsole.MarkupLine("[green]All mod versions are compatible![/]");
            AnsiConsole.WriteLine();
            textRenderer.Rule();
            return;
        }

        AnsiConsole.MarkupLine($"[red]✗ Found {incompatibleMods.Count} incompatible mod(s).[/]");
        AnsiConsole.WriteLine();
        var tree = new Tree("[red]Incompatible mods[/]");

        foreach (var mod in incompatibleMods)
        {
            var nameDisplay = UiFormattingUtility.FormatModLink(mod.DisplayName ?? "Unknown", mod.Api.ApiUrl);

            var modNode = tree.AddNode(nameDisplay);
            modNode.AddNode($"[red]{(mod.Update.IncompatibilityReason ?? string.Empty).EscapeMarkup()}[/]");

            if (string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString))
            {
                modNode.AddNode($"[red]No compatible version available for SPT {sptVersion}[/]");
                continue;
            }

            modNode.AddNode(
                $"[grey]Latest compatible version:[/] [green]{mod.Update.CompatibleVersionString.EscapeMarkup()}[/]"
            );

            if (mod.Api.ApiModId.HasValue && !string.IsNullOrWhiteSpace(mod.Api.ApiSlug))
            {
                var forgeDownloadUrl = ForgeUrls.Download(
                    mod.Api.ApiModId.Value,
                    mod.Api.ApiSlug,
                    mod.Update.CompatibleVersionString
                );
                modNode.AddNode(
                    $"[grey]Download:[/] {UiFormattingUtility.FormatShortLink(forgeDownloadUrl, "Download archive")}"
                );
            }
        }

        AnsiConsole.Write(tree);
        AnsiConsole.WriteLine();
        textRenderer.Rule();
    }

    /// <inheritdoc />
    public void VersionTable(List<Mod> mods)
    {
        var verifiedMods = GetDeduplicatedVerifiedMods(mods);

        if (verifiedMods.Count == 0)
        {
            return;
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold blue]Checking for mod updates...[/]");
        AnsiConsole.MarkupLine(
            "[white]This tool depends on mod authors to use and update valid version numbers. "
                + "If you notice a version number in the Current Version column that is incorrect, "
                + "please contact the author of the mod to have it updated. Additionally, "
                + "these updates can be ignored by selecting the \"Manage ignored updates\" option "
                + "at the end of the check.[/]"
        );
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .Title("[blue]Mod Version Summary[/]")
            .BorderColor(Color.Grey)
            .AddColumn("[white]Name[/]")
            .AddColumn("[white]Type[/]")
            .AddColumn("[white]Author[/]")
            .AddColumn("[white]Current Version[/]")
            .AddColumn("[white]Latest Version[/]");

        foreach (var mod in verifiedMods)
        {
            var (displayName, displayAuthor) = UiFormattingUtility.FormatModDisplayStrings(
                mod.DisplayName,
                mod.DisplayAuthor
            );
            var latestVersionDisplay = FormatVersionDisplay(mod);
            var nameDisplay = UiFormattingUtility.FormatModLink(displayName, mod.Api.ApiUrl);

            var typeDisplay =
                mod.Local.PairedComponentPath != null
                    ? "[green]Server[/] & [cyan]Client[/]"
                    : (mod.Local.IsServerMod ? "[green]Server[/]" : "[cyan]Client[/]");

            table.AddRow(
                nameDisplay,
                typeDisplay,
                displayAuthor.EscapeMarkup(),
                mod.Local.LocalVersion?.EscapeMarkup() ?? "unknown",
                latestVersionDisplay
            );
        }

        AnsiConsole.Write(table);

        AnsiConsole.MarkupLine(
            "[grey]Version status: [green]✓ Up to date[/] | [yellow]↑ Update available[/] | [darkorange]⊘ Update blocked[/] | [red]✗ Incompatible[/] | [blue]Newer than latest[/] | [grey]— Ignored[/][/]"
        );

        var modsWithUpdates = verifiedMods
            .Where(m => m.Update.UpdateStatus == UpdateStatus.UpdateAvailable && !m.Update.UpdateSuppressed)
            .ToList();
        if (modsWithUpdates.Count > 0)
        {
            AnsiConsole.WriteLine();

            var updatesTree = new Tree("[yellow]Updates available[/]");

            foreach (var mod in modsWithUpdates)
            {
                var nameDisplay = UiFormattingUtility.FormatModLink(mod.DisplayName ?? "Unknown", mod.Api.ApiUrl);

                var modNode = updatesTree.AddNode(nameDisplay);
                modNode.AddNode(
                    $"[grey]{(mod.Local.LocalVersion ?? "unknown").EscapeMarkup()}[/] [yellow]->[/] [yellow]{(mod.Update.LatestVersion ?? "Unknown").EscapeMarkup()}[/]"
                );

                if (!string.IsNullOrWhiteSpace(mod.Update.DownloadLink))
                {
                    modNode.AddNode(
                        $"[grey]Download:[/] {UiFormattingUtility.FormatShortLink(mod.Update.DownloadLink, "Download archive")}"
                    );
                }

                if (mod.Update.UpdateDependencyChanges?.HasChanges == true)
                {
                    AddUpdateDependencyChangeNodes(modNode, mod.Update.UpdateDependencyChanges);
                }
            }

            AnsiConsole.Write(updatesTree);
        }

        var modsWithBlockedUpdates = verifiedMods
            .Where(m => m.Update.UpdateStatus == UpdateStatus.UpdateBlocked)
            .ToList();
        if (modsWithBlockedUpdates.Count > 0)
        {
            AnsiConsole.WriteLine();

            var blockedTree = new Tree("[darkorange]Updates blocked[/]");

            foreach (var mod in modsWithBlockedUpdates)
            {
                var nameDisplay = UiFormattingUtility.FormatModLink(mod.DisplayName ?? "Unknown", mod.Api.ApiUrl);

                var modNode = blockedTree.AddNode(nameDisplay);
                modNode.AddNode(
                    $"[grey]{(mod.Local.LocalVersion ?? "unknown").EscapeMarkup()}[/] [yellow]->[/] [darkorange]{(mod.Update.LatestVersion ?? "Unknown").EscapeMarkup()}[/]"
                );

                if (!string.IsNullOrWhiteSpace(mod.Update.BlockReason))
                {
                    modNode.AddNode($"[grey]Reason:[/] {FormatBlockReason(mod.Update.BlockReason).EscapeMarkup()}");
                }

                if (mod.Update.BlockingMods is { Count: > 0 })
                {
                    foreach (var blocker in mod.Update.BlockingMods)
                    {
                        modNode.AddNode(
                            $"[grey]Blocked by:[/] {(blocker.Name ?? "Unknown").EscapeMarkup()} [grey]({(blocker.Constraint ?? string.Empty).EscapeMarkup()})[/]"
                        );
                    }
                }

                if (mod.Update.UpdateDependencyChanges?.HasChanges == true)
                {
                    AddUpdateDependencyChangeNodes(modNode, mod.Update.UpdateDependencyChanges);
                }
            }

            AnsiConsole.Write(blockedTree);
        }

        AnsiConsole.WriteLine();
        textRenderer.Rule();
        AnsiConsole.WriteLine();

        var upToDateCount = verifiedMods.Count(m =>
            !m.Update.UpdateSuppressed && m.Update.UpdateStatus == UpdateStatus.UpToDate
        );
        var incompatibleCount = verifiedMods.Count(m =>
            !m.Update.UpdateSuppressed
            && (m.Update.UpdateStatus == UpdateStatus.Incompatible || m.Update.IsLocalSptIncompatible)
        );
        var ignoredCount = verifiedMods.Count(m => m.Update.UpdateSuppressed);

        AnsiConsole.MarkupLine(
            $"[bold white]Summary:[/] [green]✓ {upToDateCount} up to date[/] | [yellow]↑ {modsWithUpdates.Count} update(s)[/] | [darkorange]⊘ {modsWithBlockedUpdates.Count} blocked[/] | [red]✗ {incompatibleCount} incompatible[/] | [grey]— {ignoredCount} ignored[/]"
        );
        var issueLink = UiFormattingUtility.FormatShortLink(
            "https://github.com/TerribleTurtle/CheckModsExtended/issues/new",
            "Open issue tracker"
        );
        AnsiConsole.MarkupLine($"[grey]Found an issue with this tool? Report on GitHub:[/] {issueLink}");
        AnsiConsole.WriteLine();
    }

    internal static string FormatVersionDisplay(Mod mod)
    {
        if (mod.Update.UpdateSuppressed)
        {
            var latest = mod.Update.LatestVersion;

            if (latest == null)
            {
                return "[grey]— Unknown[/]";
            }

            return mod.Update.UpdateSuppressedSource switch
            {
                IgnoreSource.User => $"[grey]— {latest.EscapeMarkup()} (Ignored by You)[/]",
                IgnoreSource.Remote => $"[grey]— {latest.EscapeMarkup()} (Ignored by Community)[/]",
                _ => $"[grey]— {latest.EscapeMarkup()} (ignored)[/]",
            };
        }

        if (mod.Update.UpdateStatus == UpdateStatus.Incompatible || mod.Update.IsLocalSptIncompatible)
        {
            return !string.IsNullOrWhiteSpace(mod.Update.CompatibleVersionString)
                ? $"[red]✗ {mod.Update.CompatibleVersionString.EscapeMarkup()} (Incompatible)[/]"
                : "[red]✗ Incompatible[/]";
        }

        var latestVersion = mod.Update.LatestVersion;

        if (latestVersion == null)
        {
            return "[grey]Unknown[/]";
        }

        return mod.Update.UpdateStatus switch
        {
            UpdateStatus.UpToDate => $"[green]✓ {latestVersion.EscapeMarkup()}[/]",
            UpdateStatus.UpdateAvailable => $"[yellow]↑ {latestVersion.EscapeMarkup()}[/]",
            UpdateStatus.UpdateBlocked => $"[darkorange]⊘ {latestVersion.EscapeMarkup()}[/]",
            UpdateStatus.NewerInstalled => $"[blue]{latestVersion.EscapeMarkup()}[/]",
            _ => latestVersion.EscapeMarkup(),
        };
    }

    private static string FormatBlockReason(string reason)
    {
        return reason switch
        {
            "dependency_constraint_violation" => "A dependency has a version constraint that prevents this update",
            "chain_dependency_conflict" => "A dependency chain conflict prevents this update",
            _ => reason.Replace('_', ' '),
        };
    }

    private static void AddUpdateDependencyChangeNodes(TreeNode modNode, UpdateDependencyDelta delta)
    {
        var changesNode = modNode.AddNode("[grey]Dependency changes:[/]");

        foreach (var dep in delta.Added)
        {
            var url =
                dep.ModId > 0 && !string.IsNullOrWhiteSpace(dep.Slug) ? ForgeUrls.ModPage(dep.ModId, dep.Slug) : null;
            var depName = dep.Name ?? "Unknown";
            var recommendedVersion = dep.RecommendedVersion ?? "unknown";
            var nameDisplay = UiFormattingUtility.IsLinkUrlSafe(url)
                ? $"[white link={url}]{depName.EscapeMarkup()}[/]"
                : $"[white]{depName.EscapeMarkup()}[/]";

            var annotation = dep.InstallState switch
            {
                DependencyInstallState.NotInstalled => $"[red]new - download v{recommendedVersion.EscapeMarkup()}[/]",
                DependencyInstallState.InstalledOutdated =>
                    $"[yellow]installed v{(dep.InstalledVersion ?? "?").EscapeMarkup()}, update needs v{recommendedVersion.EscapeMarkup()}[/]",
                _ => $"[grey]already satisfied (v{(dep.InstalledVersion ?? recommendedVersion).EscapeMarkup()})[/]",
            };

            var depNode = changesNode.AddNode($"[green]+[/] {nameDisplay} {annotation}");

            if (dep.Conflict)
            {
                depNode.AddNode("[red]Version constraint conflict reported by Forge.[/]");
            }

            if (dep.InstallState == DependencyInstallState.NotInstalled && !string.IsNullOrWhiteSpace(dep.DownloadLink))
            {
                depNode.AddNode(
                    $"[grey]Download:[/] {UiFormattingUtility.FormatShortLink(dep.DownloadLink, "Download archive")}"
                );
            }
        }

        foreach (var dep in delta.Removed)
        {
            var wasVersion = dep.InstalledVersion ?? dep.RecommendedVersion ?? "unknown";
            changesNode.AddNode(
                $"[grey]-[/] [grey]{(dep.Name ?? "Unknown").EscapeMarkup()} no longer required (was v{wasVersion.EscapeMarkup()})[/]"
            );
        }
    }

    private static List<Mod> GetDeduplicatedVerifiedMods(List<Mod> mods)
    {
        return mods.Where(m => m.IsMatched)
            .OrderBy(m => GetUpdateStatusSortScore(m.Update.UpdateStatus, m.Update.UpdateSuppressed))
            .ThenBy(m => m.DisplayName)
            .ToList();
    }

    private static int GetUpdateStatusSortScore(UpdateStatus status, bool isIgnored)
    {
        if (isIgnored)
        {
            return 8;
        }

        return status switch
        {
            UpdateStatus.UpdateAvailable => 0,
            UpdateStatus.UpdateBlocked => 1,
            UpdateStatus.Incompatible => 2,
            UpdateStatus.NewerInstalled => 3,
            UpdateStatus.UpToDate => 4,
            UpdateStatus.NoVersionsFound => 5,
            UpdateStatus.Unknown => 6,
            _ => 9,
        };
    }
}
