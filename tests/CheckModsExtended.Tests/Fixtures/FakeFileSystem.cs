using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Utils;

namespace CheckModsExtended.Tests.Fixtures;

public class FakeFileSystem : IFileSystem
{
    public readonly Dictionary<string, byte[]> Files = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Directories = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> ReparsePointDirectories = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<Stream> OpenedStreams = [];

    public readonly HashSet<string> UnauthorizedPaths = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> PathsToThrowIOException = new(StringComparer.OrdinalIgnoreCase);

    private void ThrowIfFaulted(string path)
    {
        if (UnauthorizedPaths.Contains(path))
        {
            throw new UnauthorizedAccessException("Access denied");
        }

        if (PathsToThrowIOException.Contains(path))
        {
            throw new IOException("IO Exception");
        }
    }

    public bool FileExists(string path)
    {
        ThrowIfFaulted(path);
        return Files.ContainsKey(path);
    }

    public Stream OpenRead(string path)
    {
        ThrowIfFaulted(path);

        if (!Files.TryGetValue(path, out var content))
        {
            throw new FileNotFoundException("File not found.", path);
        }

        var ms = new MemoryStream(content, writable: false);
        OpenedStreams.Add(ms);
        return ms;
    }

    public Stream Open(string path, FileMode mode, FileAccess access, FileShare share)
    {
        ThrowIfFaulted(path);

        var canWrite = (access & FileAccess.Write) != 0;

        switch (mode)
        {
            case FileMode.CreateNew:
                if (Files.ContainsKey(path))
                {
                    throw new IOException($"The file '{path}' already exists.");
                }

                Files[path] = [];
                return CreateWritableStream(path, initialBytes: null);

            case FileMode.Create:
                Files[path] = [];
                return CreateWritableStream(path, initialBytes: null);

            case FileMode.Truncate:
                if (!Files.ContainsKey(path))
                {
                    throw new FileNotFoundException("File not found.", path);
                }

                Files[path] = [];
                return CreateWritableStream(path, initialBytes: null);

            case FileMode.OpenOrCreate:
                if (Files.TryGetValue(path, out var existingOrCreated))
                {
                    if (canWrite)
                    {
                        return CreateWritableStream(path, existingOrCreated);
                    }

                    var roStream = new MemoryStream(existingOrCreated, writable: false);
                    OpenedStreams.Add(roStream);
                    return roStream;
                }

                Files[path] = [];
                if (canWrite)
                {
                    return CreateWritableStream(path, initialBytes: null);
                }

                var emptyRoStream = new MemoryStream([], writable: false);
                OpenedStreams.Add(emptyRoStream);
                return emptyRoStream;

            case FileMode.Open:
                if (!Files.TryGetValue(path, out var existing))
                {
                    throw new FileNotFoundException("File not found.", path);
                }

                if (canWrite)
                {
                    return CreateWritableStream(path, existing);
                }

                var readStream = new MemoryStream(existing, writable: false);
                OpenedStreams.Add(readStream);
                return readStream;

            case FileMode.Append:
                var appendInitial = Files.TryGetValue(path, out var appendExisting) ? appendExisting : null;
                if (appendInitial is null)
                {
                    Files[path] = [];
                }

                var appendStream = CreateWritableStream(path, appendInitial);
                appendStream.Position = appendStream.Length;
                return appendStream;

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported FileMode.");
        }
    }

    private PersistOnDisposeMemoryStream CreateWritableStream(string path, byte[]? initialBytes)
    {
        var ms = new PersistOnDisposeMemoryStream(bytes => Files[path] = bytes, initialBytes);
        OpenedStreams.Add(ms);
        return ms;
    }

    private sealed class PersistOnDisposeMemoryStream : MemoryStream
    {
        private readonly Action<byte[]> _onDispose;
        private bool _persisted;

        public PersistOnDisposeMemoryStream(Action<byte[]> onDispose, byte[]? initialBytes)
        {
            _onDispose = onDispose;
            if (initialBytes is { Length: > 0 })
            {
                Write(initialBytes, 0, initialBytes.Length);
                Position = 0;
            }
        }

        public override void Flush()
        {
            base.Flush();
            _onDispose(ToArray());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_persisted)
            {
                _persisted = true;
                _onDispose(ToArray());
            }

            base.Dispose(disposing);
        }
    }

    public void DeleteFile(string path)
    {
        ThrowIfFaulted(path);
        Files.Remove(path);
    }

    public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
    {
        ThrowIfFaulted(path);

        if (!Files.TryGetValue(path, out var content))
        {
            throw new FileNotFoundException("File not found.", path);
        }

        return Task.FromResult(Encoding.UTF8.GetString(content));
    }

    public Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default)
    {
        ThrowIfFaulted(path);

        Files[path] = Encoding.UTF8.GetBytes(contents);
        return Task.CompletedTask;
    }

    public void MoveFile(string sourceFileName, string destFileName, bool overwrite)
    {
        ThrowIfFaulted(sourceFileName);
        ThrowIfFaulted(destFileName);

        if (!Files.TryGetValue(sourceFileName, out var content))
        {
            throw new FileNotFoundException("File not found.", sourceFileName);
        }

        if (Directories.Contains(destFileName))
        {
            throw new IOException($"Destination path '{destFileName}' is a directory.");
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
        ThrowIfFaulted(path);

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
        ThrowIfFaulted(path);

        if (!recursive)
        {
            Directories.Remove(path);
            ReparsePointDirectories.Remove(path);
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
        ThrowIfFaulted(path);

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
        ThrowIfFaulted(path);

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
                System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(
                    searchPattern,
                    Path.GetFileName(f),
                    ignoreCase: true
                )
            )
            .ToArray();
    }

    public string GetCurrentDirectory()
    {
        return Path.GetFullPath("MockDir");
    }

    public string GetFileVersion(string path)
    {
        ThrowIfFaulted(path);
        return "3.10.0";
    }

    public long GetFileLength(string path)
    {
        ThrowIfFaulted(path);
        return Files.TryGetValue(path, out var c) ? c.Length : 0;
    }

    public bool IsDirectoryReparsePoint(string path)
    {
        ThrowIfFaulted(path);
        return ReparsePointDirectories.Contains(path);
    }
}
