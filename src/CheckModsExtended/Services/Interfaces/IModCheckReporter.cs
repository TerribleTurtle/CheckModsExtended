using CheckModsExtended.Models;

namespace CheckModsExtended.Services.Interfaces;

/// <summary>
/// Renders the user-facing console output for the mod-check workflow.
/// </summary>
public interface IModCheckReporter : ILoggingReporter, IResultRenderer, IUserPromptService
{
    /// <summary>
    /// Gets a value indicating whether interactive console prompts can be shown.
    /// </summary>
    bool IsInteractive { get; }
}
