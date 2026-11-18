using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.RateLimiting;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace CheckModsExtended.Extensions;

/// <summary>
/// Extension methods for registering HTTP clients and resilience pipelines.
/// </summary>
public static class HttpServiceCollectionExtensions
{
    private const int RateLimiterTokenLimit = 5;
    private const int RateLimiterReplenishmentPeriodMs = 333;
    private const double CircuitBreakerFailureRatioThreshold = 0.99;

    private static void ConfigureDefaultUserAgent(HttpClient client)
    {
        var version = CheckModsExtended.Utils.VersionInfo.SemVer;
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CheckModsExtended", version));
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("(+https://github.com/TerribleTurtle/CheckModsExtended)")
        );
    }

    /// <summary>
    /// Registers CheckModsExtended HTTP clients with rate limiting and exponential backoff resilience.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The configured service collection.</returns>
    public static IServiceCollection AddCheckModsHttpClients(this IServiceCollection services)
    {
        services.TryAddSingleton<IWebProgressTracker, WebProgressTracker>();
        services.TryAddSingleton<IForgeRateLimitGate, ForgeRateLimitGate>();

        services.AddSingleton(_ => new TokenBucketRateLimiter(
            new TokenBucketRateLimiterOptions
            {
                TokenLimit = RateLimiterTokenLimit,
                TokensPerPeriod = 1,
                ReplenishmentPeriod = TimeSpan.FromMilliseconds(RateLimiterReplenishmentPeriodMs),
                QueueLimit = 10_000,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true,
            }
        ));

        // Register the named HttpClient for ForgeApi
        var httpClientBuilder = services.AddHttpClient<IForgeApiClient, ForgeApiClient>(
            "ForgeApi",
            (serviceProvider, client) =>
            {
                // Disable HttpClient timeout to allow Polly's TotalRequestTimeout (5 minutes) to control the lifecycle
                client.Timeout = Timeout.InfiniteTimeSpan;

                ConfigureDefaultUserAgent(client);
            }
        );

        // Register pacer outside the standard resilience handler so rate-limit waits/cooldowns
        // occur before each 30s AttemptTimeout starts ticking.
        httpClientBuilder.AddResilienceHandler(
            "pacer",
            (builder, context) =>
            {
                var rateLimiter = context.ServiceProvider.GetRequiredService<TokenBucketRateLimiter>();
                var rateLimitGate = context.ServiceProvider.GetService<IForgeRateLimitGate>();

                builder.AddRateLimiter(
                    new Polly.RateLimiting.RateLimiterStrategyOptions
                    {
                        RateLimiter = async args =>
                        {
                            if (rateLimitGate is not null)
                            {
                                await rateLimitGate.WaitIfCoolingDownAsync(args.Context.CancellationToken);
                            }

                            return await rateLimiter.AcquireAsync(1, args.Context.CancellationToken);
                        },
                    }
                );
            }
        );

        httpClientBuilder
            .AddStandardResilienceHandler(options =>
            {
                // Allow up to 5 minutes total to survive 429 Retry-After delays
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);

                // Industry-standard exponential backoff with jitter and Retry-After header support
                options.Retry.MaxRetryAttempts = 5;
                options.Retry.Delay = TimeSpan.FromSeconds(2);
                options.Retry.BackoffType = DelayBackoffType.Exponential;
                options.Retry.UseJitter = true;

                // Prevent the Circuit Breaker from tripping during heavy rate limiting
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(2);
                options.CircuitBreaker.FailureRatio = CircuitBreakerFailureRatioThreshold;
                options.CircuitBreaker.MinimumThroughput = 1000;
            })
            .Configure(
                (options, serviceProvider) =>
                {
                    var rateLimitGate = serviceProvider.GetService<IForgeRateLimitGate>();
                    if (rateLimitGate is not null)
                    {
                        options.Retry.OnRetry = args =>
                        {
                            var statusCode = args.Outcome.Result?.StatusCode;
                            if (
                                statusCode == HttpStatusCode.TooManyRequests
                                || statusCode == HttpStatusCode.ServiceUnavailable
                            )
                            {
                                var delay =
                                    args.RetryDelay > TimeSpan.Zero
                                        ? args.RetryDelay
                                        : rateLimitGate.ExtractRetryDelay(args.Outcome.Result, args.AttemptNumber + 1);
                                rateLimitGate.ReportRateLimit(delay, args.AttemptNumber + 1);
                            }

                            return default;
                        };
                    }
                }
            );

        // Register the remote ignore-list client as a typed HttpClient.
        services
            .AddHttpClient<IRemoteIgnoreFileClient, RemoteIgnoreFileClient>(
                (serviceProvider, client) =>
                {
                    client.Timeout = Timeout.InfiniteTimeSpan;

                    ConfigureDefaultUserAgent(client);
                }
            )
            .AddStandardResilienceHandler();

        services
            .AddHttpClient<IGitHubReleaseClient, GitHubReleaseClient>(
                (serviceProvider, client) =>
                {
                    client.Timeout = Timeout.InfiniteTimeSpan;

                    ConfigureDefaultUserAgent(client);
                }
            )
            .AddStandardResilienceHandler(options =>
            {
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(10);
            });

        services
            .AddHttpClient<IModArchiveDownloader, ModArchiveDownloader>(
                (serviceProvider, client) =>
                {
                    client.Timeout = Timeout.InfiniteTimeSpan;

                    ConfigureDefaultUserAgent(client);
                }
            )
            .AddStandardResilienceHandler(options =>
            {
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(10);
                options.AttemptTimeout.Timeout = TimeSpan.FromMinutes(2);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(4);
            });

        return services;
    }
}
