using System.Threading;
using System.Threading.Tasks;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Service for creating diagnostic reports.
/// </summary>
public interface IDiagnosticService
{
    /// <summary>
    /// Exports the application logs to a zip archive.
    /// </summary>
    /// <param name="destinationPath">
    /// Optional destination directory or <c>.zip</c> file path. When <see langword="null"/> or whitespace,
    /// the archive is written to the current working directory (falling back to the system temporary directory).
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The path to the created zip archive, or <see langword="null"/> if no logs exist to export.</returns>
    Task<string?> ExportLogsAsync(string? destinationPath = null, CancellationToken cancellationToken = default);
}
