using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Commands;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Utils;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Spectre.Console.Testing;
using Xunit;

namespace CheckModsExtended.Tests.Commands;

[Collection("Sequential")]
public class IgnoreAddCommandTests
{
    private sealed class FakeIgnoreService : IIgnoreService
    {
        public bool AddCalled { get; private set; }
        public bool ReturnValue { get; set; } = true;

        public Task<bool> AddIgnoreAsync(
            int apiModId,
            string localVersion,
            string latestVersion,
            CancellationToken cancellationToken = default
        )
        {
            return AddIgnoreAsync(apiModId, localVersion, latestVersion, null, null, cancellationToken);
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
            AddCalled = true;
            return Task.FromResult(ReturnValue);
        }

        public System.Collections.Generic.IReadOnlyList<CheckModsExtended.Models.IgnoredUpdate> StoredIgnores { get; set; } =
        [];

        public Task<System.Collections.Generic.IReadOnlyList<CheckModsExtended.Models.IgnoredUpdate>> GetIgnoresAsync(
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(StoredIgnores);
        }

        public Task<int> RemoveIgnoreAsync(int apiModId, CancellationToken cancellationToken = default)
        {
            throw new System.NotImplementedException();
        }
    }

    [Fact]
    public async Task ExecuteAsync_WhenAdded_ExecutesCorrectly()
    {
        var fakeService = new FakeIgnoreService { ReturnValue = true };
        var fakeReporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<IIgnoreService>(fakeService);
        services.AddSingleton<IModCheckReporter>(fakeReporter);
        var app = new CommandApp<IgnoreAddCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));
        var exitCode = await app.RunAsync(new[] { "1", "1.0", "2.0" });

        Assert.Equal(0, exitCode);
        Assert.True(fakeService.AddCalled);
    }

    [Fact]
    public async Task ExecuteAsync_with_json_and_csv_formats_outputs_structured_payloads()
    {
        var fakeService = new FakeIgnoreService { ReturnValue = true };
        var fakeReporter = new FakeModCheckReporter();
        var runtimeConfig = new CheckModsExtended.Configuration.RuntimeConfig();

        var services = new ServiceCollection();
        services.AddSingleton<IIgnoreService>(fakeService);
        services.AddSingleton<IModCheckReporter>(fakeReporter);
        services.AddSingleton(runtimeConfig);
        var app = new CommandApp<IgnoreAddCommand>(new TypeRegistrar(services));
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
            var jsonExit = await app.RunAsync(new[] { "42", "1.0.0", "2.0.0", "--name", "MyMod", "-f", "json" });
            Assert.Equal(0, jsonExit);
            using var doc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
            Assert.Equal(42, doc.RootElement.GetProperty("apiModId").GetInt32());
            Assert.Equal("MyMod", doc.RootElement.GetProperty("name").GetString());
            Assert.True(doc.RootElement.GetProperty("added").GetBoolean());

            sw.GetStringBuilder().Clear();
            var csvExit = await app.RunAsync(new[] { "42", "1.0.0", "2.0.0", "--name", "MyMod", "-f", "csv" });
            Assert.Equal(0, csvExit);
            var lines = sw.ToString().Split(["\r\n", "\n"], System.StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("ApiModId,Name,LocalVersion,IgnoredLatestVersion,Added,AlreadyIgnored,Message", lines[0]);
            Assert.StartsWith("42,MyMod,1.0.0,2.0.0,true,false,", lines[1], System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            System.Console.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task ExecuteAsync_with_invalid_id_or_blank_versions_returns_error_without_calling_service()
    {
        var fakeService = new FakeIgnoreService { ReturnValue = true };
        var fakeReporter = new FakeModCheckReporter();

        var services = new ServiceCollection();
        services.AddSingleton<IIgnoreService>(fakeService);
        services.AddSingleton<IModCheckReporter>(fakeReporter);
        var app = new CommandApp<IgnoreAddCommand>(new TypeRegistrar(services));
        app.Configure(config => config.ConfigureConsole(new TestConsole()));

        var invalidIdExit = await app.RunAsync(new[] { "0", "1.0.0", "2.0.0" });
        var blankVersionExit = await app.RunAsync(new[] { "42", "   ", "2.0.0" });

        Assert.Equal(ExitCodes.Error, invalidIdExit);
        Assert.Equal(ExitCodes.Error, blankVersionExit);
        Assert.False(fakeService.AddCalled);
    }
}
