using System;
using System.IO;
using System.Text;
using Xunit;

namespace CheckModsExtended.Tests.Fixtures;

public sealed class FakeFileSystemTests
{
    [Fact]
    public void Open_handles_create_create_new_truncate_open_or_create_and_open_modes()
    {
        var fs = new FakeFileSystem();
        var filePath = Path.Combine(Path.GetTempPath(), "fake-fs-modes", "sample.txt");

        // Create writes initial content
        using (var createStream = fs.Open(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            createStream.Write(Encoding.UTF8.GetBytes("alpha"));
        }

        Assert.Equal("alpha", Encoding.UTF8.GetString(fs.Files[filePath]));

        // CreateNew throws when file exists, succeeds when absent
        Assert.Throws<IOException>(() => fs.Open(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None));
        var newPath = Path.Combine(Path.GetTempPath(), "fake-fs-modes", "created-new.txt");
        using (var createNewStream = fs.Open(newPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            createNewStream.Write(Encoding.UTF8.GetBytes("bravo"));
        }

        Assert.Equal("bravo", Encoding.UTF8.GetString(fs.Files[newPath]));

        // OpenOrCreate preserves existing bytes and supports expandable ReadWrite updates
        using (var openOrCreate = fs.Open(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            using var reader = new StreamReader(openOrCreate, Encoding.UTF8, leaveOpen: true);
            Assert.Equal("alpha", reader.ReadToEnd());
            var suffix = Encoding.UTF8.GetBytes("-extended");
            openOrCreate.Write(suffix, 0, suffix.Length);
        }

        Assert.Equal("alpha-extended", Encoding.UTF8.GetString(fs.Files[filePath]));

        // Open throws on missing file, reads/writes existing file
        var missingPath = Path.Combine(Path.GetTempPath(), "fake-fs-modes", "missing.txt");
        Assert.Throws<FileNotFoundException>(() =>
            fs.Open(missingPath, FileMode.Open, FileAccess.Read, FileShare.Read)
        );
        using (var openReadWrite = fs.Open(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            openReadWrite.SetLength(5);
        }

        Assert.Equal("alpha", Encoding.UTF8.GetString(fs.Files[filePath]));

        // Truncate throws on missing file, empties existing file
        Assert.Throws<FileNotFoundException>(() =>
            fs.Open(missingPath, FileMode.Truncate, FileAccess.Write, FileShare.None)
        );
        using (fs.Open(filePath, FileMode.Truncate, FileAccess.Write, FileShare.None)) { }

        Assert.Empty(fs.Files[filePath]);
    }

    [Fact]
    public void Fault_injection_sets_guard_stream_and_file_operations()
    {
        var fs = new FakeFileSystem();
        var unauthorizedPath = Path.Combine(Path.GetTempPath(), "fake-fs-faults", "denied.txt");
        var ioErrorPath = Path.Combine(Path.GetTempPath(), "fake-fs-faults", "ioerr.txt");
        fs.Files[unauthorizedPath] = [1, 2, 3];
        fs.Files[ioErrorPath] = [4, 5, 6];
        fs.UnauthorizedPaths.Add(unauthorizedPath);
        fs.PathsToThrowIOException.Add(ioErrorPath);

        Assert.Throws<UnauthorizedAccessException>(() => fs.OpenRead(unauthorizedPath));
        Assert.Throws<UnauthorizedAccessException>(() =>
            fs.Open(unauthorizedPath, FileMode.Open, FileAccess.Read, FileShare.Read)
        );
        Assert.Throws<UnauthorizedAccessException>(() => fs.DeleteFile(unauthorizedPath));
        Assert.Throws<UnauthorizedAccessException>(() => fs.GetFileVersion(unauthorizedPath));
        Assert.Throws<UnauthorizedAccessException>(() => fs.GetFileLength(unauthorizedPath));

        Assert.Throws<IOException>(() => fs.OpenRead(ioErrorPath));
        Assert.Throws<IOException>(() => fs.Open(ioErrorPath, FileMode.Create, FileAccess.Write, FileShare.None));
        Assert.Throws<IOException>(() => fs.MoveFile(ioErrorPath, unauthorizedPath, overwrite: true));
        Assert.Throws<IOException>(() => fs.GetFiles(ioErrorPath, "*", SearchOption.TopDirectoryOnly));
    }
}
