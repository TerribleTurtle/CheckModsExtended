using System.Collections.Generic;
using CheckModsExtended.Models;
using CheckModsExtended.Services.UI;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Services.UI;

using System;

[Collection("Sequential")]
public sealed class MiscTableUiRendererTests : IDisposable
{
    private readonly MiscTableUiRenderer _renderer;
    private readonly Spectre.Console.IAnsiConsole _originalConsole;

    public MiscTableUiRendererTests()
    {
        _renderer = new MiscTableUiRenderer();
        _originalConsole = AnsiConsole.Console;
    }

    public void Dispose()
    {
        AnsiConsole.Console = _originalConsole;
    }

    [Fact]
    public void IgnoredUpdatesList_AppliesFiltersAndSorts_WithoutThrowing()
    {
        // Arrange
        var console = new TestConsole();
        AnsiConsole.Console = console;

        var ignores = new List<IgnoredUpdate>
        {
            new IgnoredUpdate(1, "1.0", "2.0", "Mod A", null, IgnoreSource.User),
            new IgnoredUpdate(2, "1.1", "2.1", "Mod B", null, IgnoreSource.Remote),
        };

        var options = new ListFilterOptions
        {
            Status = "Remote",
            Search = "Mod B",
            Sort = "name",
            Limit = 1,
        };

        // Act
        _renderer.IgnoredUpdatesList(ignores, options);

        // Assert
        var output = console.Output;
        Assert.Contains("Ignored Updates", output);
        Assert.Contains("Mod B", output);
    }

    [Fact]
    public void InstalledModsList_AppliesFiltersAndSorts_WithoutThrowing()
    {
        // Arrange
        var console = new TestConsole();
        AnsiConsole.Console = console;

        var serverMods = new List<Mod>
        {
            new Mod
            {
                Local = new LocalModIdentity
                {
                    Guid = "guidA",
                    FilePath = "C:/path/A",
                    IsServerMod = true,
                    LocalName = "ServerModA",
                    LocalVersion = "1.0.0",
                    LocalAuthor = "Author",
                },
                Api = new ForgeApiMetadata { ApiName = "Server Mod A" },
            },
        };

        var clientMods = new List<Mod>
        {
            new Mod
            {
                Local = new LocalModIdentity
                {
                    Guid = "guidB",
                    FilePath = "C:/path/B",
                    IsServerMod = false,
                    LocalName = "ClientModB",
                    LocalVersion = "2.0.0",
                    LocalAuthor = "Author",
                },
                Api = new ForgeApiMetadata { ApiName = "Client Mod B" },
            },
        };

        var options = new ListFilterOptions
        {
            Type = "Client",
            Search = "Mod",
            Sort = "name",
            Limit = 5,
            Status = "NoMatch",
        };

        // Act
        _renderer.InstalledModsList(serverMods, clientMods, options);

        // Assert
        var output = console.Output;
        Assert.Contains("Installed Mods", output);
        Assert.Contains("Client Mod B", output);
    }

    [Fact]
    public void InstalledModsList_UsesCyanForClient_And_PendingConfirmationsSummary_UsesRoundedBorderAndQuestionGlyph()
    {
        var console = new TestConsole();
        console.EmitAnsiSequences();
        console.Profile.Capabilities.Ansi = true;
        console.Profile.Capabilities.ColorSystem = ColorSystem.Standard;
        console.Profile.Capabilities.Unicode = true;
        AnsiConsole.Console = console;

        var clientMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "guidB",
                FilePath = "C:/path/B",
                IsServerMod = false,
                LocalName = "ClientModB",
                LocalVersion = "2.0.0",
                LocalAuthor = "Author",
            },
            Api = new ForgeApiMetadata { ApiName = "Client Mod B" },
        };

        _renderer.InstalledModsList([], [clientMod]);
        var ansiOutput = console.Output;
        // Standard ANSI cyan (Aqua) foreground in Spectre.Console is ESC[96m (blue is ESC[94m / ESC[34m)
        Assert.Contains("\u001b[96mClient", ansiOutput);
        Assert.Contains("\u001b[96m1 client", ansiOutput);
        Assert.DoesNotContain("\u001b[94mClient", ansiOutput);
        Assert.DoesNotContain("\u001b[34mClient", ansiOutput);

        var plainConsole = new TestConsole();
        plainConsole.Profile.Capabilities.Unicode = true;
        AnsiConsole.Console = plainConsole;

        var pending = new PendingConfirmation(
            clientMod,
            new ModSearchResult(42, null, "Forge Match", "forge-match", null, null, 0, null, null, null, null),
            78
        );
        _renderer.PendingConfirmationsSummary([pending]);

        var pendingOutput = plainConsole.Output;
        Assert.Contains("╭", pendingOutput);
        Assert.Contains("?", pendingOutput);
        Assert.Contains("Forge Match", pendingOutput);
        Assert.Contains("78%", pendingOutput);
    }

    [Fact]
    public void Pending_confirmations_summary_handles_null_owner_name_and_null_api_name()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;

        var localMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "guid.null.owner",
                FilePath = "C:/path/A",
                IsServerMod = false,
                LocalName = "LocalMod",
                LocalVersion = "1.0.0",
                LocalAuthor = null!,
            },
        };

        var pending = new PendingConfirmation(
            localMod,
            new ModSearchResult(
                42,
                null,
                null!,
                "slug",
                null,
                null,
                0,
                null,
                null,
                new ModAuthor(1, null!, null),
                null
            ),
            72
        );

        _renderer.PendingConfirmationsSummary([pending]);

        Assert.Contains("LocalMod", console.Output);
        Assert.Contains("N/A", console.Output);
    }
}
