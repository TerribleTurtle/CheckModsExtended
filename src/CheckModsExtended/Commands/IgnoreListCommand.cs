using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console.Cli;

namespace CheckModsExtended.Commands;

/// <summary>
/// Command to list all currently ignored updates.
/// </summary>
public sealed class IgnoreListCommand : AsyncCommand<IgnoreListCommand.Settings>
{
    private readonly IIgnoredUpdateStore _store;
    private readonly IModCheckReporter _reporter;

    /// <summary>
    /// Settings for the ignore list command.
    /// </summary>
    public sealed class Settings : GlobalSettings
    {
        /// <summary>
        /// Gets or sets the source filter (e.g., user, remote, community).
        /// </summary>
        [CommandOption("--source|-s|--status <SOURCE>")]
        [Description("Filter by source (e.g., user, remote, community)")]
        public string? Source { get; set; }

        /// <summary>
        /// Gets or sets the sort field.
        /// </summary>
        [CommandOption("--sort <SORT>")]
        [Description("Sort by field (e.g., id, name, localversion, ignoredversion, source)")]
        public string? Sort { get; set; }

        /// <summary>
        /// Gets or sets the limit of results to show.
        /// </summary>
        [CommandOption("-l|--limit <LIMIT>")]
        [Description("Limit the number of results")]
        public int? Limit { get; set; }

        /// <summary>
        /// Gets or sets the search query.
        /// </summary>
        [CommandOption("--search <SEARCH>")]
        [Description("Search by text")]
        public string? Search { get; set; }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="IgnoreListCommand"/> class.
    /// </summary>
    /// <param name="store">The ignored update store.</param>
    /// <param name="reporter">The reporter.</param>
    public IgnoreListCommand(IIgnoredUpdateStore store, IModCheckReporter reporter)
    {
        _store = store;
        _reporter = reporter;
    }

    /// <summary>
    /// Executes the ignore list command asynchronously.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The command settings for listing, filtering, and sorting.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous execution operation. The task result contains the exit code.</returns>
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken cancellationToken
    )
    {
        var ignores = await _store.LoadAsync(cancellationToken);

        var options = new ListFilterOptions
        {
            Source = settings.Source,
            Status = settings.Source,
            Sort = settings.Sort,
            Limit = settings.Limit,
            Search = settings.Search,
        };

        _reporter.IgnoredUpdatesList(ignores, options);
        return ExitCodes.Success;
    }
}
