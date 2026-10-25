using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Pipeline.Steps;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to list locally installed mods without checking for updates.
/// </summary>
public sealed class ListModsCommand : AsyncCommand<ListModsCommand.Settings>
{
    private readonly IInitializationService _initializationService;
    private readonly IModScannerService _scannerService;
    private readonly IModCheckReporter _reporter;
    private readonly IMisplacedModAnalyzerService _misplacedModAnalyzer;

    /// <summary>
    /// Settings for the list command.
    /// </summary>
    public sealed class Settings : ListCommandSettings
    {
        [CommandArgument(0, "[SptPath]")]
        [Description("The path to your SPT installation directory. Defaults to the current directory.")]
        public string? SptPath { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ListModsCommand"/> class.
    /// </summary>
    /// <param name="initializationService">The initialization service.</param>
    /// <param name="scannerService">The mod scanner service.</param>
    /// <param name="reporter">The mod check reporter.</param>
    /// <param name="misplacedModAnalyzer">The misplaced mod analyzer service.</param>
    public ListModsCommand(
        IInitializationService initializationService,
        IModScannerService scannerService,
        IModCheckReporter reporter,
        IMisplacedModAnalyzerService? misplacedModAnalyzer = null
    )
    {
        _initializationService = initializationService;
        _scannerService = scannerService;
        _reporter = reporter;
        _misplacedModAnalyzer = misplacedModAnalyzer ?? new MisplacedModAnalyzerService();
    }

    /// <summary>
    /// Executes the list mods command asynchronously.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The command settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous execution operation. The task result contains the exit code.</returns>
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        var args = string.IsNullOrWhiteSpace(settings.SptPath)
            ? System.Array.Empty<string>()
            : new[] { settings.SptPath };

        var sptPath = _initializationService.GetValidatedSptPath(args);
        if (sptPath is null)
        {
            return 1;
        }

        var misplacedReport = await _scannerService.DetectMisplacedModsAsync(sptPath, cancellationToken);
        var (serverMods, clientMods) = await ScanAndReconcileModsStep.ScanAndExcludeMisplacedAsync(
            _scannerService,
            _misplacedModAnalyzer,
            sptPath,
            misplacedReport,
            cancellationToken
        );

        var options = new ListFilterOptions
        {
            Type = settings.Type,
            Status = settings.Status,
            Sort = settings.Sort,
            Limit = settings.Limit,
            Search = settings.Search,
        };

        _reporter.InstalledModsList(serverMods, clientMods, options);

        return 0;
    }
}
