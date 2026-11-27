using System;
using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Renders standard text output and headings for the CLI.
/// </summary>
public interface ITextRenderer
{
    /// <summary>Renders the application ASCII banner and tagline.</summary>
    void Banner();

    /// <summary>Renders a horizontal divider rule.</summary>
    void Rule();

    /// <summary>Writes a blank line.</summary>
    void Blank();

    /// <summary>
    /// Renders a section heading.
    /// </summary>
    /// <param name="text">The heading text.</param>
    void Heading(string text);

    /// <summary>
    /// Renders an informational status message.
    /// </summary>
    /// <param name="text">The status message.</param>
    void Status(string text);

    /// <summary>
    /// Renders a success message.
    /// </summary>
    /// <param name="text">The success message.</param>
    void Success(string text);

    /// <summary>
    /// Renders a warning message.
    /// </summary>
    /// <param name="text">The warning message.</param>
    void Warning(string text);

    /// <summary>
    /// Renders an error message.
    /// </summary>
    /// <param name="text">The error message.</param>
    void Error(string text);

    /// <summary>
    /// Renders an <see cref="CheckModsExtended.Models.ApiError"/> message.
    /// </summary>
    /// <param name="error">The API error to render.</param>
    void ApiError(CheckModsExtended.Models.ApiError error);

    /// <summary>
    /// Renders an exception.
    /// </summary>
    /// <param name="ex">The exception to render.</param>
    void Exception(Exception ex);

    /// <summary>
    /// Renders a warning that a mod DLL could not be read.
    /// </summary>
    /// <param name="fileName">The DLL file name.</param>
    /// <param name="reason">The reason the DLL could not be read.</param>
    void CouldNotReadModDll(string fileName, string reason);

    /// <summary>
    /// Renders an error indicating the SPT version could not be read.
    /// </summary>
    /// <param name="reason">The failure reason.</param>
    void CouldNotReadSptVersion(string reason);

    /// <summary>
    /// Renders a notice that the BepInEx plugins directory was not found.
    /// </summary>
    /// <param name="path">The expected directory path.</param>
    void PluginsDirectoryNotFound(string path);

    /// <summary>
    /// Renders the resolved SPT installation path.
    /// </summary>
    /// <param name="path">The SPT directory path.</param>
    void UsingPath(string path);

    /// <summary>
    /// Renders an error indicating the specified directory does not exist.
    /// </summary>
    /// <param name="path">The missing directory path.</param>
    void DirectoryDoesNotExist(string path);

    /// <summary>
    /// Renders a status message indicating SPT version validation has started.
    /// </summary>
    /// <param name="version">The SPT version string.</param>
    void ValidatingSptVersion(string version);

    /// <summary>
    /// Renders a confirmation message that the SPT version was validated.
    /// </summary>
    /// <param name="version">The validated SPT version string.</param>
    void SptVersionValidated(string version);

    /// <summary>
    /// Renders a notice that a newer SPT version is available.
    /// </summary>
    /// <param name="latest">The latest SPT version metadata.</param>
    void SptUpdateAvailable(SptVersionResult latest);

    /// <summary>
    /// Renders the outcome of the CheckModsExtended application update check.
    /// </summary>
    /// <param name="result">The application update check result.</param>
    /// <param name="sptVersion">Optional SPT version context.</param>
    void CheckModsExtendedUpdate(CheckModsExtendedUpdateResult result, SemanticVersioning.Version? sptVersion = null);

    /// <summary>Renders a notice that no installed mods were found.</summary>
    void NoModsFound();

    /// <summary>
    /// Renders a confirmation of merged community ignore entries.
    /// </summary>
    /// <param name="added">The number of merged entries.</param>
    void RemoteIgnoresMerged(int added);

    /// <summary>Renders a notice that the remote community ignore list was unavailable.</summary>
    void RemoteIgnoresUnavailable();

    /// <summary>
    /// Renders the count of mod update pages opened in the browser.
    /// </summary>
    /// <param name="opened">The number of pages opened.</param>
    /// <param name="total">The total number of pages attempted.</param>
    void UpdatePagesOpened(int opened, int total);

    /// <summary>
    /// Renders the result of opening a false-positive ignore report URL.
    /// </summary>
    /// <param name="url">The report URL.</param>
    /// <param name="browserOpened">Whether the browser launched successfully.</param>
    /// <param name="prefilled">Whether the report URL contained prefilled entries.</param>
    void IgnoreReportOpened(string url, bool browserOpened, bool prefilled);

    /// <summary>
    /// Renders the application footer with version, build hash, and log path.
    /// </summary>
    /// <param name="version">The application semantic version.</param>
    /// <param name="hash">The short Git commit hash.</param>
    /// <param name="logFilePath">The path to the log file.</param>
    void ApplicationFooter(string version, string hash, string logFilePath);

    /// <summary>
    /// Renders a notice that the specified mod update is already ignored.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="localVersion">The locally installed version.</param>
    /// <param name="latestVersion">The remote latest version.</param>
    void IgnoreAddAlreadyIgnored(int apiModId, string localVersion, string latestVersion);

    /// <summary>
    /// Renders a confirmation that the specified mod update was added to the ignore list.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    /// <param name="localVersion">The locally installed version.</param>
    /// <param name="latestVersion">The remote latest version.</param>
    void IgnoreAddSuccess(int apiModId, string localVersion, string latestVersion);

    /// <summary>
    /// Renders a notice that no ignore entries were found for the specified mod ID.
    /// </summary>
    /// <param name="apiModId">The Forge API mod ID.</param>
    void IgnoreRemoveNotFound(int apiModId);

    /// <summary>
    /// Renders a confirmation that ignore entries for the specified mod ID were removed.
    /// </summary>
    /// <param name="removedCount">The number of entries removed.</param>
    /// <param name="apiModId">The Forge API mod ID.</param>
    void IgnoreRemoveSuccess(int removedCount, int apiModId);
}
