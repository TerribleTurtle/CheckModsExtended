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
}
