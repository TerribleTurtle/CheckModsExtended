using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Utils;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

[Collection("Sequential")]
public class IgnoreRemoveCommandTests
{
    private sealed class FakeIgnoreService : IIgnoreService
    {
        public bool RemoveCalled { get; private set; }
        public int ReturnValue { get; set; } = 1;

        public Task<bool> AddIgnoreAsync(
            int apiModId,
            string localVersion,
            string latestVersion,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(false);
        }

        public Task<bool> AddIgnoreAsync(
            int apiModId,
            string localVersion,
            string latestVersion,
            string? name,
            string? guid = null,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(false);
        }

        public Task<IReadOnlyList<IgnoredUpdate>> GetIgnoresAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<IgnoredUpdate>>([]);
        }

        public Task<int> RemoveIgnoreAsync(int apiModId, CancellationToken cancellationToken = default)
        {
            RemoveCalled = true;
            return Task.FromResult(ReturnValue);
        }
    }

    [Fact]
    public async Task ExecuteAsync_ExecutesCorrectly()
    {
        var fakeService = new FakeIgnoreService { ReturnValue = 1 };
        var fakeReporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<IIgnoreService>(fakeService);
        services.AddSingleton<IModCheckReporter>(fakeReporter);
        var app = new CommandApp<IgnoreRemoveCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(new[] { "1" });

        Assert.Equal(0, exitCode);
        Assert.True(fakeService.RemoveCalled);
    }

    [Fact]
    public async Task ExecuteAsync_with_json_and_csv_formats_outputs_structured_payloads()
    {
        var fakeService = new FakeIgnoreService { ReturnValue = 2 };
        var fakeReporter = new FakeModCheckReporter();
        var runtimeConfig = new CheckModsExtended.Configuration.RuntimeConfig();

        var services = new ServiceCollection();
        services.AddSingleton<IIgnoreService>(fakeService);
        services.AddSingleton<IModCheckReporter>(fakeReporter);
        services.AddSingleton(runtimeConfig);
        var app = new CommandApp<IgnoreRemoveCommand>(new TypeRegistrar(services));
        app.Configure(config =>
        {
            config.SetInterceptor(new CheckModsInterceptor(runtimeConfig));
            config.ConfigureConsole(new TestConsole());
        });

        var originalOut = System.Console.Out;
        var sw = new System.IO.StringWriter();
        System.Console.SetOut(sw);

        try
        {
            var jsonExit = await app.RunAsync(new[] { "42", "-f", "json" });
            Assert.Equal(0, jsonExit);
            using var doc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
            Assert.Equal(42, doc.RootElement.GetProperty("apiModId").GetInt32());
            Assert.Equal(2, doc.RootElement.GetProperty("removedCount").GetInt32());

            sw.GetStringBuilder().Clear();
            var csvExit = await app.RunAsync(new[] { "42", "-f", "csv" });
            Assert.Equal(0, csvExit);
            var lines = sw.ToString().Split(["\r\n", "\n"], System.StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("ApiModId,RemovedCount,Message", lines[0]);
            Assert.StartsWith("42,2,", lines[1], System.StringComparison.Ordinal);
        }
        finally
        {
            System.Console.SetOut(originalOut);
        }
    }
}
