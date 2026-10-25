using System.Threading;

namespace CheckModsExtended.Models;

/// <summary>
/// A wrapper for command-line arguments to be injected via dependency injection.
/// </summary>
/// <param name="Args">The initial command-line arguments.</param>
public sealed record CommandLineArgs(string[] Args)
{
    private readonly Lock _lock = new();
    private string[] _args = Args;

    /// <summary>
    /// Gets the command-line arguments.
    /// </summary>
    public string[] Args
    {
        get
        {
            lock (_lock)
            {
                return _args;
            }
        }
    }

    /// <summary>
    /// Updates the command-line arguments with a new SPT installation path.
    /// </summary>
    /// <param name="sptPath">The new SPT installation path.</param>
    public void SetSptPath(string sptPath)
    {
        lock (_lock)
        {
            _args = [sptPath];
        }
    }
}
