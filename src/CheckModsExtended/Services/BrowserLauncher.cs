using System.Diagnostics;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Default <see cref="IBrowserLauncher"/>. Opens URLs or local paths via the OS shell.
/// </summary>
public sealed class BrowserLauncher(
    ILogger<BrowserLauncher> logger,
    IProcessRunner processRunner,
    IFileSystem? fileSystem = null
) : IBrowserLauncher
{
    /// <inheritdoc />
    public OneOf.OneOf<OneOf.Types.Success, CheckModsExtended.Models.ApiError> TryOpenUrl(string url)
    {
        if (
            !SecurityHelper.TryResolveSystemOpenTarget(
                url,
                out var safeTarget,
                allowedBaseDirectory: null,
                fileSystem: fileSystem
            )
        )
        {
            logger.LogWarning("Blocked unsafe shell target in TryOpenUrl");
            return new CheckModsExtended.Models.ApiError("Target URL or directory is not permitted.");
        }

        try
        {
            processRunner.Start(new ProcessStartInfo(safeTarget) { UseShellExecute = true });
            return new OneOf.Types.Success();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            logger.LogWarning(ex, "Could not open the browser");
            return new CheckModsExtended.Models.ApiError($"Failed to open target: {ex.Message}");
        }
        catch (System.IO.FileNotFoundException ex)
        {
            logger.LogWarning(ex, "Could not open the browser");
            return new CheckModsExtended.Models.ApiError($"Target not found: {ex.Message}");
        }
        catch (System.ObjectDisposedException ex)
        {
            logger.LogWarning(ex, "Could not open the browser");
            return new CheckModsExtended.Models.ApiError($"Process disposed: {ex.Message}");
        }
    }
}
