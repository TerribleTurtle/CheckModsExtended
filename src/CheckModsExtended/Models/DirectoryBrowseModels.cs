using System.Collections.Generic;

namespace CheckModsExtended.Models;

/// <summary>
/// Represents a single subdirectory entry returned when browsing local folders.
/// </summary>
/// <param name="Name">The folder display name.</param>
/// <param name="Path">The full absolute path to the folder.</param>
/// <param name="IsSptRoot">Whether this folder appears to contain an SPT installation.</param>
public sealed record DirectoryEntryDto(string Name, string Path, bool IsSptRoot);

/// <summary>
/// Response returned from the directory browsing operation.
/// </summary>
/// <param name="CurrentPath">The normalized absolute path currently being browsed.</param>
/// <param name="ParentPath">The parent directory path, or null if at the filesystem root.</param>
/// <param name="IsCurrentSptRoot">Whether the current directory appears to contain an SPT installation.</param>
/// <param name="Drives">Available local drive roots on the host system.</param>
/// <param name="Directories">Immediate subdirectories within the current directory.</param>
public sealed record DirectoryBrowseResponse(
    string CurrentPath,
    string? ParentPath,
    bool IsCurrentSptRoot,
    IReadOnlyList<string> Drives,
    IReadOnlyList<DirectoryEntryDto> Directories
);
