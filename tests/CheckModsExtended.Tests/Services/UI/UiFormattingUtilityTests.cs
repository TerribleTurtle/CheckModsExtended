using System;
using CheckModsExtended.Services.UI;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Services.UI;

/// <summary>
/// Tests for <see cref="UiFormattingUtility"/>
/// </summary>
[Collection("Sequential")]
public sealed class UiFormattingUtilityTests : IDisposable
{
    private readonly IAnsiConsole _originalConsole;

    public UiFormattingUtilityTests()
    {
        _originalConsole = AnsiConsole.Console;
    }

    public void Dispose()
    {
        AnsiConsole.Console = _originalConsole;
    }

    [Fact]
    public void Islinkurlsafe_accepts_normal_urls_forge()
    {
        Assert.True(UiFormattingUtility.IsLinkUrlSafe("https://sp-mod.com/mod/123/cool-mod"));
    }

    [Fact]
    public void Islinkurlsafe_accepts_normal_urls_with_query()
    {
        Assert.True(UiFormattingUtility.IsLinkUrlSafe("https://example.com/path?query=1&x=2"));
    }

    [Fact]
    public void Islinkurlsafe_rejects_null()
    {
        Assert.False(UiFormattingUtility.IsLinkUrlSafe(null));
    }

    [Fact]
    public void Islinkurlsafe_rejects_empty()
    {
        Assert.False(UiFormattingUtility.IsLinkUrlSafe(""));
    }

    [Fact]
    public void Islinkurlsafe_rejects_whitespace()
    {
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("   "));
    }

    [Fact]
    public void Islinkurlsafe_rejects_open_bracket()
    {
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("https://example.com/a[b"));
    }

    [Fact]
    public void Islinkurlsafe_rejects_close_bracket()
    {
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("https://example.com/a]b"));
    }

    [Fact]
    public void Islinkurlsafe_rejects_markup()
    {
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("[red]not a url[/]"));
    }

    [Fact]
    public void FormatShortLink_uses_short_label_when_osc8_links_supported_and_url_safe()
    {
        var console = new TestConsole();
        console.Profile.Capabilities.Links = true;
        AnsiConsole.Console = console;

        var result = UiFormattingUtility.FormatShortLink("https://sp-mod.com/mod/123/cool-mod", "Open Forge page");

        Assert.Equal("[link=https://sp-mod.com/mod/123/cool-mod]Open Forge page[/]", result);
    }

    [Fact]
    public void FormatShortLink_falls_back_to_escaped_url_when_osc8_links_unsupported_or_url_unsafe()
    {
        var console = new TestConsole();
        console.Profile.Capabilities.Links = false;
        AnsiConsole.Console = console;

        var noLinksResult = UiFormattingUtility.FormatShortLink(
            "https://sp-mod.com/mod/123/cool-mod",
            "Open Forge page"
        );
        Assert.Equal("[link]https://sp-mod.com/mod/123/cool-mod[/]", noLinksResult);

        console.Profile.Capabilities.Links = true;
        var unsafeUrlResult = UiFormattingUtility.FormatShortLink("https://example.com/a[b]c", "Download archive");
        Assert.Equal("[link]https://example.com/a[[b]]c[/]", unsafeUrlResult);
    }

    [Fact]
    public void IsLinkUrlSafe_and_FormatShortLink_reject_whitespace_freetext_and_non_http_schemes_without_crashing()
    {
        Assert.True(UiFormattingUtility.IsLinkUrlSafe("http://example.com/mod"));
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("https://example.com/my mod"));
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("https://example.com/mod\tpath"));
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("See Discord"));
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("javascript:alert(1)"));
        Assert.False(UiFormattingUtility.IsLinkUrlSafe("file:///C:/SPT/mod.zip"));

        var console = new TestConsole();
        console.Profile.Capabilities.Links = true;
        AnsiConsole.Console = console;

        var freeTextMarkup = UiFormattingUtility.FormatShortLink("See Discord", "Open issue tracker");
        Assert.Equal("[link]See Discord[/]", freeTextMarkup);
        console.MarkupLine(freeTextMarkup);

        var spacedUrlMarkup = UiFormattingUtility.FormatShortLink("https://example.com/my mod", "Download archive");
        Assert.Equal("[link]https://example.com/my mod[/]", spacedUrlMarkup);
        console.MarkupLine(spacedUrlMarkup);

        Assert.Contains("See Discord", console.Output);
        Assert.Contains("https://example.com/my mod", console.Output);
    }
}
