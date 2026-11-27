using System.IO;
using CheckModsExtended.Services.Utils;
using CheckModsExtended.Tests.Fixtures;
using Xunit;

namespace CheckModsExtended.Tests.Services.Utils;

public sealed class ModPathUtilsTests
{
    [Fact]
    public void ContainsSptServerExecutable_detects_all_known_server_executables()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "spt-path-utils-test");

        foreach (var exe in ModPathUtils.SptServerExecutables)
        {
            var fs = new FakeFileSystem();
            fs.Files[Path.Combine(baseDir, exe)] = [];

            Assert.True(ModPathUtils.ContainsSptServerExecutable(baseDir, fs));
            Assert.Equal(Path.Combine(baseDir, exe), ModPathUtils.FindFirstSptServerExecutable(baseDir, fs));
        }

        Assert.False(ModPathUtils.ContainsSptServerExecutable(baseDir, new FakeFileSystem()));
    }

    [Fact]
    public void TryResolveClientBepInExRoot_resolves_standard_and_split_layouts_including_custom_server_folder()
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), "spt-split-game");
        var customServerDir = Path.Combine(gameRoot, "CustomServerDir");
        var parentBepInEx = Path.Combine(gameRoot, "BepInEx");

        var fs = new FakeFileSystem();
        fs.Directories.Add(gameRoot);
        fs.Directories.Add(customServerDir);
        fs.Directories.Add(parentBepInEx);

        Assert.Equal(parentBepInEx, ModPathUtils.TryResolveClientBepInExRoot(customServerDir, fs));
        Assert.Equal(gameRoot, ModPathUtils.ResolveClientRoot(customServerDir, fs));
        Assert.Equal(parentBepInEx, ModPathUtils.TryResolveClientBepInExRoot(gameRoot, fs));
    }

    [Fact]
    public void TryResolveClientBepInExRoot_returns_null_when_no_bepinex_exists()
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), "spt-no-bepinex");
        var serverDir = Path.Combine(gameRoot, "SPT");

        var fs = new FakeFileSystem();
        fs.Directories.Add(gameRoot);
        fs.Directories.Add(serverDir);
        fs.Files[Path.Combine(gameRoot, "EscapeFromTarkov.exe")] = [];

        Assert.Equal(gameRoot, ModPathUtils.ResolveClientRoot(serverDir, fs));
        Assert.Null(ModPathUtils.TryResolveClientBepInExRoot(serverDir, fs));
    }
}
