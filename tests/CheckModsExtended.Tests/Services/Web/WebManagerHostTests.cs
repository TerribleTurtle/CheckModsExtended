using System;
using System.Linq;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

public sealed class WebManagerHostTests
{
    [Fact]
    public void build_app_creates_app_with_headless_config()
    {
        var args = Array.Empty<string>();

        var app = WebManagerHost.BuildApp(args);

        var config = app.Services.GetRequiredService<RuntimeConfig>();
        Assert.True(config.IsHeadless);
        Assert.False(config.IsVerbose);
        Assert.False(config.IsDebug);
    }

    [Fact]
    public void build_app_sets_verbose_and_debug_from_args()
    {
        var args = new[] { "-v", "--debug" };

        var app = WebManagerHost.BuildApp(args);

        var config = app.Services.GetRequiredService<RuntimeConfig>();
        Assert.True(config.IsHeadless);
        Assert.True(config.IsVerbose);
        Assert.True(config.IsDebug);
    }

    [Fact]
    public void build_app_strips_flag_arguments_from_command_line_args()
    {
        var args = new[] { "C:\\SPT", "--from-cli", "-v", "--debug" };

        var app = WebManagerHost.BuildApp(args);

        var cmdArgs = app.Services.GetRequiredService<CommandLineArgs>();
        Assert.Equal(new[] { "C:\\SPT" }, cmdArgs.Args);
    }

    [Fact]
    public void build_app_from_cli_strips_cli_flag_values_from_positional_spt_path()
    {
        var args = new[] { "-t", "server", "--fail-on", "outdated", "-f", "table", @"C:\Games\SPT", "--from-cli" };

        var app = WebManagerHost.BuildApp(args);

        var cmdArgs = app.Services.GetRequiredService<CommandLineArgs>();
        Assert.Equal(new[] { @"C:\Games\SPT" }, cmdArgs.Args);
    }

    [Fact]
    public void build_app_accepts_short_equals_switches_without_throwing_format_exception()
    {
        var args = new[] { "-t=server", @"C:\Games\SPT", "--from-cli" };

        var app = WebManagerHost.BuildApp(args);

        var cmdArgs = app.Services.GetRequiredService<CommandLineArgs>();
        Assert.Equal(new[] { @"C:\Games\SPT" }, cmdArgs.Args);
    }

    [Fact]
    public void is_allowed_origin_enforces_scheme_and_port_matching_including_default_ports()
    {
        var httpLoopbackDefault = new Microsoft.AspNetCore.Http.HostString("localhost");
        Assert.True(
            WebManagerHost.IsAllowedOrigin(
                new Uri("http://localhost"),
                "http",
                httpLoopbackDefault,
                isLoopbackBinding: true
            )
        );
        Assert.True(
            WebManagerHost.IsAllowedOrigin(
                new Uri("http://127.0.0.1:80"),
                "http",
                httpLoopbackDefault,
                isLoopbackBinding: true
            )
        );
        Assert.False(
            WebManagerHost.IsAllowedOrigin(
                new Uri("https://localhost"),
                "http",
                httpLoopbackDefault,
                isLoopbackBinding: true
            )
        );

        var loopbackPort = new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 37194);
        Assert.True(
            WebManagerHost.IsAllowedOrigin(
                new Uri("http://localhost:37194"),
                "http",
                loopbackPort,
                isLoopbackBinding: true
            )
        );
        Assert.False(
            WebManagerHost.IsAllowedOrigin(
                new Uri("http://localhost:8080"),
                "http",
                loopbackPort,
                isLoopbackBinding: true
            )
        );

        var lanHost = new Microsoft.AspNetCore.Http.HostString("192.168.1.50", 37194);
        Assert.True(
            WebManagerHost.IsAllowedOrigin(
                new Uri("http://192.168.1.50:37194"),
                "http",
                lanHost,
                isLoopbackBinding: false
            )
        );
        Assert.False(
            WebManagerHost.IsAllowedOrigin(
                new Uri("http://192.168.1.50:9999"),
                "http",
                lanHost,
                isLoopbackBinding: false
            )
        );
    }

    [Fact]
    public void build_startup_url_forwards_non_all_type_filter_in_space_and_equals_forms()
    {
        var baseUrl = "http://127.0.0.1:37194";

        Assert.Equal(baseUrl, WebManagerHost.BuildStartupUrl(baseUrl, []));
        Assert.Equal(baseUrl, WebManagerHost.BuildStartupUrl(baseUrl, ["-t", "all"]));
        Assert.Equal(baseUrl, WebManagerHost.BuildStartupUrl(baseUrl, ["--type=all"]));
        Assert.Equal("http://127.0.0.1:37194?type=server", WebManagerHost.BuildStartupUrl(baseUrl, ["-t", "server"]));
        Assert.Equal(
            "http://127.0.0.1:37194?type=client",
            WebManagerHost.BuildStartupUrl(baseUrl, ["--type", "CLIENT"])
        );
        Assert.Equal("http://127.0.0.1:37194?type=server", WebManagerHost.BuildStartupUrl(baseUrl, ["-t=server"]));
        Assert.Equal("http://127.0.0.1:37194?type=client", WebManagerHost.BuildStartupUrl(baseUrl, ["--type=client"]));

        Assert.Equal("http://127.0.0.1:37194?cli=1", WebManagerHost.BuildStartupUrl(baseUrl, ["--from-cli"]));
        Assert.Equal(
            "http://127.0.0.1:37194?cli=1",
            WebManagerHost.BuildStartupUrl(baseUrl, ["-t", "all", "--from-cli"])
        );
        Assert.Equal(
            "http://127.0.0.1:37194?cli=1",
            WebManagerHost.BuildStartupUrl(baseUrl, ["--type=all", "--from-cli"])
        );
        Assert.Equal(
            "http://127.0.0.1:37194?cli=1&type=server",
            WebManagerHost.BuildStartupUrl(baseUrl, ["-t", "server", "--from-cli"])
        );
        Assert.Equal(
            "http://127.0.0.1:37194?cli=1&type=client",
            WebManagerHost.BuildStartupUrl(baseUrl, ["--type", "CLIENT", "--from-cli"])
        );
        Assert.Equal(
            "http://127.0.0.1:37194?cli=1&type=server",
            WebManagerHost.BuildStartupUrl(baseUrl, ["-t=server", "--from-cli"])
        );
        Assert.Equal(
            "http://127.0.0.1:37194?cli=1&type=client",
            WebManagerHost.BuildStartupUrl(baseUrl, ["--type=client", "--from-cli"])
        );
    }
}
