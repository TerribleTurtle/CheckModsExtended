using System;
using System.Collections.Generic;
using System.Linq;

namespace CheckModsExtended.Models;

/// <summary>
/// An immutable wrapper for startup command-line arguments injected via dependency injection.
/// </summary>
public sealed record CommandLineArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CommandLineArgs"/> class.
    /// </summary>
    /// <param name="args">The initial command-line arguments.</param>
    public CommandLineArgs(IEnumerable<string> args)
    {
        Args = Array.AsReadOnly(args?.ToArray() ?? []);
    }

    /// <summary>
    /// Gets the immutable startup command-line arguments.
    /// </summary>
    public IReadOnlyList<string> Args { get; }
}
