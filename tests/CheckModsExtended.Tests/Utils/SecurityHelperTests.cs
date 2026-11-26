using System;
using System.IO;
using CheckModsExtended.Tests.Fixtures;
using CheckModsExtended.Utils;
using Xunit;

namespace CheckModsExtended.Tests.Utils;

public class SecurityHelperTests
{
    [Fact]
    public void get_safe_path_returns_null_for_empty_input()
    {
        Assert.Null(SecurityHelper.GetSafePath(null));
        Assert.Null(SecurityHelper.GetSafePath(""));
        Assert.Null(SecurityHelper.GetSafePath("   "));
    }

    [Fact]
    public void get_safe_path_resolves_absolute_path_when_no_base_path()
    {
        var input = "some_folder/test.txt";
        var result = SecurityHelper.GetSafePath(input);
        Assert.NotNull(result);
        Assert.True(Path.IsPathRooted(result));
    }

    [Fact]
    public void get_safe_path_resolves_path_within_base_path()
    {
        var basePath = Environment.CurrentDirectory;
        var input = "test.txt";
        var expected = Path.GetFullPath("test.txt", basePath);

        var result = SecurityHelper.GetSafePath(input, basePath);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void get_safe_path_rejects_directory_traversal_above_base()
    {
        var basePath = Path.Combine(Environment.CurrentDirectory, "AppBase");
        var input = "../outside.txt";

        var result = SecurityHelper.GetSafePath(input, basePath);

        Assert.Null(result);
    }

    [Fact]
    public void get_safe_path_rejects_absolute_path_outside_base()
    {
        var basePath = Path.Combine(Environment.CurrentDirectory, "AppBase");
        var input = Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory)!, "Windows", "System32", "cmd.exe");

        var result = SecurityHelper.GetSafePath(input, basePath);

        Assert.Null(result);
    }

    [Fact]
    public void get_safe_path_accepts_traversal_that_stays_within_base()
    {
        var basePath = Path.Combine(Environment.CurrentDirectory, "AppBase");
        var input = "subfolder/../test.txt";

        var result = SecurityHelper.GetSafePath(input, basePath);

        Assert.NotNull(result);
        var expected = Path.GetFullPath(Path.Combine(basePath, "test.txt"));
        Assert.Equal(expected, result);
    }

    [Fact]
    public void is_valid_system_open_target_accepts_https_and_http_loopback()
    {
        Assert.True(SecurityHelper.IsValidSystemOpenTarget("https://sp-tarkov.com/mod/123"));
        Assert.True(SecurityHelper.IsValidSystemOpenTarget("http://localhost:37194"));
        Assert.True(SecurityHelper.IsValidSystemOpenTarget("http://127.0.0.1:37194"));
        Assert.True(SecurityHelper.IsValidSystemOpenTarget("http://[::1]:37194"));
    }

    [Fact]
    public void is_valid_system_open_target_rejects_http_non_loopback()
    {
        Assert.False(SecurityHelper.IsValidSystemOpenTarget("http://sp-tarkov.com"));
        Assert.False(SecurityHelper.IsValidSystemOpenTarget("http://192.168.1.1:8080"));
    }

    [Fact]
    public void is_valid_system_open_target_rejects_unc_paths()
    {
        Assert.False(SecurityHelper.IsValidSystemOpenTarget(@"\\remote-share\folder"));
        Assert.False(SecurityHelper.IsValidSystemOpenTarget("//remote-share/folder"));
    }

    [Fact]
    public void is_valid_system_open_target_accepts_existing_directory()
    {
        var dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "SPT", "user", "mods"));
        var fileSystem = new FakeFileSystem();
        fileSystem.CreateDirectory(dir);

        var result = SecurityHelper.IsValidSystemOpenTarget(dir, fileSystem: fileSystem);

        Assert.True(result);
    }

    [Fact]
    public void is_valid_system_open_target_rejects_file_or_executable()
    {
        var filePath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "SPT", "malicious.exe"));
        var fileSystem = new FakeFileSystem();
        fileSystem.Files[filePath] = [0x4D, 0x5A];

        var result = SecurityHelper.IsValidSystemOpenTarget(filePath, fileSystem: fileSystem);

        Assert.False(result);
    }

    [Fact]
    public void is_valid_system_open_target_rejects_null_or_empty()
    {
        Assert.False(SecurityHelper.IsValidSystemOpenTarget(null));
        Assert.False(SecurityHelper.IsValidSystemOpenTarget(""));
        Assert.False(SecurityHelper.IsValidSystemOpenTarget("   "));
    }

    [Fact]
    public void is_valid_system_open_target_rejects_traversal_outside_base()
    {
        var baseDir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "SPT", "user", "mods"));
        var sysDir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Windows", "System32"));
        var traversalTarget = Path.Combine(baseDir, "..", "..", "..", "Windows", "System32");

        var fileSystem = new FakeFileSystem();
        fileSystem.CreateDirectory(baseDir);
        fileSystem.CreateDirectory(sysDir);

        var result = SecurityHelper.IsValidSystemOpenTarget(
            traversalTarget,
            allowedBaseDirectory: baseDir,
            fileSystem: fileSystem
        );

        Assert.False(result);
    }

    [Fact]
    public void get_safe_path_rejects_unc_paths_without_base_path()
    {
        Assert.Null(SecurityHelper.GetSafePath(@"\\remote-share\folder"));
        Assert.Null(SecurityHelper.GetSafePath("//remote-share/folder"));
        Assert.Null(SecurityHelper.GetSafePath(@"   \\remote-share\folder   "));
    }

    [Fact]
    public void get_safe_path_rejects_unc_paths_with_base_path()
    {
        Assert.Null(SecurityHelper.GetSafePath(@"\\remote-share\folder", @"C:\AppBase"));
        Assert.Null(SecurityHelper.GetSafePath("subfolder", @"\\remote-share\folder"));
        Assert.Null(SecurityHelper.GetSafePath("//remote-share/folder", @"C:\AppBase"));
    }

    [Fact]
    public void contains_traversal_segment_rejects_parent_and_drive_relative_while_allowing_dot_dot_names()
    {
        Assert.True(SecurityHelper.ContainsTraversalSegment("../secret"));
        Assert.True(SecurityHelper.ContainsTraversalSegment(@"C:\Games\..\secret"));
        Assert.True(SecurityHelper.ContainsTraversalSegment(@"C:..\secret"));
        Assert.False(SecurityHelper.ContainsTraversalSegment(@"C:\Data\SPT..Backup"));

        var appPaths = new CheckModsExtended.Configuration.AppPaths
        {
            AppDataDirectory = Path.Combine(Path.GetTempPath(), "SPT..Data"),
        };
        Assert.EndsWith("SPT..Data", appPaths.AppDataDirectory);
        Assert.Throws<System.ArgumentException>(() =>
        {
            appPaths.AppDataDirectory = @"C:..\escape";
        });
    }
}
