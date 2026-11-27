using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Tests.Fixtures;

public class FakeFileSystem : IFileSystem
{
    public readonly Dictionary<string, byte[]> Files = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Directories = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<Stream> OpenedStreams = [];

    public readonly System.Collections.Generic.HashSet<string> UnauthorizedPaths = new(
        System.StringComparer.OrdinalIgnoreCase
    );
    public readonly System.Collections.Generic.HashSet<string> PathsToThrowIOException = new(
        System.StringComparer.OrdinalIgnoreCase
    );

    public bool FileExists(string path)
    {
        if (UnauthorizedPaths.Contains(path))
        {
            throw new System.UnauthorizedAccessException("Access denied");
        }
        if (PathsToThrowIOException.Contains(path))
        {
            throw new System.IO.IOException("IO Exception");
        }

        return Files.ContainsKey(path);
    }

    public Stream OpenRead(string path)
    {
        if (!Files.TryGetValue(path, out var content))
        {
            throw new FileNotFoundException("File not found.", path);
        }

        var ms = new MemoryStream(content);
        OpenedStreams.Add(ms);
        return ms;
    }

    public Stream Open(string path, FileMode mode, FileAccess access, FileShare share)
    {
        if (mode == FileMode.Create || mode == FileMode.OpenOrCreate)
        {
            var ms = new PersistOnDisposeMemoryStream(bytes => Files[path] = bytes);
            OpenedStreams.Add(ms);
            return ms;
        }
        return OpenRead(path);
    }

    private sealed class PersistOnDisposeMemoryStream(Action<byte[]> onDispose) : MemoryStream
    {
        private bool _persisted;

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_persisted)
            {
                _persisted = true;
                onDispose(ToArray());
            }

            base.Dispose(disposing);
        }
    }

    public void DeleteFile(string path)
    {
        Files.Remove(path);
    }

    public Task DeleteFileAsync(string path, CancellationToken cancellationToken = default)
    {
        Files.Remove(path);
        return Task.CompletedTask;
    }

    public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
    {
        if (UnauthorizedPaths.Contains(path))
        {
            throw new System.UnauthorizedAccessException("Access denied");
        }
        if (PathsToThrowIOException.Contains(path))
        {
            throw new System.IO.IOException("IO Exception");
        }

        if (!Files.TryGetValue(path, out var content))
        {
            throw new FileNotFoundException("File not found.", path);
        }

        return Task.FromResult(System.Text.Encoding.UTF8.GetString(content));
    }

    public Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default)
    {
        if (UnauthorizedPaths.Contains(path))
        {
            throw new System.UnauthorizedAccessException("Access denied");
        }
        if (PathsToThrowIOException.Contains(path))
        {
            throw new System.IO.IOException("IO Exception");
        }

        Files[path] = System.Text.Encoding.UTF8.GetBytes(contents);
        return Task.CompletedTask;
    }

    public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
    {
        if (!Files.TryGetValue(sourceFileName, out var content))
        {
            throw new FileNotFoundException("File not found.", sourceFileName);
        }

        if (!overwrite && Files.ContainsKey(destFileName))
        {
            throw new IOException("File already exists.");
        }

        Files[destFileName] = content;
        Files.Remove(sourceFileName);
    }

    public void CreateDirectory(string path)
    {
        var current = path;
        while (!string.IsNullOrEmpty(current))
        {
            Directories.Add(current);
            current = Path.GetDirectoryName(current);
        }
    }

    public bool DirectoryExists(string path)
    {
        return Directories.Contains(path);
    }

    public void DeleteDirectory(string path, bool recursive)
    {
        if (!recursive)
        {
            Directories.Remove(path);
            return;
        }

        var normalizedPath =
            path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (
            var file in Files.Keys.Where(f => f.StartsWith(normalizedPath, StringComparison.OrdinalIgnoreCase)).ToList()
        )
        {
            Files.Remove(file);
        }

        foreach (
            var dir in Directories
                .Where(d =>
                    string.Equals(d, path, StringComparison.OrdinalIgnoreCase)
                    || d.StartsWith(normalizedPath, StringComparison.OrdinalIgnoreCase)
                )
                .ToList()
        )
        {
            Directories.Remove(dir);
        }
    }

    public string[] GetDirectories(string path)
    {
        var normalizedPath =
            path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Directories
            .Where(d =>
                !string.Equals(d, path, StringComparison.OrdinalIgnoreCase)
                && d.StartsWith(normalizedPath, StringComparison.OrdinalIgnoreCase)
            )
            .Where(d =>
                d.Substring(normalizedPath.Length)
                    .IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) == -1
            )
            .ToArray();
    }

    public string[] GetFiles(string path, string searchPattern, SearchOption searchOption)
    {
        var normalizedPath =
            path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Files
            .Keys.Where(f => f.StartsWith(normalizedPath, StringComparison.OrdinalIgnoreCase))
            .Where(f =>
                searchOption == SearchOption.AllDirectories
                || f.Substring(normalizedPath.Length)
                    .IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) == -1
            )
            .Where(f =>
            {
                if (searchPattern == "*")
                {
                    return true;
                }

                if (
                    searchPattern.StartsWith("*")
                    && f.EndsWith(searchPattern.Substring(1), StringComparison.OrdinalIgnoreCase)
                )
                {
                    return true;
                }

                return true; // Simplified pattern matching
            })
            .ToArray();
    }

    public string GetCurrentDirectory()
    {
        return Path.GetFullPath("MockDir");
    }

    public string GetFileVersion(string path)
    {
        if (PathsToThrowIOException.Contains(path))
            throw new System.IO.IOException("IO Error");
        return "3.10.0";
    }

    public long GetFileLength(string path)
    {
        return Files.TryGetValue(path, out var c) ? c.Length : 0;
    }
}
