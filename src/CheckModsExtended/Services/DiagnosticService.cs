using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CheckModsExtended.Services;

/// <summary>
/// Implementation of <see cref="IDiagnosticService"/>.
/// </summary>
public sealed class DiagnosticService : IDiagnosticService
{
    private readonly AppPaths _appPaths;
    private readonly ILogger<DiagnosticService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiagnosticService"/> class.
    /// </summary>
    public DiagnosticService(IOptions<AppPaths> appPaths, ILogger<DiagnosticService>? logger = null)
    {
        _appPaths = appPaths.Value;
        _logger = logger ?? NullLogger<DiagnosticService>.Instance;
    }

    /// <inheritdoc />
    public Task<string?> ExportLogsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var logsDir = Path.Combine(_appPaths.AppDataDirectory, "logs");
        if (!Directory.Exists(logsDir))
        {
            return Task.FromResult<string?>(null);
        }

        var zipFileName = $"spt-check-mods-logs-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
        var cwdZipPath = BuildUniqueZipPath(Directory.GetCurrentDirectory(), zipFileName);

        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            foreach (var file in Directory.GetFiles(logsDir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(file);
                var tempFile = Path.Combine(tempDir, fileName);
                using var sourceStream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var destStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None);
                sourceStream.CopyTo(destStream);
            }

            try
            {
                ZipFile.CreateFromDirectory(tempDir, cwdZipPath);
                return Task.FromResult<string?>(cwdZipPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var fallbackPath = BuildUniqueZipPath(Path.GetTempPath(), zipFileName);
                ZipFile.CreateFromDirectory(tempDir, fallbackPath);
                return Task.FromResult<string?>(fallbackPath);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException ex)
                {
                    _logger.LogDebug(ex, "Failed to delete temporary diagnostics staging directory {TempDir}", tempDir);
                }
            }
        }
    }

    private static string BuildUniqueZipPath(string directory, string baseFileName)
    {
        var candidate = Path.Combine(directory, baseFileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(baseFileName);
        var ext = Path.GetExtension(baseFileName);
        for (var i = 1; i < 1000; i++)
        {
            var next = Path.Combine(directory, $"{stem}-{i}{ext}");
            if (!File.Exists(next))
            {
                return next;
            }
        }

        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{ext}");
    }
}
