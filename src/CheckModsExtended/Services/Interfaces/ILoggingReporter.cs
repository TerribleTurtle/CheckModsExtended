using System;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using SemanticVersioning;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Handles non-interactive logging and status reporting for the mod-check workflow.
/// </summary>
public interface ILoggingReporter
{
    /// <summary>Renders the application banner.</summary>
    void Banner();

    /// <summary>Renders a horizontal divider rule.</summary>
    void Rule();

    /// <summary>Writes a blank line.</summary>
    void Blank();

    /// <summary>
    /// Renders a section heading and optionally reports a structured workflow phase to web subscribers.
    /// </summary>
    /// <param name="text">The heading text.</param>
    /// <param name="phase">Optional structured <see cref="WebScanPhase"/> identifier.</param>
    void Heading(string text, string? phase = null);

    /// <summary>
    /// Reports an informational status message.
    /// </summary>
    /// <param name="text">The status message text.</param>
    void Status(string text);

    /// <summary>
    /// Reports a success message.
    /// </summary>
    /// <param name="text">The success message text.</param>
    void Success(string text);

    /// <summary>
    /// Reports a warning message.
    /// </summary>
    /// <param name="text">The warning message text.</param>
    void Warning(string text);

    /// <summary>
    /// Reports an error message.
    /// </summary>
    /// <param name="text">The error message text.</param>
    void Error(string text);

    /// <summary>
    /// Reports an <see cref="Models.ApiError"/> returned by an API client.
    /// </summary>
    /// <param name="error">The API error to report.</param>
    void ApiError(ApiError error);

    /// <summary>
    /// Reports that a mod DLL could not be read.
    /// </summary>
    /// <param name="fileName">The DLL file name.</param>
    /// <param name="reason">The reason the file could not be read.</param>
    void CouldNotReadModDll(string fileName, string reason);

    /// <summary>
    /// Reports that the local SPT version could not be determined.
    /// </summary>
    /// <param name="reason">The reason the version could not be read.</param>
    void CouldNotReadSptVersion(string reason);

    /// <summary>
    /// Reports that the BepInEx plugins directory was not found.
    /// </summary>
    /// <param name="path">The expected plugins directory path.</param>
    void PluginsDirectoryNotFound(string path);

    /// <summary>
    /// Runs an asynchronous Forge query operation while reporting progress to the console and web tracker.
    /// </summary>
    /// <param name="total">The total number of items to process.</param>
    /// <param name="work">The asynchronous work delegate receiving an increment callback.</param>
    /// <param name="phase">Optional structured <see cref="WebScanPhase"/> identifier.</param>
    /// <param name="label">Optional progress description label.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the work finishes.</returns>
    Task RunForgeQueryProgressAsync(
        int total,
        Func<Action<int>, Task> work,
        string? phase = null,
        string? label = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Runs an asynchronous Forge query operation returning a result while reporting progress to the console and web tracker.
    /// </summary>
    /// <typeparam name="T">The result type produced by the work delegate.</typeparam>
    /// <param name="total">The total number of items to process.</param>
    /// <param name="work">The asynchronous work delegate receiving an increment callback.</param>
    /// <param name="phase">Optional structured <see cref="WebScanPhase"/> identifier.</param>
    /// <param name="label">Optional progress description label.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The value returned by <paramref name="work"/>.</returns>
    Task<T> RunForgeQueryProgressAsync<T>(
        int total,
        Func<Action<int>, Task<T>> work,
        string? phase = null,
        string? label = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Reports the resolved SPT installation path being scanned.
    /// </summary>
    /// <param name="path">The resolved SPT directory path.</param>
    void UsingPath(string path);

    /// <summary>
    /// Reports that the specified SPT directory does not exist.
    /// </summary>
    /// <param name="path">The missing directory path.</param>
    void DirectoryDoesNotExist(string path);

    /// <summary>
    /// Reports that SPT version validation is in progress.
    /// </summary>
    /// <param name="version">The SPT version being validated.</param>
    void ValidatingSptVersion(string version);

    /// <summary>
    /// Reports that the SPT version has been validated.
    /// </summary>
    /// <param name="version">The validated SPT version.</param>
    void SptVersionValidated(string version);

    /// <summary>
    /// Reports that a newer SPT release is available.
    /// </summary>
    /// <param name="latest">The latest SPT version metadata.</param>
    void SptUpdateAvailable(SptVersionResult latest);

    /// <summary>
    /// Reports the result of checking for a CheckModsExtended application update.
    /// </summary>
    /// <param name="result">The application update check result.</param>
    /// <param name="sptVersion">Optional SPT version context.</param>
    void CheckModsExtendedUpdate(CheckModsExtendedUpdateResult result, SemanticVersioning.Version? sptVersion = null);

    /// <summary>Reports that no installed mods were found.</summary>
    void NoModsFound();

    /// <summary>
    /// Renders an unhandled or fatal exception.
    /// </summary>
    /// <param name="ex">The exception to render.</param>
    void Exception(Exception ex);

    /// <summary>
    /// Reports how many community ignore entries were merged into the local store.
    /// </summary>
    /// <param name="added">The number of entries added.</param>
    void RemoteIgnoresMerged(int added);

    /// <summary>Reports that the remote community ignore list could not be fetched.</summary>
    void RemoteIgnoresUnavailable();

    /// <summary>
    /// Reports how many mod update pages were opened in the browser.
    /// </summary>
    /// <param name="opened">The number of pages opened successfully.</param>
    /// <param name="total">The total number of pages attempted.</param>
    void UpdatePagesOpened(int opened, int total);

    /// <summary>
    /// Reports the outcome of opening a false-positive ignore report link.
    /// </summary>
    /// <param name="url">The issue report URL.</param>
    /// <param name="browserOpened">Whether the browser launched successfully.</param>
    /// <param name="prefilled">Whether the report URL contained prefilled entries.</param>
    void IgnoreReportOpened(string url, bool browserOpened, bool prefilled);

    /// <summary>
    /// Renders the application footer containing version, build hash, and log file location.
    /// </summary>
    /// <param name="version">The application semantic version.</param>
    /// <param name="hash">The short Git commit hash.</param>
    /// <param name="logFilePath">The path to the log file.</param>
    void ApplicationFooter(string version, string hash, string logFilePath);

    /// <summary>
    /// Reports that an update suppression already exists in the ignore store.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="localVersion">The installed local version.</param>
    /// <param name="latestVersion">The remote latest version.</param>
    void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion);

    /// <summary>
    /// Reports that an update suppression was added to the ignore store.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="localVersion">The installed local version.</param>
    /// <param name="latestVersion">The remote latest version.</param>
    void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion);

    /// <summary>
    /// Reports that no ignore entries matched the specified mod ID for removal.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    void IgnoreRemoveNotFound(int apiModId);

    /// <summary>
    /// Reports that ignore entries for the specified mod ID were removed.
    /// </summary>
    /// <param name="removedCount">The number of removed entries.</param>
    /// <param name="apiModId">The Forge API mod ID.</param>
    void IgnoreRemoveSuccess(int removedCount, int apiModId);
}
