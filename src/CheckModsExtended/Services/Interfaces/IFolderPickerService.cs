using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Web;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Provides local directory browsing and native OS folder selection dialogs.
/// </summary>
public interface IFolderPickerService
{
    /// <summary>
    /// Lists drives and immediate subdirectories for the specified local directory path.
    /// </summary>
    /// <param name="path">The directory path to inspect.</param>
    /// <returns>A <see cref="DirectoryBrowseResponse"/> containing drives, parent path, and child directories.</returns>
    DirectoryBrowseResponse BrowseDirectory(string path);

    /// <summary>
    /// Whether the current host environment supports opening a native OS folder selection dialog.
    /// </summary>
    bool IsNativeDialogSupported { get; }

    /// <summary>
    /// Opens a native OS folder selection dialog when supported by the host environment.
    /// </summary>
    /// <param name="initialDirectory">Optional starting directory for the folder dialog.</param>
    /// <param name="cancellationToken">Token to monitor for cancellation requests.</param>
    /// <returns>The selected folder path, or <c>null</c> if the dialog was cancelled or unsupported.</returns>
    Task<string?> PickFolderAsync(string? initialDirectory = null, CancellationToken cancellationToken = default);
}
