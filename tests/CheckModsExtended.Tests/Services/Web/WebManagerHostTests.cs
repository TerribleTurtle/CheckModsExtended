using System;
using System.Linq;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

public class WebManagerHostTests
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
}
