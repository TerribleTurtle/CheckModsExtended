using CheckModsExtended.Models;
using Xunit;

namespace CheckModsExtended.Tests.Models;

public sealed class ModExtensionsTests
{
    [Fact]
    public void IsEligibleForInstall_returns_false_for_update_available_without_download_link()
    {
        var modWithNullLink = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.example.mod",
                LocalName = "ExampleMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                IsServerMod = true,
                FilePath = "user/mods/ExampleMod/package.json",
            },
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = null,
            },
        };

        var modWithWhitespaceLink = modWithNullLink with
        {
            Update = modWithNullLink.Update with { DownloadLink = "   " },
        };

        Assert.False(modWithNullLink.IsEligibleForInstall());
        Assert.False(modWithWhitespaceLink.IsEligibleForInstall());
    }

    [Fact]
    public void IsEligibleForInstall_returns_true_for_update_available_with_download_link()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "com.example.mod",
                LocalName = "ExampleMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
                IsServerMod = true,
                FilePath = "user/mods/ExampleMod/package.json",
            },
            Update = new ModUpdateState
            {
                UpdateStatus = UpdateStatus.UpdateAvailable,
                LatestVersion = "2.0.0",
                DownloadLink = "https://sp-mod.com/mod/download/1/example-mod/2.0.0",
            },
        };

        Assert.True(mod.IsEligibleForInstall());
    }
}
