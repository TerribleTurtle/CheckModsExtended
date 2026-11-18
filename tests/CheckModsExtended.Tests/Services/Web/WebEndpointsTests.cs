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
                services.AddSingleton<CheckModsExtended.Services.UI.IWebProgressTracker>(progressTracker);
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
            ["/spt", "--host", "0.0.0.0", "--port", "0"],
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
}
