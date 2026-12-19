using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckModsExtended.Tests.Services.Web;

[Collection("Sequential")]
public class WebEndpointsTests
{
    public record OpenSystemRequest(string Target);

    [Fact]
    public async Task Get_Cache_WithValidCache_ReturnsOk()
    {
        var cacheService = new FakeScanCacheService();
        var cacheRecord = new ScanCacheRecord(
            System.TimeProvider.System.GetUtcNow(),
            null,
            new ScanResponse(new List<ModDto>(), null, null)
        );
        await cacheService.SaveCacheAsync(cacheRecord);

        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/cache");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_Cache_WithNoCache_ReturnsNotFound()
    {
        var cacheService = new FakeScanCacheService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/cache");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_cache_when_spt_version_mismatches_active_returns_not_found()
    {
        var cacheService = new FakeScanCacheService();
        var cacheRecord = new ScanCacheRecord(
            System.TimeProvider.System.GetUtcNow(),
            "C:\\SPT",
            new ScanResponse(new List<ModDto>(), null, "3.8.0")
        );
        await cacheService.SaveCacheAsync(cacheRecord);

        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(3, 9, 0) };
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = "C:\\SPT" };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/cache");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_SystemOpen_WithInvalidTarget_ReturnsBadRequest()
    {
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var urlTask = launcher.WaitForUrlAsync();
        if (await Task.WhenAny(runTask, urlTask) == runTask)
        {
            await runTask;
            throw new System.Exception("WebManagerHost exited prematurely.");
        }
        var url = await urlTask;
        using var client = new HttpClient();

        var request = new OpenSystemRequest("|||invalid-target-that-will-throw-win32-exception|||");
        var response = await client.PostAsJsonAsync($"{url}/api/system/open", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_Status_WhenExceptionThrown_ReturnsInternalServerError()
    {
        var sptInstall = new FakeSptInstallationService { ThrowsException = true };
        var updateCheck = new FakeUpdateCheckService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IUpdateCheckService>(updateCheck);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/status");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_Scan_WhenExceptionThrown_ReturnsInternalServerError()
    {
        var orchestrator = new FakeUpdateWorkflowOrchestrator { ShouldThrow = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IUpdateWorkflowOrchestrator>(orchestrator);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.PostAsync($"{url}/api/scan", new StringContent(""));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_Cache_WhenExceptionThrown_ReturnsInternalServerError()
    {
        var cacheService = new FakeScanCacheService { ShouldThrow = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/cache");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_Ignore_WhenExceptionThrown_ReturnsInternalServerError()
    {
        var ignoreService = new FakeIgnoreService { ShouldThrow = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IIgnoreService>(ignoreService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var request = new IgnoreRequest(123, "1.0", "1.1");
        var response = await client.PostAsJsonAsync($"{url}/api/ignore", request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_Ignores_WhenExceptionThrown_ReturnsInternalServerError()
    {
        var ignoreService = new FakeIgnoreService { ShouldThrow = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IIgnoreService>(ignoreService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/ignores");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Delete_Ignore_WhenExceptionThrown_ReturnsInternalServerError()
    {
        var ignoreService = new FakeIgnoreService { ShouldThrow = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IIgnoreService>(ignoreService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.DeleteAsync($"{url}/api/ignore/123");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_Scan_ClearsCacheBeforeRunningPipeline()
    {
        var orchestrator = new FakeUpdateWorkflowOrchestrator();
        var pluginCache = new FakePluginScanCache();
        var cacheManager = new FakeCacheManager();
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IUpdateWorkflowOrchestrator>(orchestrator);
                services.AddSingleton<IPluginScanCache>(pluginCache);
                services.AddSingleton<ICacheManager>(cacheManager);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.PostAsync($"{url}/api/scan", new StringContent(""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, pluginCache.ClearCallCount);
        Assert.Equal(1, cacheManager.ClearCallCount);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_LocalScan_ClearsPluginScanCacheBeforeScanning()
    {
        var pluginCache = new FakePluginScanCache();
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPluginScanCache>(pluginCache);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.GetAsync($"{url}/api/local");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, pluginCache.ClearCallCount);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Get_ScanProgress_ReturnsEventStream()
    {
        var progressTracker = new CheckModsExtended.Services.UI.WebProgressTracker();
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            new string[0],
            cts.Token,
            services =>
            {
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();

        using var client = new HttpClient();

        progressTracker.ReportStatus("Testing");
        progressTracker.ReportProgress(42.5);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/api/scan/progress");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var line = await reader.ReadLineAsync();
        Assert.StartsWith("data: ", line);
        Assert.Contains("Testing", line);
        Assert.Contains("42.5", line);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_scan_preserves_spt_version_and_misplaced_report_in_pending_scan_state()
    {
        var sptVersion = new SemanticVersioning.Version(3, 9, 0);
        var misplacedReport = new MisplacedModReport([], []);
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptVersion = sptVersion,
                MisplacedReport = misplacedReport,
            },
        };
        var pendingState = new PendingScanState();
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IUpdateWorkflowOrchestrator>(orchestrator);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();
        var response = await client.PostAsync($"{url}/api/scan", new StringContent(""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(sptVersion, pendingState.SptVersion);
        Assert.Equal(misplacedReport, pendingState.MisplacedReport);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_SystemOpen_WithValidHttpsUrl_ReturnsOk()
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

        var request = new OpenSystemRequest("https://sp-tarkov.com/mod/123");
        var response = await client.PostAsJsonAsync($"{url}/api/system/open", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Post_SystemOpen_WithExecutableTarget_ReturnsBadRequest()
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

        var exePath = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var request = new OpenSystemRequest(exePath);
        var response = await client.PostAsJsonAsync($"{url}/api/system/open", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Request_WithNonLoopbackHost_ReturnsForbidden()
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

        var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/api/status");
        request.Headers.Host = "evil.com";
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Request_WithNonLoopbackOrigin_ReturnsForbidden()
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

        var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/api/status");
        request.Headers.Add("Origin", "https://evil.com");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task Request_WithLoopbackOrigin_ReturnsOk()
    {
        var updateCheck = new FakeUpdateCheckService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IUpdateCheckService>(updateCheck);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/api/status");
        request.Headers.Add("Origin", url);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    private sealed class CancelingScanCacheService : IScanCacheService
    {
        public Task<ScanCacheRecord?> LoadCacheAsync(CancellationToken cancellationToken = default)
        {
            throw new System.OperationCanceledException();
        }

        public Task SaveCacheAsync(ScanCacheRecord record, CancellationToken cancellationToken = default)
        {
            throw new System.OperationCanceledException();
        }
    }

    [Fact]
    public async Task EndpointFilter_WhenOperationCanceledExceptionThrown_DoesNotReturnInternalServerError()
    {
        var throwingCacheService = new FakeScanCacheService { ShouldThrow = true };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(throwingCacheService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        var url = await launcher.WaitForUrlAsync();
        using var client = new HttpClient();

        // 1. General exception returns 500
        var errorResponse = await client.GetAsync($"{url}/api/cache");
        Assert.Equal(HttpStatusCode.InternalServerError, errorResponse.StatusCode);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }

        // 2. OperationCanceledException does NOT return 500
        var cancelingCacheService = new CancelingScanCacheService();
        var launcher2 = new TestBrowserLauncher();
        using var cts2 = new CancellationTokenSource();
        var runTask2 = WebManagerHost.RunAsync(
            [],
            cts2.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(cancelingCacheService);
                services.AddSingleton<IBrowserLauncher>(launcher2);
            }
        );

        var url2 = await launcher2.WaitForUrlAsync();
        using var client2 = new HttpClient();

        HttpResponseMessage? cancelResponse = null;
        try
        {
            cancelResponse = await client2.GetAsync($"{url2}/api/cache");
        }
        catch (HttpRequestException)
        {
            // Expected when the server aborts the connection due to rethrown OperationCanceledException
        }

        if (cancelResponse != null)
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, cancelResponse.StatusCode);
        }

        cts2.Cancel();
        try
        {
            await runTask2;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task StaticAssets_ServesLocalAlpineBundleAndOfflineIndexHtml()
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

        var urlTask = launcher.WaitForUrlAsync();
        if (await Task.WhenAny(runTask, urlTask) == runTask)
        {
            await runTask;
            throw new System.Exception("WebManagerHost exited prematurely.");
        }

        var url = await urlTask;
        using var client = new HttpClient();

        // 1. Verify index.html (served at root /)
        var indexResponse = await client.GetAsync($"{url}/");
        Assert.Equal(HttpStatusCode.OK, indexResponse.StatusCode);
        var indexHtml = await indexResponse.Content.ReadAsStringAsync();
        Assert.Contains("./js/vendor/alpine.esm.js", indexHtml);
        Assert.DoesNotContain("cdn.jsdelivr.net", indexHtml);
        Assert.DoesNotContain("fonts.googleapis.com", indexHtml);

        // 2. Verify vendor Alpine ESM bundle
        var alpineResponse = await client.GetAsync($"{url}/js/vendor/alpine.esm.js");
        Assert.Equal(HttpStatusCode.OK, alpineResponse.StatusCode);
        var alpineJs = await alpineResponse.Content.ReadAsStringAsync();
        Assert.NotEmpty(alpineJs);
        Assert.Contains("export", alpineJs);

        cts.Cancel();
        try
        {
            await runTask;
        }
        catch (System.OperationCanceledException) { }
    }

    [Fact]
    public async Task BuildApp_WithHostAny_AllowsNonLoopbackHostWithMatchingOrigin_AndRejectsCrossOrigin()
    {
        var cacheService = new FakeScanCacheService();
        var app = WebManagerHost.BuildApp(
            ["/spt", "--host", "0.0.0.0", "--port", "0", "--allowed-hosts", "spt-container.local"],
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
            }
        );

        var cmdArgs = app.Services.GetRequiredService<CommandLineArgs>();
        Assert.Single(cmdArgs.Args);
        Assert.Equal("/spt", cmdArgs.Args[0]);

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var addresses = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses;
            var rawAddress = addresses.First();
            var boundUri = new System.Uri(rawAddress.Replace("0.0.0.0", "127.0.0.1"));

            using var client = new HttpClient { BaseAddress = boundUri };

            // Simulate a container/LAN request with non-loopback Host header and matching Origin
            var validReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
            validReq.Headers.Host = $"spt-container.local:{boundUri.Port}";
            validReq.Headers.Add("Origin", $"http://spt-container.local:{boundUri.Port}");
            var validResp = await client.SendAsync(validReq);
            Assert.Equal(HttpStatusCode.NotFound, validResp.StatusCode);

            // Simulate a cross-origin attack from an external site
            var crossOriginReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
            crossOriginReq.Headers.Host = $"spt-container.local:{boundUri.Port}";
            crossOriginReq.Headers.Add("Origin", "https://evil.example.com");
            var crossOriginResp = await client.SendAsync(crossOriginReq);
            Assert.Equal(HttpStatusCode.Forbidden, crossOriginResp.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task RunAsync_WithNoBrowserFlag_SkipsBrowserLaunch()
    {
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource(System.TimeSpan.FromMilliseconds(600));

        try
        {
            await WebManagerHost.RunAsync(
                ["--port", "0", "--no-browser"],
                cts.Token,
                services =>
                {
                    services.AddSingleton<IBrowserLauncher>(launcher);
                }
            );
        }
        catch (System.OperationCanceledException) { }

        Assert.False(launcher.WaitForUrlAsync().IsCompleted);
    }

    [Fact]
    public async Task GetConfirmedMatches_and_PostConfirm_use_per_path_cache_and_do_not_contaminate_switched_spt_path()
    {
        var cacheService = new FakeScanCacheService();
        var confirmedStore = new FakeConfirmedMatchStore();
        confirmedStore.Matches["guid.b"] = 202;

        // Save SPT_B first, then SPT_A last so non-path LoadCacheAsync returns SPT_A (the wrong install!)
        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                @"C:\SPT_B",
                new ScanResponse(
                    [
                        new ModDto(
                            Id: null,
                            Name: "ModB",
                            LocalName: "ModB",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "Unknown",
                            Status: "PendingConfirmation",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            NeedsConfirmation: true,
                            ConfidenceScore: 95,
                            CandidateApiModId: 202,
                            CandidateApiName: "ModB",
                            LocalGuid: "guid.b"
                        ),
                    ],
                    null,
                    "3.11.0",
                    1
                )
            )
        );

        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                @"C:\SPT_A",
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 101,
                            Name: "ModA",
                            LocalName: "ModA",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "1.0.0",
                            Status: "UpToDate",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            LocalGuid: "guid.a"
                        ),
                    ],
                    null,
                    "3.11.0"
                )
            )
        );

        var pendingState = new PendingScanState();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\SPT_B" };
        var scannerService = new FakeModScannerService { SptVersionToReturn = "3.11.0" };
        var enrichmentService = new FakeModEnrichmentService();
        var updateOrchestrationService = new FakeUpdateOrchestrationService();
        var dependencyService = new FakeModDependencyService();
        var sptInstallationService = new FakeSptInstallationService();
        var compatibilityService = new FakeCompatibilityValidationService();
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [@"C:\SPT_B"],
            cts.Token,
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IModScannerService>(scannerService);
                services.AddSingleton<IModEnrichmentService>(enrichmentService);
                services.AddSingleton<IUpdateOrchestrationService>(updateOrchestrationService);
                services.AddSingleton<IModDependencyService>(dependencyService);
                services.AddSingleton<ISptInstallationService>(sptInstallationService);
                services.AddSingleton<ICompatibilityValidationService>(compatibilityService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var matchesResp = await client.GetAsync($"{url}/api/confirmed-matches");
            Assert.Equal(HttpStatusCode.OK, matchesResp.StatusCode);
            var matches = await matchesResp.Content.ReadFromJsonAsync(
                CheckModsExtended
                    .Configuration
                    .CheckModsExtendedJsonSerializerContext
                    .Default
                    .IReadOnlyListConfirmedMatchDto
            );
            Assert.NotNull(matches);
            Assert.Single(matches);
            Assert.Equal("ModB", matches[0].LocalName);
            Assert.Empty(pendingState.Mods);

            var confirmResp = await client.PostAsJsonAsync(
                $"{url}/api/confirm",
                new ConfirmMatchRequest("guid.b", true),
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ConfirmMatchRequest
            );
            Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task PostIgnore_and_DeleteIgnore_persist_updated_state_to_scan_cache()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.author.ignored",
                LocalName = "IgnoredMod",
                FilePath = @"user\mods\IgnoredMod\package.json",
                IsServerMod = true,
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 555, ApiName = "IgnoredMod" },
            Update = new ModUpdateState { LatestVersion = "2.0.0", UpdateStatus = UpdateStatus.UpdateAvailable },
            Status = ModStatus.Verified,
        };

        var pendingState = new PendingScanState();
        pendingState.UpdateState([mod], [], new SemanticVersioning.Version("3.11.0"));
        var cacheService = new FakeScanCacheService();
        var ignoreService = new FakeIgnoreService();
        var ignoredStore = new FakeIgnoredUpdateStore();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = @"C:\SPT" };
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [@"C:\SPT"],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IIgnoreService>(ignoreService);
                services.AddSingleton<IIgnoredUpdateStore>(ignoredStore);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var postResp = await client.PostAsJsonAsync(
                $"{url}/api/ignore",
                new IgnoreRequest(555, "1.0.0", "2.0.0"),
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.IgnoreRequest
            );
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
            Assert.NotNull(cacheService.SavedRecord);
            Assert.True(cacheService.SavedRecord!.Response.Mods[0].IsIgnored);
            Assert.Contains(ignoreService.AddCalls, c => c.Id == 555 && c.Name == "IgnoredMod");

            var delResp = await client.DeleteAsync($"{url}/api/ignore/555");
            Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);
            Assert.False(cacheService.SavedRecord!.Response.Mods[0].IsIgnored);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task PostScan_when_invalid_spt_installation_returns_bad_request()
    {
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [@"C:\NotSpt"],
                SptPath = @"C:\NotSpt",
                IsInvalidSptInstallation = true,
                Mods = [],
            },
        };
        var launcher = new TestBrowserLauncher();

        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IUpdateWorkflowOrchestrator>(orchestrator);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsync($"{url}/api/scan", new StringContent(""));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Get_local_preserves_full_cached_metadata_and_returns_misplaced_mods()
    {
        var sptPath = Path.Combine(Path.GetTempPath(), "cme_local_meta_" + System.Guid.NewGuid().ToString("N"));
        var pendingState = new PendingScanState();
        var cacheService = new FakeScanCacheService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) };
        var localMod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.test.richmod",
                LocalName = "RichMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                IsServerMod = true,
                FilePath = Path.Combine(sptPath, "user", "mods", "RichMod", "package.json"),
            },
        };
        var misplaced = new MisplacedModReport(
            [
                new MisplacedMod(
                    true,
                    "com.test.wrong",
                    "WrongMod",
                    "1.0.0",
                    Path.Combine(sptPath, "BepInEx", "plugins", "WrongMod")
                ),
            ],
            []
        );
        var scanner = new LocalRichScannerFake([localMod], misplaced);

        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                sptPath,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 901,
                            Name: "RichMod",
                            LocalName: "RichMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateBlocked",
                            IsServerMod: true,
                            ModUrl: "https://forge.sp-tarkov.com/mod/901",
                            DownloadUrl: "https://forge.sp-tarkov.com/dl/901.zip",
                            IncompatibilityReason: null,
                            CompatibleVersion: "1.5.0",
                            BlockReason: "Blocked by DepMod",
                            BlockingMods: [new BlockingModDto(902, "DepMod", "<2.0.0")],
                            AddedDependencies:
                            [
                                new DependencyChangeDto(
                                    903,
                                    "lib",
                                    "LibMod",
                                    "1.0.0",
                                    null,
                                    "NotInstalled",
                                    false,
                                    null
                                ),
                            ],
                            RemovedDependencies: null,
                            IsIgnored: true,
                            IgnoreSource: "User",
                            LocalGuid: "com.test.richmod"
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );

        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IModScannerService>(scanner);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.GetAsync($"{url}/api/local");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var payload = await response.Content.ReadFromJsonAsync(
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.LocalScanResponse
            );
            Assert.NotNull(payload);
            Assert.NotNull(payload.MisplacedMods);
            Assert.Single(payload.MisplacedMods.WrongFolder);

            var hydrated = Assert.Single(pendingState.Mods);
            Assert.Equal("1.5.0", hydrated.Update.CompatibleVersionString);
            Assert.Equal("Blocked by DepMod", hydrated.Update.BlockReason);
            Assert.NotNull(hydrated.Update.BlockingMods);
            Assert.Single(hydrated.Update.BlockingMods);
            Assert.Equal(IgnoreSource.User, hydrated.Update.UpdateSuppressedSource);
            Assert.NotNull(hydrated.Update.UpdateDependencyChanges);
            Assert.Single(hydrated.Update.UpdateDependencyChanges.Added);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Get_cache_warm_hydration_reconstructs_misplaced_report_and_survives_subsequent_ignore()
    {
        var sptPath = @"C:\SPT_Misplaced";
        var pendingState = new PendingScanState();
        var cacheService = new FakeScanCacheService();
        var ignoreService = new FakeIgnoreService();
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = new SemanticVersioning.Version(4, 0, 0) };

        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                sptPath,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 701,
                            Name: "CacheMod",
                            LocalName: "CacheMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            LocalGuid: "com.test.cachemod"
                        ),
                    ],
                    new MisplacedModReportDto(
                        [new MisplacedModDto("StrayMod", "1.0.0", @"C:\SPT_Misplaced\BepInEx\plugins\StrayMod", true)],
                        []
                    ),
                    "4.0.0"
                )
            )
        );

        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IIgnoreService>(ignoreService);
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var cacheResp = await client.GetAsync($"{url}/api/cache");
            Assert.Equal(HttpStatusCode.OK, cacheResp.StatusCode);
            Assert.NotNull(pendingState.MisplacedReport);
            Assert.Single(pendingState.MisplacedReport.WrongFolder);

            var ignoreResp = await client.PostAsJsonAsync(
                $"{url}/api/ignore",
                new IgnoreRequest(701, "1.0.0", "2.0.0"),
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.IgnoreRequest
            );
            Assert.Equal(HttpStatusCode.OK, ignoreResp.StatusCode);
            Assert.NotNull(cacheService.SavedRecord?.Response.MisplacedMods);
            Assert.Single(cacheService.SavedRecord!.Response.MisplacedMods!.WrongFolder);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Get_status_500_does_not_leak_raw_exception_message()
    {
        var sptInstall = new FakeSptInstallationService { ThrowsException = true };
        var updateCheck = new FakeUpdateCheckService();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IUpdateCheckService>(updateCheck);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();
            var response = await client.GetAsync($"{url}/api/status");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Simulated", body, System.StringComparison.OrdinalIgnoreCase);
            Assert.Contains("internal error", body, System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Request_with_cross_port_loopback_origin_returns_forbidden()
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

        try
        {
            var url = await launcher.WaitForUrlAsync();
            var parsed = new System.Uri(url);
            var otherPort = parsed.Port == 65000 ? 65001 : 65000;
            using var client = new HttpClient();

            var req = new HttpRequestMessage(HttpMethod.Get, $"{url}/api/status");
            req.Headers.Add("Origin", $"http://127.0.0.1:{otherPort}");
            var resp = await client.SendAsync(req);

            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Post_system_open_rejects_local_directory_outside_spt_or_appdata()
    {
        var sptPath = Path.Combine(Path.GetTempPath(), "cme_open_spt_" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sptPath);
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var outsideResp = await client.PostAsJsonAsync(
                $"{url}/api/system/open",
                new OpenSystemRequest(System.Environment.SystemDirectory)
            );
            Assert.Equal(HttpStatusCode.BadRequest, outsideResp.StatusCode);

            var insideResp = await client.PostAsJsonAsync($"{url}/api/system/open", new OpenSystemRequest(sptPath));
            Assert.Equal(HttpStatusCode.OK, insideResp.StatusCode);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
            if (Directory.Exists(sptPath))
            {
                Directory.Delete(sptPath, true);
            }
        }
    }

    [Fact]
    public void PendingScanState_UpdateMod_updates_matching_duplicate_by_filepath()
    {
        var state = new PendingScanState();
        var first = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.dup.mod",
                LocalName = "DupMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                IsServerMod = false,
                FilePath = @"C:\SPT\BepInEx\plugins\CopyA\DupMod.dll",
            },
        };
        var second = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.dup.mod",
                LocalName = "DupMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                IsServerMod = false,
                FilePath = @"C:\SPT\BepInEx\plugins\CopyB\DupMod.dll",
            },
        };
        state.UpdateState([first, second], []);

        var updatedSecond = second with { Local = second.Local with { LocalVersion = "2.0.0" } };
        state.UpdateMod(updatedSecond);

        Assert.Equal("1.0.0", state.Mods[0].Local.LocalVersion);
        Assert.Equal("2.0.0", state.Mods[1].Local.LocalVersion);
    }

    [Fact]
    public async Task Get_status_checks_for_app_update_even_when_spt_version_is_null()
    {
        var sptInstall = new FakeSptInstallationService { ValidatedVersion = null };
        var updateCheck = new FakeUpdateCheckService
        {
            ResultToReturn = new CheckModsExtendedUpdateResult(
                CheckModsExtendedUpdateStatus.UpdateAvailable,
                "1.0.0",
                "9.9.9",
                "https://github.com/example/release"
            ),
        };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<ISptInstallationService>(sptInstall);
                services.AddSingleton<IUpdateCheckService>(updateCheck);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();
            var response = await client.GetAsync($"{url}/api/status");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var status = await response.Content.ReadFromJsonAsync(
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.StatusResponse
            );
            Assert.NotNull(status);
            Assert.Null(status.SptVersion);
            Assert.True(status.AppUpdateAvailable);
            Assert.Equal("9.9.9", status.LatestAppVersion);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Get_cache_and_get_confirmed_matches_serialize_under_workspace_lock()
    {
        var scanStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScan = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingOrchestrator = new BlockingUpdateWorkflowOrchestrator(scanStarted, releaseScan);
        var cacheService = new FakeScanCacheService();
        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                null,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 101,
                            Name: "ModA",
                            LocalName: "ModA",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "1.0.0",
                            Status: "UpToDate",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            LocalGuid: "guid.a"
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );
        var confirmedStore = new FakeConfirmedMatchStore();
        confirmedStore.Matches["guid.a"] = 101;
        var pendingState = new PendingScanState();
        var progressTracker = new FakeWebProgressTracker();
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();

        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IUpdateWorkflowOrchestrator>(blockingOrchestrator);
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IConfirmedMatchStore>(confirmedStore);
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IWebProgressTracker>(progressTracker);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var scanTask = client.PostAsync($"{url}/api/scan", new StringContent(""));
            await scanStarted.Task.WaitAsync(System.TimeSpan.FromSeconds(5));

            var cacheTask = client.GetAsync($"{url}/api/cache");
            var confirmedTask = client.GetAsync($"{url}/api/confirmed-matches");

            await Task.Delay(80);
            Assert.False(cacheTask.IsCompleted);
            Assert.False(confirmedTask.IsCompleted);

            releaseScan.SetResult(true);

            var scanResp = await scanTask;
            var cacheResp = await cacheTask;
            var confirmedResp = await confirmedTask;
            Assert.Equal(HttpStatusCode.OK, scanResp.StatusCode);
            Assert.Equal(HttpStatusCode.OK, cacheResp.StatusCode);
            Assert.Equal(HttpStatusCode.OK, confirmedResp.StatusCode);
            Assert.Equal(1, progressTracker.StartNewRunCallCount);
            Assert.Equal(1, progressTracker.CompleteRunCallCount);
            Assert.Equal(WebScanPhase.Validating, progressTracker.LastReportedPhase);
        }
        finally
        {
            releaseScan.TrySetResult(true);
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Post_system_open_allows_custom_named_split_client_bepinex_root()
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), "cme_open_split_" + System.Guid.NewGuid().ToString("N"));
        var customServerRoot = Path.Combine(gameRoot, "CustomServer");
        var clientPluginsModDir = Path.Combine(gameRoot, "BepInEx", "plugins", "ClientMod");
        Directory.CreateDirectory(customServerRoot);
        Directory.CreateDirectory(clientPluginsModDir);

        var initService = new FakeInitializationService { ValidatedSptPathToReturn = customServerRoot };
        var launcher = new TestBrowserLauncher();
        using var cts = new CancellationTokenSource();
        var runTask = WebManagerHost.RunAsync(
            [],
            cts.Token,
            services =>
            {
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IBrowserLauncher>(launcher);
            }
        );

        try
        {
            var url = await launcher.WaitForUrlAsync();
            using var client = new HttpClient();

            var response = await client.PostAsJsonAsync(
                $"{url}/api/system/open",
                new OpenSystemRequest(clientPluginsModDir)
            );
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await runTask;
            }
            catch (System.OperationCanceledException) { }
            if (Directory.Exists(gameRoot))
            {
                Directory.Delete(gameRoot, true);
            }
        }
    }

    [Fact]
    public async Task Post_system_open_rejects_relative_directory_paths_and_passes_canonical_target_to_launcher()
    {
        var sptPath = Path.Combine(Path.GetTempPath(), "cme_open_rel_" + System.Guid.NewGuid().ToString("N"));
        var subModDir = Path.Combine(sptPath, "cmd");
        Directory.CreateDirectory(subModDir);

        var initService = new FakeInitializationService { ValidatedSptPathToReturn = sptPath };
        var recordingLauncher = new RecordingSystemOpenLauncher();
        var app = WebManagerHost.BuildApp(
            ["--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<IBrowserLauncher>(recordingLauncher);
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new System.Uri(address) };

            var dotResp = await client.PostAsJsonAsync("/api/system/open", new OpenSystemRequest("."));
            Assert.Equal(HttpStatusCode.BadRequest, dotResp.StatusCode);

            var relSubResp = await client.PostAsJsonAsync("/api/system/open", new OpenSystemRequest("cmd"));
            Assert.Equal(HttpStatusCode.BadRequest, relSubResp.StatusCode);
            Assert.Empty(recordingLauncher.OpenedTargets);

            var nonCanonicalDir = Path.Combine(sptPath, "cmd", "..", "cmd");
            var okDirResp = await client.PostAsJsonAsync("/api/system/open", new OpenSystemRequest(nonCanonicalDir));
            Assert.Equal(HttpStatusCode.OK, okDirResp.StatusCode);

            var okUrlResp = await client.PostAsJsonAsync(
                "/api/system/open",
                new OpenSystemRequest("  https://sp-mod.com/mod/100/test-mod  ")
            );
            Assert.Equal(HttpStatusCode.OK, okUrlResp.StatusCode);

            Assert.Equal(
                [Path.GetFullPath(subModDir), "https://sp-mod.com/mod/100/test-mod"],
                recordingLauncher.OpenedTargets
            );
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(sptPath))
            {
                Directory.Delete(sptPath, true);
            }
        }
    }

    private sealed class RecordingSystemOpenLauncher : IBrowserLauncher
    {
        public List<string> OpenedTargets { get; } = [];

        public OneOf.OneOf<OneOf.Types.Success, ApiError> TryOpenUrl(string url)
        {
            OpenedTargets.Add(url);
            return new OneOf.Types.Success();
        }
    }

    [Fact]
    public async Task BuildApp_with_host_any_rejects_unallowlisted_host_headers_and_cross_site_fetch_metadata()
    {
        var prevAllowed = System.Environment.GetEnvironmentVariable("CHECKMODS_ALLOWED_HOSTS");
        System.Environment.SetEnvironmentVariable("CHECKMODS_ALLOWED_HOSTS", "env-allowed.local");
        try
        {
            var cacheService = new FakeScanCacheService();
            var app = WebManagerHost.BuildApp(
                ["--host", "0.0.0.0", "--port", "0", "--no-browser"],
                services =>
                {
                    services.AddSingleton<IScanCacheService>(cacheService);
                }
            );

            await app.StartAsync();
            try
            {
                var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
                var rawAddress = server
                    .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                    .Addresses.First();
                var boundUri = new System.Uri(rawAddress.Replace("0.0.0.0", "127.0.0.1"));
                using var client = new HttpClient { BaseAddress = boundUri };

                // DNS rebinding attempt: unallowlisted Host even with matching Origin -> 403
                var rebindReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
                rebindReq.Headers.Host = $"evil-rebind.example.com:{boundUri.Port}";
                rebindReq.Headers.Add("Origin", $"http://evil-rebind.example.com:{boundUri.Port}");
                var rebindResp = await client.SendAsync(rebindReq);
                Assert.Equal(HttpStatusCode.Forbidden, rebindResp.StatusCode);

                // Unallowlisted Host without Origin -> 403
                var bareRebindReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
                bareRebindReq.Headers.Host = $"unlisted-host.local:{boundUri.Port}";
                var bareRebindResp = await client.SendAsync(bareRebindReq);
                Assert.Equal(HttpStatusCode.Forbidden, bareRebindResp.StatusCode);

                // Host explicitly allowlisted via CHECKMODS_ALLOWED_HOSTS -> allowed (404 empty cache)
                var envAllowedReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
                envAllowedReq.Headers.Host = $"env-allowed.local:{boundUri.Port}";
                var envAllowedResp = await client.SendAsync(envAllowedReq);
                Assert.Equal(HttpStatusCode.NotFound, envAllowedResp.StatusCode);

                // Loopback Host on 0.0.0.0 listener -> allowed
                var loopbackReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
                loopbackReq.Headers.Host = $"127.0.0.1:{boundUri.Port}";
                var loopbackResp = await client.SendAsync(loopbackReq);
                Assert.Equal(HttpStatusCode.NotFound, loopbackResp.StatusCode);

                // Cross-site and cross-port Sec-Fetch-Site headers without Origin -> 403 on /api/*
                var crossSiteFetchReq = new HttpRequestMessage(HttpMethod.Post, "/api/system/clean");
                crossSiteFetchReq.Headers.Add("Sec-Fetch-Site", "cross-site");
                var crossSiteFetchResp = await client.SendAsync(crossSiteFetchReq);
                Assert.Equal(HttpStatusCode.Forbidden, crossSiteFetchResp.StatusCode);

                var sameSiteFetchReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
                sameSiteFetchReq.Headers.Add("Sec-Fetch-Site", "same-site");
                var sameSiteFetchResp = await client.SendAsync(sameSiteFetchReq);
                Assert.Equal(HttpStatusCode.Forbidden, sameSiteFetchResp.StatusCode);

                // Same-origin Sec-Fetch-Site -> allowed
                var sameOriginFetchReq = new HttpRequestMessage(HttpMethod.Get, "/api/cache");
                sameOriginFetchReq.Headers.Add("Sec-Fetch-Site", "same-origin");
                var sameOriginFetchResp = await client.SendAsync(sameOriginFetchReq);
                Assert.Equal(HttpStatusCode.NotFound, sameOriginFetchResp.StatusCode);
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("CHECKMODS_ALLOWED_HOSTS", prevAllowed);
        }
    }

    [Fact]
    public async Task Mutating_api_endpoints_reject_non_json_content_types_and_return_bad_request_on_malformed_json()
    {
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var settingsService = new SettingsService(fakeFs);
        var app = WebManagerHost.BuildApp(
            ["--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<ISettingsService>(settingsService);
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new System.Uri(address) };

            foreach (
                var route in new[]
                {
                    "/api/settings",
                    "/api/ignore",
                    "/api/confirm",
                    "/api/confirm/unlink",
                    "/api/system/path",
                    "/api/system/open",
                    "/api/system/diag",
                    "/api/updates/plan",
                    "/api/updates/install",
                    "/api/backups/create",
                    "/api/backups/restore",
                }
            )
            {
                using var textPlainContent = new StringContent("{}", System.Text.Encoding.UTF8, "text/plain");
                var resp = await client.PostAsync(route, textPlainContent);
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, resp.StatusCode);
            }

            Assert.False(fakeFs.FileExists("appsettings.json"));

            foreach (var jsonRoute in new[] { "/api/ignore", "/api/confirm", "/api/confirm/unlink" })
            {
                using var malformedJson = new StringContent("{bad-json", System.Text.Encoding.UTF8, "application/json");
                var resp = await client.PostAsync(jsonRoute, malformedJson);
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            }
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Web_endpoints_sanitize_raw_unc_and_traversal_positional_arg_fallbacks()
    {
        var initService = new FakeInitializationService { ValidatedSptPathToReturn = null };
        var recordingSptInstall = new RecordingPathSptInstallationService();
        var updateCheck = new FakeUpdateCheckService();
        var app = WebManagerHost.BuildApp(
            [@"\\evil-server\share\spt", "--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IInitializationService>(initService);
                services.AddSingleton<ISptInstallationService>(recordingSptInstall);
                services.AddSingleton<IUpdateCheckService>(updateCheck);
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new System.Uri(address) };

            var statusResp = await client.GetAsync("/api/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            var status = await statusResp.Content.ReadFromJsonAsync(
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.StatusResponse
            );
            Assert.NotNull(status);
            Assert.Equal(System.Environment.CurrentDirectory, status.SptPath);
            Assert.DoesNotContain(
                recordingSptInstall.CheckedPaths,
                p => p.StartsWith(@"\\", System.StringComparison.Ordinal)
            );
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class RecordingPathSptInstallationService : ISptInstallationService
    {
        public List<string> CheckedPaths { get; } = [];

        public Task<SemanticVersioning.Version?> GetAndValidateSptVersionAsync(
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            CheckedPaths.Add(sptPath);
            return Task.FromResult<SemanticVersioning.Version?>(null);
        }

        public Task<List<SptVersionResult>> CheckForSptUpdatesAsync(
            SemanticVersioning.Version currentVersion,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(new List<SptVersionResult>());
        }
    }

    private sealed class BlockingUpdateWorkflowOrchestrator(
        TaskCompletionSource<bool> started,
        TaskCompletionSource<bool> release
    ) : IUpdateWorkflowOrchestrator
    {
        public async Task<UpdateWorkflowContext> RunPipelineAsync(
            string[] args,
            CancellationToken cancellationToken = default
        )
        {
            started.TrySetResult(true);
            await release.Task.WaitAsync(cancellationToken);
            return new UpdateWorkflowContext { Args = args, Mods = [] };
        }
    }

    private sealed class LocalRichScannerFake(List<Mod> serverMods, MisplacedModReport misplacedReport)
        : IModScannerService
    {
        public Task<List<Mod>> ScanServerModsAsync(string sptPath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(serverMods);
        }

        public Task<List<Mod>> ScanClientModsAsync(string sptPath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<Mod>());
        }

        public Task<(List<Mod> ServerMods, List<Mod> ClientMods)> ScanAllModsAsync(
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult((serverMods, new List<Mod>()));
        }

        public string? GetSptVersion(string sptPath)
        {
            return "4.0.0";
        }

        public Task<MisplacedModReport> DetectMisplacedModsAsync(
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(misplacedReport);
        }
    }

    [Fact]
    public async Task Post_scan_returns_bad_request_when_pipeline_resolves_null_spt_path()
    {
        var orchestrator = new FakeUpdateWorkflowOrchestrator
        {
            ContextToReturn = new UpdateWorkflowContext
            {
                Args = [],
                SptPath = null,
                IsCancelled = true,
                IsInvalidSptInstallation = false,
                Mods = [],
            },
        };
        var app = WebManagerHost.BuildApp(
            ["--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IUpdateWorkflowOrchestrator>(orchestrator);
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new System.Uri(address) };

            var resp = await client.PostAsync("/api/scan", content: null);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Get_cache_reapplies_ignored_update_store_onto_cached_update_available_mods()
    {
        var cacheService = new FakeScanCacheService();
        var ignoredStore = new FakeIgnoredUpdateStore();
        await ignoredStore.SaveAsync([
            new IgnoredUpdate(
                ApiModId: 501,
                LocalVersion: "1.0.0",
                IgnoredLatestVersion: "2.0.0",
                Source: IgnoreSource.User,
                DismissedUtc: System.DateTimeOffset.UtcNow
            ),
        ]);
        await cacheService.SaveCacheAsync(
            new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                null,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 501,
                            Name: "NewlyIgnoredMod",
                            LocalName: "NewlyIgnoredMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            IsIgnored: false,
                            IgnoreSource: null
                        ),
                        new ModDto(
                            Id: 502,
                            Name: "UnignoredMod",
                            LocalName: "UnignoredMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            IsIgnored: true,
                            IgnoreSource: "User"
                        ),
                    ],
                    null,
                    "4.0.0"
                )
            )
        );

        var pendingState = new PendingScanState();
        var app = WebManagerHost.BuildApp(
            ["--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IIgnoredUpdateStore>(ignoredStore);
                services.AddSingleton<IPendingScanState>(pendingState);
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new System.Uri(address) };

            var resp = await client.GetAsync("/api/cache");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var body = await resp.Content.ReadFromJsonAsync(
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.ScanCacheRecord
            );
            Assert.NotNull(body);

            var mod501 = body!.Response.Mods.Single(m => m.Id == 501);
            Assert.True(mod501.IsIgnored);
            Assert.Equal("User", mod501.IgnoreSource);

            var mod502 = body.Response.Mods.Single(m => m.Id == 502);
            Assert.False(mod502.IsIgnored);
            Assert.Null(mod502.IgnoreSource);

            Assert.True(pendingState.Mods.Single(m => m.Api.ApiModId == 501).Update.UpdateSuppressed);
            Assert.False(pendingState.Mods.Single(m => m.Api.ApiModId == 502).Update.UpdateSuppressed);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Cold_start_mutating_endpoints_hydrate_ignored_update_store_and_preserve_ignored_flags()
    {
        var sptRoot = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "cme_cold_hydrate_" + System.Guid.NewGuid().ToString("N"))
        );
        var fakeFs = new CheckModsExtended.Tests.Fixtures.FakeFileSystem();
        var pkgPath = Path.Combine(sptRoot, "user", "mods", "SiblingTarget", "package.json");
        fakeFs.CreateDirectory(Path.GetDirectoryName(pkgPath)!);
        fakeFs.Files[pkgPath] = [1, 2, 3];

        ScanCacheRecord BuildStaleCacheRecord()
        {
            return new ScanCacheRecord(
                System.DateTimeOffset.UtcNow,
                sptRoot,
                new ScanResponse(
                    [
                        new ModDto(
                            Id: 501,
                            Name: "RemotelyIgnoredMod",
                            LocalName: "RemotelyIgnoredMod",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "2.0.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: "https://sp-mod.com/dl/501.zip",
                            IsIgnored: false,
                            IgnoreSource: null,
                            LocalGuid: "com.test.remote501",
                            FilePath: Path.Combine(sptRoot, "user", "mods", "RemotelyIgnoredMod", "package.json")
                        ),
                        new ModDto(
                            Id: 502,
                            Name: "SiblingTarget",
                            LocalName: "SiblingTarget",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "1.1.0",
                            Status: "UpdateAvailable",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: "https://sp-mod.com/dl/502.zip",
                            IsIgnored: false,
                            IgnoreSource: null,
                            LocalGuid: "com.test.sibling502",
                            FilePath: pkgPath
                        ),
                        new ModDto(
                            Id: null,
                            Name: "PendingCand",
                            LocalName: "PendingCand",
                            Author: "Author",
                            LocalVersion: "1.0.0",
                            LatestVersion: "Unknown",
                            Status: "Unknown",
                            IsServerMod: true,
                            ModUrl: null,
                            DownloadUrl: null,
                            NeedsConfirmation: true,
                            ConfidenceScore: 80,
                            CandidateApiModId: 503,
                            CandidateApiName: "PendingCandForge",
                            LocalGuid: "com.test.pending503",
                            FilePath: Path.Combine(sptRoot, "user", "mods", "PendingCand", "package.json")
                        ),
                    ],
                    null,
                    "4.0.0",
                    1
                )
            );
        }

        async Task AssertHydrated501AcrossColdActionAsync(
            System.Func<HttpClient, Task> triggerColdMutationAsync,
            bool savesCache = true
        )
        {
            var cacheService = new FakeScanCacheService();
            await cacheService.SaveCacheAsync(BuildStaleCacheRecord());

            var ignoredStore = new FakeIgnoredUpdateStore();
            await ignoredStore.SaveAsync([
                new IgnoredUpdate(
                    ApiModId: 501,
                    LocalVersion: "1.0.0",
                    IgnoredLatestVersion: "2.0.0",
                    Source: IgnoreSource.Remote
                ),
            ]);

            var pendingState = new PendingScanState();
            var fakeInit = new FakeInitializationService { ValidatedSptPathToReturn = sptRoot };
            var fakeSptInstall = new FakeSptInstallationService
            {
                ValidatedVersion = new SemanticVersioning.Version(4, 0, 0),
            };
            var fakeBackup = new ColdHydrationStubBackupService(sptRoot);

            var app = WebManagerHost.BuildApp(
                [sptRoot, "--port", "0", "--no-browser"],
                services =>
                {
                    services.AddSingleton<CheckModsExtended.Utils.IFileSystem>(fakeFs);
                    services.AddSingleton<IScanCacheService>(cacheService);
                    services.AddSingleton<IIgnoredUpdateStore>(ignoredStore);
                    services.AddSingleton<IIgnoreService>(new IgnoreService(ignoredStore, cacheService));
                    services.AddSingleton<IPendingScanState>(pendingState);
                    services.AddSingleton<IInitializationService>(fakeInit);
                    services.AddSingleton<ISptInstallationService>(fakeSptInstall);
                    services.AddSingleton<IConfirmedMatchStore>(new FakeConfirmedMatchStore());
                    services.AddSingleton<IModEnrichmentService>(new FakeModEnrichmentService());
                    services.AddSingleton<IModDependencyService>(new FakeModDependencyService());
                    services.AddSingleton<IModUpdateClient>(new FakeModUpdateClient());
                    services.AddSingleton<IModBackupService>(fakeBackup);
                }
            );

            await app.StartAsync();
            try
            {
                var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
                var address = server
                    .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                    .Addresses.First();
                using var client = new HttpClient { BaseAddress = new System.Uri(address) };

                await triggerColdMutationAsync(client);

                var mod501 = pendingState.Mods.Single(m => m.Api.ApiModId == 501);
                Assert.True(mod501.Update.UpdateSuppressed);
                Assert.Equal(IgnoreSource.Remote, mod501.Update.UpdateSuppressedSource);

                if (savesCache)
                {
                    var persistedCache = await cacheService.LoadCacheForPathAsync(sptRoot);
                    var cached501 = persistedCache!.Response.Mods.Single(m => m.Id == 501);
                    Assert.True(cached501.IsIgnored);
                    Assert.Equal("Remote", cached501.IgnoreSource);
                }
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }

        // 1. Cold POST /api/ignore on sibling 502 hydrates 501's Remote ignore into pendingState & persisted cache
        await AssertHydrated501AcrossColdActionAsync(async client =>
        {
            var resp = await client.PostAsJsonAsync("/api/ignore", new IgnoreRequest(502, "1.0.0", "1.1.0"));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        });

        // 2. Cold POST /api/confirm (reject 503) hydrates 501's Remote ignore
        await AssertHydrated501AcrossColdActionAsync(async client =>
        {
            var resp = await client.PostAsJsonAsync(
                "/api/confirm",
                new ConfirmMatchRequest("com.test.pending503", Accept: false)
            );
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        });

        // 3. Cold POST /api/confirm/unlink hydrates 501's Remote ignore
        await AssertHydrated501AcrossColdActionAsync(async client =>
        {
            var resp = await client.PostAsJsonAsync(
                "/api/confirm/unlink",
                new UnlinkMatchRequest("com.test.sibling502")
            );
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        });

        // 4. Cold POST /api/backups/create hydrates 501's Remote ignore
        await AssertHydrated501AcrossColdActionAsync(
            async client =>
            {
                var resp = await client.PostAsJsonAsync(
                    "/api/backups/create",
                    new CreateBackupRequest(ModIds: [502]),
                    CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.CreateBackupRequest
                );
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            },
            savesCache: false
        );

        // 5. Cold POST /api/backups/restore hydrates 501's Remote ignore
        await AssertHydrated501AcrossColdActionAsync(async client =>
        {
            var resp = await client.PostAsJsonAsync(
                "/api/backups/restore",
                new RestoreBackupRequest(ModIdOrName: "SiblingTarget"),
                CheckModsExtended.Configuration.CheckModsExtendedJsonSerializerContext.Default.RestoreBackupRequest
            );
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        });
    }

    [Fact]
    public async Task Post_ignore_scopes_to_matching_update_available_versions_and_preserves_remote_source()
    {
        var sptRoot = Path.GetFullPath(
            Path.Combine(Path.GetTempPath(), "cme_ignore_scope_" + System.Guid.NewGuid().ToString("N"))
        );
        var cacheService = new FakeScanCacheService();
        var ignoredStore = new FakeIgnoredUpdateStore();
        await ignoredStore.SaveAsync([
            new IgnoredUpdate(
                ApiModId: 701,
                LocalVersion: "1.0.0",
                IgnoredLatestVersion: "1.1.0",
                Source: IgnoreSource.Remote
            ),
        ]);

        var pendingState = new PendingScanState();
        pendingState.UpdateState(
            [
                new Mod
                {
                    Local = new LocalModIdentity
                    {
                        Guid = "com.test.dupA",
                        LocalName = "DupModA",
                        LocalAuthor = "Author",
                        LocalVersion = "1.0.0.0",
                        IsServerMod = true,
                        FilePath = "user/mods/DupModA/package.json",
                    },
                    Api = new ForgeApiMetadata { ApiModId = 700, ApiName = "DupMod" },
                    Update = new ModUpdateState
                    {
                        UpdateStatus = UpdateStatus.UpdateAvailable,
                        LatestVersion = "2.0.0",
                    },
                    Status = ModStatus.Verified,
                },
                new Mod
                {
                    Local = new LocalModIdentity
                    {
                        Guid = "com.test.dupB_uptodate",
                        LocalName = "DupModB",
                        LocalAuthor = "Author",
                        LocalVersion = "2.0.0",
                        IsServerMod = false,
                        FilePath = "BepInEx/plugins/DupModB.dll",
                    },
                    Api = new ForgeApiMetadata { ApiModId = 700, ApiName = "DupMod" },
                    Update = new ModUpdateState { UpdateStatus = UpdateStatus.UpToDate, LatestVersion = "2.0.0" },
                    Status = ModStatus.Verified,
                },
                new Mod
                {
                    Local = new LocalModIdentity
                    {
                        Guid = "com.test.dupC_otherver",
                        LocalName = "DupModC",
                        LocalAuthor = "Author",
                        LocalVersion = "0.8.0",
                        IsServerMod = false,
                        FilePath = "BepInEx/plugins/DupModC.dll",
                    },
                    Api = new ForgeApiMetadata { ApiModId = 700, ApiName = "DupMod" },
                    Update = new ModUpdateState
                    {
                        UpdateStatus = UpdateStatus.UpdateAvailable,
                        LatestVersion = "2.0.0",
                    },
                    Status = ModStatus.Verified,
                },
                new Mod
                {
                    Local = new LocalModIdentity
                    {
                        Guid = "com.test.remote701",
                        LocalName = "RemoteMod",
                        LocalAuthor = "Author",
                        LocalVersion = "1.0.0",
                        IsServerMod = true,
                        FilePath = "user/mods/RemoteMod/package.json",
                    },
                    Api = new ForgeApiMetadata { ApiModId = 701, ApiName = "RemoteMod" },
                    Update = new ModUpdateState
                    {
                        UpdateStatus = UpdateStatus.UpdateAvailable,
                        LatestVersion = "1.1.0",
                        UpdateSuppressed = true,
                        UpdateSuppressedSource = IgnoreSource.Remote,
                    },
                    Status = ModStatus.Verified,
                },
            ],
            [],
            new SemanticVersioning.Version(4, 0, 0)
        );

        var app = WebManagerHost.BuildApp(
            [sptRoot, "--port", "0", "--no-browser"],
            services =>
            {
                services.AddSingleton<IScanCacheService>(cacheService);
                services.AddSingleton<IIgnoredUpdateStore>(ignoredStore);
                services.AddSingleton<IIgnoreService>(new IgnoreService(ignoredStore, cacheService));
                services.AddSingleton<IPendingScanState>(pendingState);
                services.AddSingleton<IInitializationService>(
                    new FakeInitializationService { ValidatedSptPathToReturn = sptRoot }
                );
            }
        );

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var address = server
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First();
            using var client = new HttpClient { BaseAddress = new System.Uri(address) };

            // Whitespace versions are rejected with 400 BadRequest
            var badResp = await client.PostAsJsonAsync("/api/ignore", new IgnoreRequest(700, "   ", "2.0.0"));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

            // SemVer-equivalent (1.0.0 vs 1.0.0.0) UpdateAvailable mod is ignored; UpToDate and 0.8.0 siblings are untouched
            var okResp = await client.PostAsJsonAsync("/api/ignore", new IgnoreRequest(700, "1.0.0", "2.0.0"));
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

            var dupA = pendingState.Mods.Single(m => m.Local.Guid == "com.test.dupA");
            var dupB = pendingState.Mods.Single(m => m.Local.Guid == "com.test.dupB_uptodate");
            var dupC = pendingState.Mods.Single(m => m.Local.Guid == "com.test.dupC_otherver");
            Assert.True(dupA.Update.UpdateSuppressed);
            Assert.Equal(IgnoreSource.User, dupA.Update.UpdateSuppressedSource);
            Assert.False(dupB.Update.UpdateSuppressed);
            Assert.Null(dupB.Update.UpdateSuppressedSource);
            Assert.False(dupC.Update.UpdateSuppressed);
            Assert.Null(dupC.Update.UpdateSuppressedSource);

            // Re-ignoring an already Remote-ignored triple preserves IgnoreSource.Remote
            var remoteResp = await client.PostAsJsonAsync("/api/ignore", new IgnoreRequest(701, "1.0.0", "1.1.0"));
            Assert.Equal(HttpStatusCode.OK, remoteResp.StatusCode);
            var remoteMod = pendingState.Mods.Single(m => m.Local.Guid == "com.test.remote701");
            Assert.True(remoteMod.Update.UpdateSuppressed);
            Assert.Equal(IgnoreSource.Remote, remoteMod.Update.UpdateSuppressedSource);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class ColdHydrationStubBackupService(string sptRoot) : IModBackupService
    {
        private readonly ModBackupEntry _entry = new(
            BackupZipPath: Path.Combine(sptRoot, "backups", "SiblingTarget-1.0.0.zip"),
            ApiModId: 502,
            ModName: "SiblingTarget",
            Version: "1.0.0",
            CreatedAtUtc: System.DateTimeOffset.UtcNow,
            BackedUpRelativePaths: ["user/mods/SiblingTarget/package.json"],
            SptPath: sptRoot
        );

        public Task<OneOf.OneOf<ModBackupEntry, BackupRestoreError>> CreateBackupAsync(
            Mod mod,
            string sptPath,
            IReadOnlyList<string> relativePathsToBackup,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<OneOf.OneOf<ModBackupEntry, BackupRestoreError>>(_entry);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName = null,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<ModBackupEntry>>([_entry]);
        }

        public Task<IReadOnlyList<ModBackupEntry>> GetBackupsAsync(
            string? modIdOrName,
            string? sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<ModBackupEntry>>([_entry]);
        }

        public Task<OneOf.OneOf<OneOf.Types.Success, BackupRestoreError>> RestoreBackupAsync(
            ModBackupEntry backup,
            string sptPath,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<OneOf.OneOf<OneOf.Types.Success, BackupRestoreError>>(new OneOf.Types.Success());
        }

        public IReadOnlyList<string> CollectModRelativePaths(Mod mod, string sptPath)
        {
            return ["user/mods/SiblingTarget/package.json"];
        }
    }
}
