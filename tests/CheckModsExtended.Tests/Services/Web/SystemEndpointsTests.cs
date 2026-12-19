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
            var fakeUpdateCheck = new FakeUpdateCheckService();
            var fakeCacheManager = new FakeCacheManager();
            var fakePluginCache = new FakePluginScanCache();
            var pendingState = new PendingScanState();
            var cmdArgs = new CommandLineArgs(["C:/initial/spt/path"]);
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            pendingState.UpdateState([CreateTestMod()], []);

            var runTask = WebManagerHost.RunAsync(
                ["C:/initial/spt/path"],
                cts.Token,
                services =>
                {
                    services.AddSingleton(cmdArgs);
                    services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                    services.AddSingleton<IUpdateCheckService>(fakeUpdateCheck);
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

            Assert.Equal(["C:/initial/spt/path"], cmdArgs.Args);
            Assert.Equal(Path.GetFullPath(tempDir.FullName), pendingState.ActiveSptPath);
            Assert.True(fakePluginCache.ClearCallCount > 0);
            Assert.True(fakeCacheManager.ClearCallCount > 0);
            Assert.Empty(pendingState.Mods);

            var statusResponse = await client.GetAsync($"{url}/api/status");
            Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
            var status = await statusResponse.Content.ReadFromJsonAsync(
                CheckModsExtendedJsonSerializerContext.Default.StatusResponse
            );
            Assert.NotNull(status);
            Assert.Equal(Path.GetFullPath(tempDir.FullName), status.SptPath);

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
            var fakeUpdateCheck = new FakeUpdateCheckService();
            var launcher = new TestBrowserLauncher();
            using var cts = new CancellationTokenSource();

            var runTask = WebManagerHost.RunAsync(
                [tempDir.FullName],
                cts.Token,
                services =>
                {
                    services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                    services.AddSingleton<IUpdateCheckService>(fakeUpdateCheck);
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

    [Fact]
    public async Task Browse_directory_endpoint_is_not_mapped()
    {
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.GetAsync($"{url}/api/system/browse");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Pick_folder_endpoint_when_folder_selected_returns_selected_path()
    {
        var fakePicker = new FakeFolderPickerService { SelectedPath = @"D:\Games\SPT", Supported = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IFolderPickerService>(fakePicker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsJsonAsync(
            $"{url}/api/system/pick-folder",
            new PickFolderRequest(@"C:\Games"),
            CheckModsExtendedJsonSerializerContext.Default.PickFolderRequest
        );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.PickFolderResponse
        );

        Assert.NotNull(result);
        Assert.False(result.Cancelled);
        Assert.True(result.Supported);
        Assert.Equal(@"D:\Games\SPT", result.Path);
        Assert.Equal(@"C:\Games", fakePicker.LastInitialDirectory);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Pick_folder_endpoint_when_cancelled_returns_cancelled_true()
    {
        var fakePicker = new FakeFolderPickerService { SelectedPath = null, Supported = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IFolderPickerService>(fakePicker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var response = await client.PostAsync($"{url}/api/system/pick-folder", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync(
            CheckModsExtendedJsonSerializerContext.Default.PickFolderResponse
        );

        Assert.NotNull(result);
        Assert.True(result.Cancelled);
        Assert.True(result.Supported);
        Assert.Null(result.Path);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Download_diagnostics_streams_zip_and_deletes_temp_archive()
    {
        var tempZip = Path.Combine(Path.GetTempPath(), "cme_diag_dl_" + Guid.NewGuid().ToString("N") + ".zip");
        await File.WriteAllBytesAsync(
            tempZip,
            [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]
        );
        var fakeDiag = new FakeDiagnosticService { ArchivePath = tempZip };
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

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.GetAsync($"{url}/api/system/diag/download");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal(22, bytes.Length);
            Assert.False(File.Exists(tempZip));
            Assert.Equal(Path.GetTempPath(), fakeDiag.LastDestinationPath);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
            if (File.Exists(tempZip))
            {
                File.Delete(tempZip);
            }
        }
    }

    [Fact]
    public async Task Export_diagnostics_when_move_fails_cleans_up_orphaned_source_zip()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "cme_diag_fail_" + Guid.NewGuid().ToString("N"));
        var appDataDir = Path.Combine(tempDir, "AppData");
        var logsDir = Path.Combine(appDataDir, "logs");
        Directory.CreateDirectory(logsDir);
        await File.WriteAllTextAsync(Path.Combine(logsDir, "app.log"), "diagnostic log entry");

        var destZipCollision = Path.Combine(tempDir, "dest", "diag.zip");
        Directory.CreateDirectory(destZipCollision); // Directory colliding with target .zip file path

        var realDiag = new DiagnosticService(
            Microsoft.Extensions.Options.Options.Create(new AppPaths { AppDataDirectory = appDataDir }),
            Microsoft.Extensions.Options.Options.Create(new LoggingOptions()),
            new CheckModsExtended.Utils.FileSystem()
        );
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IDiagnosticService>(realDiag);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/system/diag",
                new DiagExportRequest(destZipCollision),
                CheckModsExtendedJsonSerializerContext.Default.DiagExportRequest
            );
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True(Directory.Exists(destZipCollision));
            Assert.Empty(Directory.GetFiles(tempDir, "*.zip", SearchOption.AllDirectories));
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task Export_diagnostics_delegates_custom_destination_and_handles_malformed_json()
    {
        var fakeDiag = new FakeDiagnosticService { ArchivePath = "C:/custom/diag-export.zip" };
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

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var customDest = Path.Combine(Path.GetTempPath(), "cme-custom-diag");
            var response = await client.PostAsJsonAsync(
                $"{url}/api/system/diag",
                new DiagExportRequest(customDest),
                CheckModsExtendedJsonSerializerContext.Default.DiagExportRequest
            );
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(Path.GetFullPath(customDest), fakeDiag.LastDestinationPath);

            var malformedResp = await client.PostAsync(
                $"{url}/api/system/diag",
                new StringContent("{not-valid-json", System.Text.Encoding.UTF8, "application/json")
            );
            Assert.Equal(HttpStatusCode.OK, malformedResp.StatusCode);
            Assert.Null(fakeDiag.LastDestinationPath);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Settings_endpoints_get_post_and_reject_oversized_payload()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        fakeFs.Files["appsettings.json"] = System.Text.Encoding.UTF8.GetBytes(
            "{\"LoggingOptions\":{\"LogLevel\":\"Info\"}}"
        );
        var settingsService = new SettingsService(fakeFs);
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISettingsService>(settingsService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var getResp = await client.GetAsync($"{url}/api/settings");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            Assert.Contains("LogLevel", await getResp.Content.ReadAsStringAsync());

            var postResp = await client.PostAsync(
                $"{url}/api/settings",
                new StringContent(
                    "{\"LoggingOptions\":{\"LogLevel\":\"Debug\"}}",
                    System.Text.Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);

            var oversized = "{\"k\":\"" + new string('a', 70000) + "\"}";
            var bigResp = await client.PostAsync(
                $"{url}/api/settings",
                new StringContent(oversized, System.Text.Encoding.UTF8, "application/json")
            );
            Assert.Equal(HttpStatusCode.BadRequest, bigResp.StatusCode);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    private sealed class FakeFolderPickerService : IFolderPickerService
    {
        public string? SelectedPath { get; set; }
        public bool Supported { get; set; } = true;
        public string? LastInitialDirectory { get; private set; }

        public bool IsNativeDialogSupported
        {
            get { return Supported; }
        }

        public Task<string?> PickFolderAsync(
            string? initialDirectory = null,
            CancellationToken cancellationToken = default
        )
        {
            LastInitialDirectory = initialDirectory;
            return Task.FromResult(SelectedPath);
        }
    }

    private sealed class FakeDiagnosticService : IDiagnosticService
    {
        public string? ArchivePath { get; set; }
        public bool WasExportCalled { get; private set; }
        public string? LastDestinationPath { get; private set; }

        public Task<string?> ExportLogsAsync(
            string? destinationPath = null,
            CancellationToken cancellationToken = default
        )
        {
            WasExportCalled = true;
            LastDestinationPath = destinationPath;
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

    [Fact]
    public async Task Clean_app_data_clears_store_caches_after_disk_deletion_preventing_stale_reload()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var appData = Path.Combine(Path.GetTempPath(), "cme_clean_race_" + Guid.NewGuid().ToString("N"));
        fakeFs.CreateDirectory(appData);
        var appPaths = Microsoft.Extensions.Options.Options.Create(new AppPaths { AppDataDirectory = appData });
        var ignoredStore = new IgnoredUpdateStore(
            Microsoft.Extensions.Options.Options.Create(new IgnoredUpdateOptions()),
            appPaths,
            fakeFs
        );
        var confirmedStore = new ConfirmedMatchStore(
            fakeFs,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmedMatchStore>.Instance,
            appPaths
        );

        await ignoredStore.SaveAsync([new IgnoredUpdate(42, "1.0.0", "2.0.0", Name: "RaceMod")]);
        await confirmedStore.SaveConfirmationAsync("com.race.mod", 42);

        // Simulate a concurrent reader hydrating both store caches mid-CleanAppDataAsync right before files vanish
        var racingMaintenance = new RacingCleanMaintenanceService(async ct =>
        {
            _ = await ignoredStore.LoadAsync(ct);
            _ = await confirmedStore.LoadAsync(ct);
            foreach (var file in fakeFs.GetFiles(appData, "*", SearchOption.AllDirectories))
            {
                fakeFs.DeleteFile(file);
            }
            return true;
        });

        var app = WebManagerHost.BuildApp(
            ["--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IMaintenanceService>(racingMaintenance);
                services.AddSingleton<IIgnoredUpdateStore>(ignoredStore);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var resp = await client.PostAsync("/api/system/clean", null);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            Assert.Empty(await ignoredStore.LoadAsync());
            Assert.Empty(await confirmedStore.LoadAsync());
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class RacingCleanMaintenanceService(Func<CancellationToken, Task<bool>> onClean)
        : IMaintenanceService
    {
        public Task<bool> CleanAppDataAsync(CancellationToken cancellationToken = default)
        {
            return onClean(cancellationToken);
        }
    }

    [Fact]
    public async Task Export_diagnostics_sets_exact_directory_for_system_open_without_allowing_child_directories()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "cme_diag_exact_" + Guid.NewGuid().ToString("N"));
        var diagDir = Path.Combine(tempRoot, "Exports");
        var childSecretDir = Path.Combine(diagDir, "NestedSubfolder");
        Directory.CreateDirectory(childSecretDir);

        var exportedZip = Path.Combine(diagDir, "CheckMods-Diagnostics.zip");
        var fakeDiag = new FakeDiagnosticService { ArchivePath = exportedZip };
        var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var app = WebManagerHost.BuildApp(
            ["--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IDiagnosticService>(fakeDiag);
                services.AddSingleton<IInitializationService>(fakeInit);
                services.AddSingleton<IBrowserLauncher>(new TestBrowserLauncher());
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var diagResp = await client.PostAsJsonAsync(
                "/api/system/diag",
                new DiagExportRequest(exportedZip),
                CheckModsExtendedJsonSerializerContext.Default.DiagExportRequest
            );
            Assert.Equal(HttpStatusCode.OK, diagResp.StatusCode);

            var exactOpenResp = await client.PostAsJsonAsync("/api/system/open", new OpenSystemRequest(diagDir));
            Assert.Equal(HttpStatusCode.OK, exactOpenResp.StatusCode);

            var childOpenResp = await client.PostAsJsonAsync("/api/system/open", new OpenSystemRequest(childSecretDir));
            Assert.Equal(HttpStatusCode.BadRequest, childOpenResp.StatusCode);
        }
        finally
        {
            SystemEndpoints.LastExportedDiagnosticsDirectory = null;
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }
}
