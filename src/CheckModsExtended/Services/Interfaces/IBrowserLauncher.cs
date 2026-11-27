namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Opens URLs or local paths via the OS shell.
/// </summary>
public interface IBrowserLauncher
{
    /// <summary>
    /// Attempts to open <paramref name="url"/> (a URL or local path) via the OS shell.
    /// </summary>
    /// <param name="url">The URL or local path to open.</param>
    /// <returns>
    /// Returns a <see cref="OneOf.OneOf{T0, T1}"/> where:
    /// - <see cref="OneOf.Types.Success"/> if the target was opened successfully.
    /// - <see cref="CheckModsExtended.Models.ApiError"/> if the OS shell failed to open the target.
    /// </returns>
    OneOf.OneOf<OneOf.Types.Success, CheckModsExtended.Models.ApiError> TryOpenUrl(string url);
}
