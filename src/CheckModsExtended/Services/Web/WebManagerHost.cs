using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using CheckModsExtended.Configuration;
using CheckModsExtended.Extensions;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace CheckModsExtended.Services.Web;

/// <summary>
/// Hosts the ASP.NET Core Web API for the Graphical User Interface (GUI).
/// </summary>
public static class WebManagerHost
{
    private const int BasePort = 37194;
    private const int MaxPort = 37204;

    /// <summary>
    /// Builds and configures the ASP.NET Core <see cref="WebApplication"/> hosting the Web UI and API endpoints.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the Web Manager host.</param>
    /// <param name="configureTestServices">Optional delegate to override service registrations for testing.</param>
    /// <returns>The configured <see cref="WebApplication"/> instance.</returns>
    public static WebApplication BuildApp(string[] args, Action<IServiceCollection>? configureTestServices = null)
    {
        var configArgs = Program.SanitizeConfigurationArgs(args);
        var builder = WebApplication.CreateSlimBuilder(configArgs);

        // Remove default console/debug logger providers so all user-facing console output goes through Spectre.Console
        builder.Logging.ClearProviders();

        // Map the existing configuration pipeline
        var runtimeConfig = new RuntimeConfig
        {
            IsHeadless = true, // Never prompt for CLI input when running the Web Manager
            SuppressPipelineOutput = true, // Suppress CLI Spectre output during Web API pipeline runs
            IsVerbose = args.Contains("-v") || args.Contains("--verbose"),
            IsDebug = args.Contains("-d") || args.Contains("--debug"),
        };

        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(configArgs)
            .Build();

        if (!runtimeConfig.IsVerbose && !runtimeConfig.IsDebug)
        {
            builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning);
        }

        var (positionalArgs, hostOption, portOption, _, allowedHosts) = ParseWebArguments(args);

        // Inject the identical services the CLI uses
        builder.Services.AddCheckModsExtendedServices(configuration, runtimeConfig);
        builder.Services.AddSingleton(new CheckModsExtended.Models.CommandLineArgs(positionalArgs));

        configureTestServices?.Invoke(builder.Services);

        // Configure JSON for Native AOT
        builder.Services.Configure<JsonOptions>(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, CheckModsExtendedJsonSerializerContext.Default);
        });

        var listenAddress = ResolveListenAddress(hostOption);
        var isLoopbackBinding = IPAddress.IsLoopback(listenAddress);
        var localInterfaceAddresses = isLoopbackBinding ? [] : GetLocalInterfaceAddresses(listenAddress);
        var port = ResolveListenPort(portOption);

        builder.WebHost.UseKestrel(options =>
        {
            options.Listen(listenAddress, port);
        });

        var app = builder.Build();

        app.Use(
            async (context, next) =>
            {
                var host = context.Request.Host.Host;
                if (
                    !IsAllowedRequestHost(host, listenAddress, isLoopbackBinding, localInterfaceAddresses, allowedHosts)
                )
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }

                if (
                    context.Request.Headers.TryGetValue("Origin", out var originValues)
                    && !string.IsNullOrEmpty(originValues)
                )
                {
                    var origin = originValues.ToString();
                    if (
                        !Uri.TryCreate(origin, UriKind.Absolute, out var originUri)
                        || !IsAllowedRequestHost(
                            originUri.Host,
                            listenAddress,
                            isLoopbackBinding,
                            localInterfaceAddresses,
                            allowedHosts
                        )
                        || !IsAllowedOrigin(originUri, context.Request.Scheme, context.Request.Host, isLoopbackBinding)
                    )
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return;
                    }
                }

                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    if (
                        context.Request.Headers.TryGetValue("Sec-Fetch-Site", out var secFetchValues)
                        && !string.IsNullOrWhiteSpace(secFetchValues)
                    )
                    {
                        var secFetchSite = secFetchValues.ToString().Trim();
                        if (
                            !string.Equals(secFetchSite, "same-origin", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(secFetchSite, "none", StringComparison.OrdinalIgnoreCase)
                        )
                        {
                            context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            return;
                        }
                    }

                    if (!HasValidMutatingApiContentType(context.Request))
                    {
                        context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                        return;
                    }
                }

                await next(context);
            }
        );

        var embeddedProvider = new Microsoft.Extensions.FileProviders.EmbeddedFileProvider(
            System.Reflection.Assembly.GetExecutingAssembly(),
            "CheckModsExtended.wwwroot"
        );

        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = embeddedProvider });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = embeddedProvider });

        WebEndpoints.MapEndpoints(app);

        return app;
    }

    /// <summary>
    /// Starts the Web UI and blocks until the application exits.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the Web Manager host.</param>
    /// <param name="cancellationToken">A token to cancel and shut down the host.</param>
    /// <returns>A task that completes when the Web Manager host shuts down.</returns>
    public static Task RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        return RunAsync(args, cancellationToken, configureTestServices: null);
    }

    internal static async Task RunAsync(
        string[] args,
        CancellationToken cancellationToken,
        Action<IServiceCollection>? configureTestServices = null
    )
    {
        var app = BuildApp(args, configureTestServices);

        if (!args.Contains("--from-cli"))
        {
            var textRenderer = app.Services.GetRequiredService<ITextRenderer>();
            textRenderer.Banner();
        }

        AnsiConsole.MarkupLine("[grey]Starting CheckModsExtended Web Manager...[/]");

        var (_, _, _, noBrowser, _) = ParseWebArguments(args);

        // Hook into the start event to launch the browser
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
            var serverAddresses =
                server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>();
            var actualUrl = serverAddresses?.Addresses.FirstOrDefault() ?? $"http://127.0.0.1:{BasePort}";
            actualUrl = BuildStartupUrl(actualUrl, args);

            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[green]Web Manager is running at: {actualUrl.EscapeMarkup()}[/]");
            AnsiConsole.MarkupLine("[grey]Press Ctrl+C to shut down.[/]");

            if (!noBrowser)
            {
                var browserLauncher = app.Services.GetRequiredService<IBrowserLauncher>();
                var launchUrl = NormalizeBrowserLaunchUrl(actualUrl);
                var _ = browserLauncher.TryOpenUrl(launchUrl);
            }
        });

        await app.RunAsync(cancellationToken);
    }

    internal static string BuildStartupUrl(string baseUrl, string[] args)
    {
        var fromCli = args.Any(a => string.Equals(a, "--from-cli", StringComparison.OrdinalIgnoreCase));

        string? typeOption = null;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (
                string.Equals(arg, "-t", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "--type", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (i + 1 < args.Length)
                {
                    typeOption = args[++i];
                }
            }
            else if (arg.StartsWith("-t=", StringComparison.OrdinalIgnoreCase))
            {
                typeOption = arg.Substring("-t=".Length);
            }
            else if (arg.StartsWith("--type=", StringComparison.OrdinalIgnoreCase))
            {
                typeOption = arg.Substring("--type=".Length);
            }
        }

        var normalizedType = typeOption?.Trim();
        string? queryType = null;
        if (string.Equals(normalizedType, "server", StringComparison.OrdinalIgnoreCase))
        {
            queryType = "server";
        }
        else if (string.Equals(normalizedType, "client", StringComparison.OrdinalIgnoreCase))
        {
            queryType = "client";
        }

        if (fromCli)
        {
            return queryType is not null ? $"{baseUrl}?cli=1&type={queryType}" : $"{baseUrl}?cli=1";
        }

        return queryType is not null ? $"{baseUrl}?type={queryType}" : baseUrl;
    }

    private static string NormalizeBrowserLaunchUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            return url;
        }

        if (string.Equals(parsed.Host, "0.0.0.0", StringComparison.Ordinal))
        {
            return new UriBuilder(parsed) { Host = "127.0.0.1" }.Uri.ToString();
        }

        if (
            string.Equals(parsed.Host, "::", StringComparison.Ordinal)
            || string.Equals(parsed.Host, "[::]", StringComparison.Ordinal)
        )
        {
            return new UriBuilder(parsed) { Host = "::1" }.Uri.ToString();
        }

        return url;
    }

    private static readonly HashSet<string> CliValueFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-t",
        "--type",
        "-f",
        "--format",
        "--fail-on",
        "-m",
        "--mod",
        "-o",
        "--output",
        "-s",
        "--source",
        "--status",
        "--sort",
        "-l",
        "--limit",
        "--search",
        "--file",
    };

    private static (
        string[] PositionalArgs,
        string? HostOption,
        string? PortOption,
        bool NoBrowser,
        HashSet<string> AllowedHosts
    ) ParseWebArguments(string[] args)
    {
        var positional = new List<string>();
        string? hostOption = Environment.GetEnvironmentVariable("CHECKMODS_HOST");
        string? portOption = Environment.GetEnvironmentVariable("CHECKMODS_PORT");
        var envNoBrowser = Environment.GetEnvironmentVariable("CHECKMODS_NO_BROWSER");
        var noBrowser =
            string.Equals(envNoBrowser, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(envNoBrowser, "1", StringComparison.OrdinalIgnoreCase);
        var allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddAllowedHosts(allowedHosts, Environment.GetEnvironmentVariable("CHECKMODS_ALLOWED_HOSTS"));

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--host", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length)
                {
                    hostOption = args[++i];
                }
            }
            else if (arg.StartsWith("--host=", StringComparison.OrdinalIgnoreCase))
            {
                hostOption = arg.Substring("--host=".Length);
            }
            else if (string.Equals(arg, "--allowed-hosts", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length)
                {
                    AddAllowedHosts(allowedHosts, args[++i]);
                }
            }
            else if (arg.StartsWith("--allowed-hosts=", StringComparison.OrdinalIgnoreCase))
            {
                AddAllowedHosts(allowedHosts, arg.Substring("--allowed-hosts=".Length));
            }
            else if (
                string.Equals(arg, "--port", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "-p", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (i + 1 < args.Length)
                {
                    portOption = args[++i];
                }
            }
            else if (arg.StartsWith("--port=", StringComparison.OrdinalIgnoreCase))
            {
                portOption = arg.Substring("--port=".Length);
            }
            else if (string.Equals(arg, "--no-browser", StringComparison.OrdinalIgnoreCase))
            {
                noBrowser = true;
            }
            else if (
                arg.StartsWith("-t=", StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith("--type=", StringComparison.OrdinalIgnoreCase)
            )
            {
                continue;
            }
            else if (CliValueFlags.Contains(arg))
            {
                if (i + 1 < args.Length)
                {
                    i++;
                }
            }
            else if (!arg.StartsWith('-'))
            {
                positional.Add(arg);
            }
        }

        return (positional.ToArray(), hostOption, portOption, noBrowser, allowedHosts);
    }

    private static void AddAllowedHosts(HashSet<string> target, string? rawHosts)
    {
        if (string.IsNullOrWhiteSpace(rawHosts))
        {
            return;
        }

        foreach (
            var token in rawHosts.Split(
                [',', ';'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            var normalized = token.Trim('[', ']');
            if (!string.IsNullOrWhiteSpace(normalized) && !string.Equals(normalized, "*", StringComparison.Ordinal))
            {
                target.Add(normalized);
            }
        }
    }

    private static readonly HashSet<string> RequiredJsonBodyPostPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/settings",
        "/api/ignore",
        "/api/confirm",
        "/api/confirm/unlink",
        "/api/system/path",
        "/api/system/open",
        "/api/updates/plan",
        "/api/updates/install",
        "/api/backups/create",
        "/api/backups/restore",
    };

    private static readonly HashSet<string> OptionalJsonBodyPostPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/system/pick-folder",
        "/api/system/diag",
    };

    private static bool HasValidMutatingApiContentType(HttpRequest request)
    {
        if (
            HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method)
        )
        {
            return true;
        }

        var path = request.Path.Value?.TrimEnd('/') ?? string.Empty;
        if (RequiredJsonBodyPostPaths.Contains(path))
        {
            return request.HasJsonContentType();
        }

        if (OptionalJsonBodyPostPaths.Contains(path))
        {
            var hasBodyOrType =
                request.ContentLength is > 0
                || !string.IsNullOrWhiteSpace(request.ContentType)
                || request.Headers.ContainsKey("Transfer-Encoding");
            return !hasBodyOrType || request.HasJsonContentType();
        }

        if (request.ContentLength is > 0 || request.Headers.ContainsKey("Transfer-Encoding"))
        {
            return request.HasJsonContentType();
        }

        return true;
    }

    private static HashSet<IPAddress> GetLocalInterfaceAddresses(IPAddress listenAddress)
    {
        var addresses = new HashSet<IPAddress>();
        if (!listenAddress.Equals(IPAddress.Any) && !listenAddress.Equals(IPAddress.IPv6Any))
        {
            addresses.Add(NormalizeIpAddress(listenAddress));
        }

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    addresses.Add(NormalizeIpAddress(unicast.Address));
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Ignore restricted container network enumeration errors
        }

        return addresses;
    }

    private static IPAddress NormalizeIpAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            return ip.MapToIPv4();
        }

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && ip.ScopeId != 0)
        {
            return new IPAddress(ip.GetAddressBytes());
        }

        return ip;
    }

    internal static bool IsAllowedRequestHost(
        string? host,
        IPAddress listenAddress,
        bool isLoopbackBinding,
        IReadOnlySet<IPAddress> localInterfaceAddresses,
        IReadOnlySet<string> allowedHosts
    )
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (IsLoopbackHost(host))
        {
            return true;
        }

        if (isLoopbackBinding)
        {
            return false;
        }

        var cleanHost = host.Trim().Trim('[', ']');
        if (allowedHosts.Contains(cleanHost))
        {
            return true;
        }

        var percentIndex = cleanHost.IndexOf('%');
        var ipCandidate = percentIndex >= 0 ? cleanHost[..percentIndex] : cleanHost;
        if (IPAddress.TryParse(ipCandidate, out var requestIp))
        {
            var normalizedIp = NormalizeIpAddress(requestIp);
            if (
                (
                    !listenAddress.Equals(IPAddress.Any)
                    && !listenAddress.Equals(IPAddress.IPv6Any)
                    && normalizedIp.Equals(NormalizeIpAddress(listenAddress))
                ) || localInterfaceAddresses.Contains(normalizedIp)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static IPAddress ResolveListenAddress(string? hostOption)
    {
        if (string.IsNullOrWhiteSpace(hostOption))
        {
            return IPAddress.Loopback;
        }

        var trimmed = hostOption.Trim();
        if (
            string.Equals(trimmed, "0.0.0.0", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "*", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "+", StringComparison.OrdinalIgnoreCase)
        )
        {
            return IPAddress.Any;
        }

        if (
            string.Equals(trimmed, "::", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "[::]", StringComparison.OrdinalIgnoreCase)
        )
        {
            return IPAddress.IPv6Any;
        }

        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback;
        }

        var cleanHost = trimmed.Trim('[', ']');
        if (IPAddress.TryParse(cleanHost, out var parsedIp))
        {
            return parsedIp;
        }

        return IPAddress.Loopback;
    }

    private static int ResolveListenPort(string? portOption)
    {
        if (
            !string.IsNullOrWhiteSpace(portOption)
            && int.TryParse(portOption.Trim(), out var parsedPort)
            && parsedPort >= 0
            && parsedPort <= 65535
        )
        {
            return parsedPort;
        }

        return FindAvailablePort(BasePort, MaxPort);
    }

    internal static bool IsAllowedOrigin(
        Uri originUri,
        string requestScheme,
        HostString requestHost,
        bool isLoopbackBinding
    )
    {
        if (
            !string.Equals(originUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(originUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        if (!string.Equals(originUri.Scheme, requestScheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var expectedPort =
            requestHost.Port
            ?? (string.Equals(requestScheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80);

        if (originUri.IsLoopback && IsLoopbackHost(requestHost.Host))
        {
            return originUri.Port == expectedPort;
        }

        if (isLoopbackBinding)
        {
            return false;
        }

        return string.Equals(originUri.Host, requestHost.Host, StringComparison.OrdinalIgnoreCase)
            && originUri.Port == expectedPort;
    }

    private static int FindAvailablePort(int startingPort, int maxPort)
    {
        var activeTcpListeners = IPGlobalProperties
            .GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Select(e => e.Port)
            .ToHashSet();

        for (int port = startingPort; port <= maxPort; port++)
        {
            if (!activeTcpListeners.Contains(port))
            {
                return port;
            }
        }

        // Fallback to random dynamic port if entire range is taken
        return 0;
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var cleanHost = host.Trim('[', ']');
        if (IPAddress.TryParse(cleanHost, out var ip))
        {
            return IPAddress.IsLoopback(ip);
        }

        return false;
    }
}
