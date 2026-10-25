using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using SemanticVersioning;
using Xunit;
using Version = SemanticVersioning.Version;

namespace CheckModsExtended.Tests.Services.Web;

/// <summary>
/// Integration tests for system endpoints: path switching, diagnostic export, and maintenance cleanup.
/// </summary>
[Collection("Sequential")]
public sealed class SystemEndpointsTests
{
    private static Mod CreateTestMod(string guid = "test.mod.guid")
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = guid,
                LocalName = "Test Mod",
                FilePath = "user/mods/test",
                IsServerMod = true,
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Status = ModStatus.Verified,
        };
    }

    [Fact]
    public async Task Set_spt_path_with_valid_directory_switches_path_and_resets_state()
    {
        var tempDir = Directory.CreateTempSubdirectory("spt-test-valid-");
        try
        {
            var fakeSptInstall = new FakeSptInstallationService { ValidatedVersion = new Version(3, 9, 0) };
            var fakeCacheManager = new FakeCacheManager();
            var fakePluginCache = new FakePluginScanCache();
            var pendingState = new PendingScanState();
            var cmdArgs = new CommandLineArgs(["C:/initial/spt/path"]);
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            pendingState.UpdateState([CreateTestMod()], []);

            var runTask = WebManagerHost.RunAsync(
                cmdArgs.Args,
                cts.Token,
                services =>
                {
                    services.AddSingleton(cmdArgs);
                    services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                    services.AddSingleton<ICacheManager>(fakeCacheManager);
                    services.AddSingleton<IPluginScanCache>(fakePluginCache);
                    services.AddSingleton<IPendingScanState>(pendingState);
                    services.AddSingleton<IBrowserLauncher>(launcher);
                }
            );

            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var request = new SetSptPathRequest(tempDir.FullName);
            var response = await client.PostAsJsonAsync(
                $"{url}/api/system/path",
                request,
                CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
            );

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var result = await response.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.SetSptPathResponse
            );

            Assert.NotNull(result);
            Assert.Equal(Path.GetFullPath(tempDir.FullName), result.SptPath);
            Assert.Equal("3.9.0", result.SptVersion);
            Assert.True(result.Valid);

            Assert.Equal([Path.GetFullPath(tempDir.FullName)], cmdArgs.Args);
            Assert.True(fakePluginCache.ClearCallCount > 0);
            Assert.True(fakeCacheManager.ClearCallCount > 0);
            Assert.Empty(pendingState.Mods);

            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
        finally
        {
            if (Directory.Exists(tempDir.FullName))
            {
                Directory.Delete(tempDir.FullName, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Set_spt_path_with_nonexistent_directory_returns_bad_request()
    {
        var fakeSptInstall = new FakeSptInstallationService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new SetSptPathRequest("Z:/nonexistent/path/for/test/12345");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/system/path",
            request,
            CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.NotEmpty(error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Set_spt_path_with_empty_path_returns_bad_request()
    {
        var fakeSptInstall = new FakeSptInstallationService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new SetSptPathRequest("   ");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/system/path",
            request,
            CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Set_spt_path_with_unc_path_returns_bad_request()
    {
        var fakeSptInstall = new FakeSptInstallationService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new SetSptPathRequest(@"\\remote-server\spt\install");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/system/path",
            request,
            CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.NotEmpty(error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Set_spt_path_with_relative_traversal_path_returns_bad_request()
    {
        var fakeSptInstall = new FakeSptInstallationService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new SetSptPathRequest(@"C:\games\spt\..\traversal");
        var response = await client.PostAsJsonAsync(
            $"{url}/api/system/path",
            request,
            CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.NotEmpty(error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Set_spt_path_with_invalid_spt_installation_returns_bad_request()
    {
        var tempDir = Directory.CreateTempSubdirectory("spt-test-invalid-");
        try
        {
            var fakeSptInstall = new FakeSptInstallationService { ValidatedVersion = null };
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [],
                cts.Token,
                services =>
                {
                    services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                    services.AddSingleton<IBrowserLauncher>(launcher);
                }
            );

            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var request = new SetSptPathRequest(tempDir.FullName);
            var response = await client.PostAsJsonAsync(
                $"{url}/api/system/path",
                request,
                CheckModsExtendedJsonSerializerContext.Default.SetSptPathRequest
            );

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var error = await response.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
            );

            Assert.NotNull(error);
            Assert.Equal("The specified directory is not a valid SPT installation.", error.Error);

            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
        finally
        {
            if (Directory.Exists(tempDir.FullName))
            {
                Directory.Delete(tempDir.FullName, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Export_diag_when_logs_exported_returns_ok_with_bundle_info()
    {
        var fakeDiag = new FakeDiagnosticService { ArchivePath = "C:/logs/diag-export.zip" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IDiagnosticService>(fakeDiag);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsync($"{url}/api/system/diag", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.DiagExportResponse
        );

        Assert.NotNull(result);
        Assert.Equal("C:/logs/diag-export.zip", result.ArchivePath);
        Assert.Contains("C:/logs/diag-export.zip", result.Message);
        Assert.True(fakeDiag.WasExportCalled);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Export_diag_when_no_logs_returns_bad_request()
    {
        var fakeDiag = new FakeDiagnosticService { ArchivePath = null };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IDiagnosticService>(fakeDiag);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsync($"{url}/api/system/diag", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.NotEmpty(error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Clean_app_data_succeeds_clears_caches_and_returns_ok()
    {
        var fakeMaintenance = new FakeMaintenanceService { CleanResult = true };
        var fakeCacheManager = new FakeCacheManager();
        var fakePluginCache = new FakePluginScanCache();
        var pendingState = new PendingScanState();
        pendingState.UpdateState([CreateTestMod()], []);

        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IMaintenanceService>(fakeMaintenance);
                services.AddSingleton<ICacheManager>(fakeCacheManager);
                services.AddSingleton<IPluginScanCache>(fakePluginCache);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsync($"{url}/api/system/clean", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.MessageResponse
        );

        Assert.NotNull(result);
        Assert.Equal("Application cache and state cleared.", result.Message);
        Assert.True(fakeMaintenance.WasCleanCalled);
        Assert.True(fakePluginCache.ClearCallCount > 0);
        Assert.True(fakeCacheManager.ClearCallCount > 0);
        Assert.Empty(pendingState.Mods);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Clean_app_data_when_service_returns_false_returns_bad_request()
    {
        var fakeMaintenance = new FakeMaintenanceService { CleanResult = false };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IMaintenanceService>(fakeMaintenance);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsync($"{url}/api/system/clean", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.ErrorResponse
        );

        Assert.NotNull(error);
        Assert.NotEmpty(error.Error);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Status_endpoint_returns_resolved_spt_path()
    {
        var tempDir = Directory.CreateTempSubdirectory("spt-status-test-");
        try
        {
            var fakeSptInstall = new FakeSptInstallationService { ValidatedVersion = new Version(3, 9, 0) };
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [tempDir.FullName],
                cts.Token,
                services =>
                {
                    services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                    services.AddSingleton<IBrowserLauncher>(launcher);
                }
            );

            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.GetAsync($"{url}/api/status");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var result = await response.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.StatusResponse
            );

            Assert.NotNull(result);
            Assert.Equal("running", result.Status);
            Assert.Equal("3.9.0", result.SptVersion);
            Assert.Equal(tempDir.FullName, result.SptPath);

            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
        finally
        {
            if (Directory.Exists(tempDir.FullName))
            {
                Directory.Delete(tempDir.FullName, recursive: true);
            }
        }
    }

    private sealed class FakeDiagnosticService : IDiagnosticService
    {
        public string? ArchivePath { get; set; }
        public bool WasExportCalled { get; private set; }

        public Task<string?> ExportLogsAsync(CancellationToken cancellationToken = default)
        {
            WasExportCalled = true;
            return Task.FromResult(ArchivePath);
        }
    }

    private sealed class FakeMaintenanceService : IMaintenanceService
    {
        public bool CleanResult { get; set; } = true;
        public bool WasCleanCalled { get; private set; }

        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            WasCleanCalled = true;
            return Task.FromResult(CleanResult);
        }
    }
}
