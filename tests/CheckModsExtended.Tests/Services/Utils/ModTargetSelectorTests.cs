using CheckModsExtended.Models;
using CheckModsExtended.Services.Utils;
using Xunit;

namespace CheckModsExtended.Tests.Services.Utils;

public sealed class ModTargetSelectorTests
{
    private static Mod CreateMod(
        string guid,
        string name,
        string filePath,
        int? apiModId = null,
        string? apiName = null,
        string[]? alternateGuids = null
    )
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = guid,
                LocalName = name,
                FilePath = filePath,
                LocalAuthor = "Author",
                IsServerMod = false,
                LocalVersion = "1.0.0",
                AlternateGuids = alternateGuids ?? [],
            },
            Api = new ForgeApiMetadata { ApiModId = apiModId, ApiName = apiName },
        };
    }

    [Fact]
    public void FilterByQuery_PrefersExactMatchesOverSubstringMatches()
    {
        var exact = CreateMod("com.test.core", "Core", "plugins/Core.dll", apiModId: 10);
        var substring = CreateMod("com.test.coreplus", "Core Plus", "plugins/CorePlus.dll", apiModId: 20);

        var result = ModTargetSelector.FilterByQuery([substring, exact], "core");

        var single = Assert.Single(result);
        Assert.Equal(10, single.Api.ApiModId);
    }

    [Fact]
    public void FilterByQuery_MatchesApiModIdGuidAlternateGuidAndSubstringFallback()
    {
        var mod = CreateMod(
            "com.test.primary",
            "Tactical Flashlight",
            "plugins/Flashlight.dll",
            apiModId: 42,
            alternateGuids: ["com.test.alt"]
        );

        Assert.Single(ModTargetSelector.FilterByQuery([mod], "42"));
        Assert.Single(ModTargetSelector.FilterByQuery([mod], "COM.TEST.PRIMARY"));
        Assert.Single(ModTargetSelector.FilterByQuery([mod], "com.test.alt"));
        Assert.Single(ModTargetSelector.FilterByQuery([mod], "flashlight"));
    }

    [Fact]
    public void Deduplicate_CollapsesSharedApiModIdWhenEnabledAndNormalizesPathsWhenNull()
    {
        var serverPart = CreateMod("com.test.s", "Paired", @"user\mods\Paired\package.json", apiModId: 99);
        var clientPart = CreateMod("com.test.c", "Paired", "BepInEx/plugins/Paired.dll", apiModId: 99);
        var unmatchedWin = CreateMod("com.test.u", "LocalOnly", @"BepInEx\plugins\LocalOnly.dll");
        var unmatchedUnix = CreateMod("COM.TEST.U", "LocalOnly", "BepInEx/plugins/LocalOnly.dll");
        var unmatchedOtherDir = CreateMod("com.test.u", "LocalOnly", "BepInEx/plugins/copy/LocalOnly.dll");

        var collapsed = ModTargetSelector.Deduplicate(
            [serverPart, clientPart, unmatchedWin, unmatchedUnix, unmatchedOtherDir],
            collapseSharedApiModId: true
        );
        Assert.Equal(3, collapsed.Count);
        Assert.Same(serverPart, collapsed[0]);
        Assert.Same(unmatchedWin, collapsed[1]);
        Assert.Same(unmatchedOtherDir, collapsed[2]);

        var preserved = ModTargetSelector.Deduplicate(
            [serverPart, clientPart, unmatchedWin, unmatchedUnix],
            collapseSharedApiModId: false
        );
        Assert.Equal(3, preserved.Count);
        Assert.Same(serverPart, preserved[0]);
        Assert.Same(clientPart, preserved[1]);
        Assert.Same(unmatchedWin, preserved[2]);
    }
}
