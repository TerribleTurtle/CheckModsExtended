using System;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.UI;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Services.UI;

/// <summary>
/// Unit tests for <see cref="TextRenderer"/>.
/// </summary>
[Collection("Sequential")]
public sealed class TextRendererTests : IDisposable
{
    private readonly Spectre.Console.IAnsiConsole _originalConsole;

    /// <summary>
    /// Initializes a new instance of the <see cref="TextRendererTests"/> class.
    /// </summary>
    public TextRendererTests()
    {
        _originalConsole = AnsiConsole.Console;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        AnsiConsole.Console = _originalConsole;
    }

    /// <summary>
    /// Verifies that an unrecognized build notification advises checking GitHub Releases and does not reference the Forge.
    /// </summary>
    [Fact]
    public void Self_update_notice_for_unrecognized_build_mentions_github_releases_and_not_forge()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new TextRenderer(new RuntimeConfig());
        var sptVersion = new SemanticVersioning.Version(3, 9, 0);
        var updateResult = new CheckModsExtendedUpdateResult(
            CheckModsExtendedUpdateStatus.UnrecognizedBuild,
            "1.2.3-dev",
            "1.2.3",
            "https://github.com/TerribleTurtle/CheckModsExtended/releases/latest"
        );

        renderer.CheckModsExtendedUpdate(updateResult, sptVersion);

        var output = console.Output;
        Assert.Contains("on GitHub Releases", output);
        Assert.DoesNotContain("on the Forge", output);
        Assert.DoesNotContain("the Forge", output);
        Assert.Contains("v1.2.3", output);
        Assert.Contains("v1.2.3-dev", output);
    }

    /// <summary>
    /// Verifies that an unrecognized build notification with no latest version displays a placeholder and mentions GitHub Releases.
    /// </summary>
    [Fact]
    public void Self_update_notice_for_unrecognized_build_without_latest_version_handles_null()
    {
        var console = new TestConsole();
        AnsiConsole.Console = console;
        var renderer = new TextRenderer(new RuntimeConfig());
        var sptVersion = new SemanticVersioning.Version(3, 9, 0);
        var updateResult = new CheckModsExtendedUpdateResult(
            CheckModsExtendedUpdateStatus.UnrecognizedBuild,
            "2.0.0-custom"
        );

        renderer.CheckModsExtendedUpdate(updateResult, sptVersion);

        var output = console.Output;
        Assert.Contains("on GitHub Releases", output);
        Assert.DoesNotContain("the Forge", output);
        Assert.Contains("v?", output);
    }

    /// <summary>
    /// Verifies that update notifications render concise OSC-8 download release labels when terminal hyperlinks are supported.
    /// </summary>
    [Fact]
    public void CheckModsExtendedUpdate_uses_download_release_short_link_when_links_supported()
    {
        var console = new TestConsole();
        console.Profile.Capabilities.Links = true;
        AnsiConsole.Console = console;
        var renderer = new TextRenderer(new RuntimeConfig());
        var updateResult = new CheckModsExtendedUpdateResult(
            CheckModsExtendedUpdateStatus.UpdateAvailable,
            "1.0.0",
            "1.1.0",
            "https://github.com/TerribleTurtle/CheckModsExtended/releases/tag/v1.1.0"
        );

        renderer.CheckModsExtendedUpdate(updateResult);

        var output = console.Output;
        Assert.Contains("Download release", output);
        Assert.DoesNotContain("the Forge", output);
        Assert.DoesNotContain("https://github.com/TerribleTurtle/CheckModsExtended/releases/tag/v1.1.0", output);
    }
}
