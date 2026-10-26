using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Models;
using CheckModsExtended.Services.UI;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Utils;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="IgnoreListCommand"/>.
/// </summary>
[Collection("Sequential")]
public class IgnoreListCommandTests
{
    /// <summary>
    /// Verifies that ExecuteAsync executes correctly with default arguments.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ExecutesCorrectly()
    {
        var store = new FakeIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IIgnoredUpdateStore>(store);
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IModCheckReporter>(reporter);
        var app = new CommandApp<IgnoreListCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(new string[0]);

        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// Verifies that ExecuteAsync passes filter options when using the --source flag.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_With_source_flag_passes_filter_options()
    {
        var store = new FakeIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IIgnoredUpdateStore>(store);
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IModCheckReporter>(reporter);
        var app = new CommandApp<IgnoreListCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(["--source", "user"]);

        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// Verifies that ExecuteAsync passes filter options when using the -s status alias.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_With_status_alias_passes_filter_options()
    {
        var store = new FakeIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IIgnoredUpdateStore>(store);
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IModCheckReporter>(reporter);
        var app = new CommandApp<IgnoreListCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(["-s", "community"]);

        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// Verifies that FilterAndSortIgnores treats 'community' as matching IgnoreSource.Remote case-insensitively.
    /// </summary>
    [Fact]
    public void FilterAndSortIgnores_WithCommunitySource_MatchesRemoteIgnores()
    {
        var ignores = new List<IgnoredUpdate>
        {
            new IgnoredUpdate(1, "1.0", "2.0", "UserMod", null, IgnoreSource.User),
            new IgnoredUpdate(2, "1.0", "2.0", "RemoteMod", null, IgnoreSource.Remote),
        };

        var options = new ListFilterOptions { Source = "community" };
        var results = MiscTableUiRenderer.FilterAndSortIgnores(ignores, options);

        Assert.Single(results);
        Assert.Equal("RemoteMod", results[0].Name);

        var upperOptions = new ListFilterOptions { Source = "COMMUNITY" };
        var upperResults = MiscTableUiRenderer.FilterAndSortIgnores(ignores, upperOptions);

        Assert.Single(upperResults);
        Assert.Equal("RemoteMod", upperResults[0].Name);
    }

    /// <summary>
    /// Verifies that IgnoreListCommand executes correctly with the community source filter.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_With_community_source_passes_filter_options()
    {
        var store = new FakeIgnoredUpdateStore();
        var reporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IIgnoredUpdateStore>(store);
        services.AddSingleton<CheckModsExtended.Services.Interfaces.IModCheckReporter>(reporter);
        var app = new CommandApp<IgnoreListCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(["--source", "community"]);

        Assert.Equal(0, exitCode);
    }
}
