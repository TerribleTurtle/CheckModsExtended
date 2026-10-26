using System;
using System.IO;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Utils;
using Xunit;

namespace CheckModsExtended.Tests.Services;

/// <summary>
/// Unit tests for <see cref="FolderPickerService"/>.
/// </summary>
public sealed class FolderPickerServiceTests
{
    [Fact]
    public void Browse_directory_lists_subdirectories_and_orders_spt_roots_first()
    {
        var tempRoot = Directory.CreateTempSubdirectory("cme-folder-browse-");
        try
        {
            var alphaDir = Path.Combine(tempRoot.FullName, "AlphaFolder");
            var sptDir = Path.Combine(tempRoot.FullName, "ZetaSptInstall");
            var nestedSptParent = Path.Combine(tempRoot.FullName, "BetaSpt4Root");
            var nestedSptSub = Path.Combine(nestedSptParent, "SPT");
            var hiddenDir = Path.Combine(tempRoot.FullName, ".git");
            var dollarDir = Path.Combine(tempRoot.FullName, "$Recycle.Bin");

            Directory.CreateDirectory(alphaDir);
            Directory.CreateDirectory(sptDir);
            Directory.CreateDirectory(nestedSptSub);
            Directory.CreateDirectory(hiddenDir);
            Directory.CreateDirectory(dollarDir);

            File.WriteAllText(Path.Combine(sptDir, "SPT.Server.exe"), string.Empty);
            File.WriteAllText(Path.Combine(nestedSptSub, "SPTarkov.Server.Core.dll"), string.Empty);

            var service = new FolderPickerService(new FileSystem(), new FakeLogger<FolderPickerService>());
            var result = service.BrowseDirectory(tempRoot.FullName);

            Assert.Equal(Path.GetFullPath(tempRoot.FullName), result.CurrentPath);
            Assert.NotNull(result.ParentPath);
            Assert.False(result.IsCurrentSptRoot);
            Assert.NotEmpty(result.Drives);

            Assert.Equal(3, result.Directories.Count);
            Assert.Equal("BetaSpt4Root", result.Directories[0].Name);
            Assert.True(result.Directories[0].IsSptRoot);
            Assert.Equal("ZetaSptInstall", result.Directories[1].Name);
            Assert.True(result.Directories[1].IsSptRoot);
            Assert.Equal("AlphaFolder", result.Directories[2].Name);
            Assert.False(result.Directories[2].IsSptRoot);
        }
        finally
        {
            if (Directory.Exists(tempRoot.FullName))
            {
                Directory.Delete(tempRoot.FullName, recursive: true);
            }
        }
    }

    [Fact]
    public void Browse_directory_marks_current_directory_as_spt_root_when_core_file_exists()
    {
        var tempRoot = Directory.CreateTempSubdirectory("cme-folder-spt-current-");
        try
        {
            File.WriteAllText(Path.Combine(tempRoot.FullName, "SPT.Server.exe"), string.Empty);

            var service = new FolderPickerService(new FileSystem(), new FakeLogger<FolderPickerService>());
            var result = service.BrowseDirectory(tempRoot.FullName);

            Assert.True(result.IsCurrentSptRoot);
        }
        finally
        {
            if (Directory.Exists(tempRoot.FullName))
            {
                Directory.Delete(tempRoot.FullName, recursive: true);
            }
        }
    }
}
