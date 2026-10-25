using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using System.Reflection;
using CheckModsExtended.Commands;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Decorators;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Pipeline;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Services.UI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Serilog;
using Serilog.Events;

namespace CheckModsExtended.Extensions;

/// <summary>
/// Extension methods for configuring dependency injection services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all CheckModsExtended services with the dependency injection container.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="runtimeConfig">The runtime configuration.</param>
    public static IServiceCollection AddCheckModsExtendedServices(
        this IServiceCollection services,
        IConfiguration configuration,
        RuntimeConfig runtimeConfig
    )
    {
        services.TryAddSingleton(runtimeConfig);

        services.Configure<ForgeApiOptions>(configuration.GetSection("ForgeApiOptions"));
        services.Configure<ModMatchingOptions>(configuration.GetSection("ModMatchingOptions"));

        services.Configure<ModScannerOptions>(configuration.GetSection("ModScannerOptions"));
        services.Configure<AppPaths>(configuration.GetSection("AppPaths"));
        services.Configure<LoggingOptions>(configuration.GetSection("LoggingOptions"));
        services.Configure<UpdateCheckOptions>(configuration.GetSection("UpdateCheckOptions"));
        services.Configure<IgnoredUpdateOptions>(configuration.GetSection("IgnoredUpdateOptions"));

        services.AddMemoryCache();

        services.AddInfrastructureLogging(configuration, runtimeConfig);
        services.AddCheckModsHttpClients();

        services.ConfigureAll<HttpStandardResilienceOptions>(options =>
        {
            if (options.CircuitBreaker.SamplingDuration < options.AttemptTimeout.Timeout * 2)
            {
                options.CircuitBreaker.SamplingDuration = options.AttemptTimeout.Timeout * 2;
            }
        });

        services.TryAddSingleton<CheckModsExtended.Utils.IFileSystem, CheckModsExtended.Utils.FileSystem>();
        services.TryAddSingleton<CheckModsExtended.Utils.IProcessRunner, CheckModsExtended.Utils.ProcessRunner>();
        services.AddTransient<IBrowserLauncher, BrowserLauncher>();
        services.AddTransient<ICompatibilityValidationService, CompatibilityValidationService>();
        services.AddTransient<IIgnoredUpdateWorkflow, IgnoredUpdateWorkflow>();
        services.AddTransient<IInitializationService, InitializationService>();
        services.AddTransient<IMisplacedModDetector, MisplacedModDetector>();
        services.AddTransient<IModEnrichmentService, ModEnrichmentService>();
        services.AddTransient<IModLookupStrategy, ModLookupStrategy>();
        services.AddTransient<IModMatchingService, ModMatchingService>();
        services.AddTransient<IModReconciliationService, ModReconciliationService>();
        services.AddTransient<IModResolutionService, ModResolutionService>();
        services.AddTransient<IModScannerService, ModScannerService>();
        services.AddTransient<ISettingsService, SettingsService>();
        services.AddTransient<IUpdateWorkflowOrchestrator, UpdateWorkflowOrchestrator>();
        services.AddTransient<IModPartitioner, ModPartitioner>();
        services.AddTransient<IPluginMetadataExtractor, PluginMetadataExtractor>();
        services.AddTransient<IServerModExtractor, ServerModExtractor>();
        services.AddTransient<ISptInstallationService, SptInstallationService>();
        services.AddTransient<IUpdateCheckService, UpdateCheckService>();
        services.AddTransient<IUpdateOrchestrationService, UpdateOrchestrationService>();

        services.AddTransient<IIgnoreService, IgnoreService>();
        services.AddTransient<IMaintenanceService, MaintenanceService>();
        services.AddTransient<IDiagnosticService, DiagnosticService>();
        services.AddTransient<IMisplacedModAnalyzerService, MisplacedModAnalyzerService>();
        services.AddTransient<IModLinkResolverService, ModLinkResolverService>();
        services.AddTransient<IModBackupService, ModBackupService>();
        services.AddTransient<IArchiveLayoutAnalyzer, ArchiveLayoutAnalyzer>();
        services.AddTransient<IModInstallerService, ModInstallerService>();

        services.AddSingleton<ICacheManager, CacheManager>();
        services.AddSingleton<IScanCacheService, ScanCacheService>();
        services.AddSingleton<IIgnoredUpdateStore, IgnoredUpdateStore>();
        services.AddSingleton<IConfirmedMatchStore, ConfirmedMatchStore>();
        services.AddSingleton<IPluginScanCache, PluginScanCache>();
        services.AddSingleton<IPendingScanState, PendingScanState>();

        // Parsers
        services.AddTransient<IBinaryParser, BinaryParser>();
        services.AddTransient<IJsonManifestParser, JsonManifestParser>();

        services.AddSingleton<IWebProgressTracker, WebProgressTracker>();
        services.AddSingleton<IForgeRateLimitGate, ForgeRateLimitGate>();
        services.AddSingleton<IModCheckReporter, SpectreModCheckReporter>();
        services.AddSingleton<ILoggingReporter>(sp => sp.GetRequiredService<IModCheckReporter>());
        services.AddSingleton<IResultRenderer>(sp => sp.GetRequiredService<IModCheckReporter>());
        services.AddSingleton<IDependencyUiRenderer, DependencyUiRenderer>();
        services.AddSingleton<IMisplacedModUiRenderer, MisplacedModUiRenderer>();
        services.AddSingleton<IProgressRenderer, ProgressRenderer>();
        services.AddSingleton<IReconciliationUiRenderer, ReconciliationUiRenderer>();

        services.AddSingleton<ITextRenderer, TextRenderer>();
        services.AddSingleton<IVersionTableUiRenderer, VersionTableUiRenderer>();
        services.AddSingleton<IMiscTableUiRenderer, MiscTableUiRenderer>();
        services.AddSingleton<IUserPromptService, InteractivePromptService>();

        services.AddTransient<ISptVersionClient, CachedSptVersionClient>(sp =>
        {
            var inner = new SptVersionClient(
                sp.GetRequiredService<IForgeApiClient>(),
                sp.GetRequiredService<IOptions<ForgeApiOptions>>(),
                sp.GetRequiredService<ILogger<SptVersionClient>>()
            );
            return new CachedSptVersionClient(
                inner,
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<ILogger<CachedSptVersionClient>>()
            );
        });

        services.AddTransient<IModSearchClient, CachedModSearchClient>(sp =>
        {
            var inner = new ModSearchClient(
                sp.GetRequiredService<IForgeApiClient>(),
                sp.GetRequiredService<IOptions<ForgeApiOptions>>(),
                sp.GetRequiredService<ILogger<ModSearchClient>>()
            );
            return new CachedModSearchClient(
                inner,
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<ILogger<CachedModSearchClient>>()
            );
        });

        services.AddTransient<IModUpdateClient, CachedModUpdateClient>(sp =>
        {
            var inner = new ModUpdateClient(
                sp.GetRequiredService<IForgeApiClient>(),
                sp.GetRequiredService<IOptions<ForgeApiOptions>>(),
                sp.GetRequiredService<ILogger<ModUpdateClient>>()
            );
            return new CachedModUpdateClient(
                inner,
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<ILogger<CachedModUpdateClient>>()
            );
        });

        services.AddTransient<IModDependencyService, CachedModDependencyService>(sp =>
        {
            var inner = new ModDependencyService(
                sp.GetRequiredService<IModUpdateClient>(),
                sp.GetRequiredService<ILogger<ModDependencyService>>()
            );
            return new CachedModDependencyService(
                inner,
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<ILogger<CachedModDependencyService>>()
            );
        });

        services.AddTransient<IWorkflowStep, RemoveLegacyApiKeyStep>();
        services.AddTransient<IWorkflowStep, ValidateSptPathStep>();
        services.AddTransient<IWorkflowStep, ValidateSptVersionStep>();
        services.AddTransient<IWorkflowStep, CheckModsExtendedUpdateCheckStep>();
        services.AddTransient<IWorkflowStep, MaybeFetchRemoteIgnoresStep>();
        services.AddTransient<IWorkflowStep, DetectMisplacedModsStep>();
        services.AddTransient<IWorkflowStep, ScanAndReconcileModsStep>();
        services.AddTransient<IWorkflowStep, MatchModsWithApiStep>();
        services.AddTransient<IWorkflowStep, EnrichModsWithVersionDataStep>();
        services.AddTransient<IWorkflowStep, ApplyIgnoredUpdatesStep>();
        services.AddTransient<IWorkflowStep, CheckModVersionCompatibilityStep>();
        services.AddTransient<IWorkflowStep, CheckModDependenciesStep>();
        services.AddTransient<IWorkflowStep, CacheResultsStep>();
        services.AddTransient<IWorkflowStep, DisplayResultsStep>();

        RegisterCliCommands(services);

        return services;
    }

    private static void RegisterCliCommands(IServiceCollection services)
    {
        RegisterSettings<GlobalSettings>(services);
        RegisterSettings<ListCommandSettings>(services);
        RegisterCommand<CheckModsCommand, CheckModsCommand.Settings>(services);
        RegisterCommand<ListModsCommand, ListModsCommand.Settings>(services);
        RegisterCommand<LicenseCommand, LicenseCommand.Settings>(services);
        RegisterCommand<CleanCommand, GlobalSettings>(services);
        RegisterCommand<DiagCommand, GlobalSettings>(services);
        RegisterCommand<IgnoreListCommand, IgnoreListCommand.Settings>(services);
        RegisterCommand<IgnoreAddCommand, IgnoreAddCommand.Settings>(services);
        RegisterCommand<IgnoreRemoveCommand, IgnoreRemoveCommand.Settings>(services);
        RegisterCommand<UpdateModsCommand, UpdateModsCommand.Settings>(services);
        RegisterCommand<RollbackModsCommand, RollbackModsCommand.Settings>(services);
    }

    private static void RegisterCommand<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TCommand,
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TSettings
    >(IServiceCollection services)
        where TCommand : class
        where TSettings : class
    {
        services.TryAddSingleton<TCommand>();
        RegisterSettings<TSettings>(services);
    }

    private static void RegisterSettings<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TSettings
    >(IServiceCollection services)
        where TSettings : class
    {
        services.TryAddSingleton<TSettings>();
    }
}
