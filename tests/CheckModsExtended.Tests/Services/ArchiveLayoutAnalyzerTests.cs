using System;
using System.IO;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ArchiveLayoutAnalyzerTests : IDisposable
{
    private readonly string _testRoot;
    private readonly string _stagingDirectory;
    private readonly string _sptDirectory;
    private readonly ArchiveLayoutAnalyzer _analyzer;

    public ArchiveLayoutAnalyzerTests()
    {
        _testRoot = Path.Combine(Path.GetTempPath(), "ArchiveLayoutAnalyzerTests_" + Guid.NewGuid().ToString("N"));
        _stagingDirectory = Path.Combine(_testRoot, "Staging");
        _sptDirectory = Path.Combine(_testRoot, "SPT");

        Directory.CreateDirectory(_stagingDirectory);
        Directory.CreateDirectory(_sptDirectory);

        _analyzer = new ArchiveLayoutAnalyzer(NullLogger<ArchiveLayoutAnalyzer>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testRoot))
        {
            try
            {
                Directory.Delete(_testRoot, true);
            }
            catch { }
        }
    }

    private static Mod CreateServerMod(string name = "TestServerMod", string version = "1.0.0")
    {
        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-guid-" + name,
                FilePath = $"user\\mods\\{name}\\package.json",
                IsServerMod = true,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = version,
            },
            Api = new ForgeApiMetadata { ApiName = name },
        };
    }

    private static Mod CreateClientMod(string name = "TestClientMod", string version = "1.0.0", bool loose = false)
    {
        var filePath = loose ? $"BepInEx\\plugins\\{name}.dll" : $"BepInEx\\plugins\\{name}\\{name}.dll";

        return new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-guid-" + name,
                FilePath = filePath,
                IsServerMod = false,
                LocalName = name,
                LocalAuthor = "Author",
                LocalVersion = version,
            },
            Api = new ForgeApiMetadata { ApiName = name },
        };
    }

    [Fact]
    public void AnalyzeStagingDirectory_UnwrapsSingleWrapperFolder_AndMapsRootRelative()
    {
        var mod = CreateServerMod("MyServerMod");
        var wrapperDir = Path.Combine(_stagingDirectory, "MyServerMod-v1.0.0", "user", "mods", "MyServerMod");
        Directory.CreateDirectory(wrapperDir);
        File.WriteAllText(Path.Combine(wrapperDir, "package.json"), "{\"name\":\"MyServerMod\"}");
        File.WriteAllText(Path.Combine(wrapperDir, "mod.js"), "console.log('mod');");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Equal(2, plan.Actions.Count);
        Assert.All(plan.Actions, a => Assert.True(a.IsServerComponent));

        var packageAction = Assert.Single(plan.Actions, a => a.TargetAbsolutePath.EndsWith("package.json"));
        Assert.Equal(
            Path.Combine(_sptDirectory, "user", "mods", "MyServerMod", "package.json"),
            packageAction.TargetAbsolutePath
        );
        Assert.False(packageAction.IsConfigFile);
        Assert.False(packageAction.WillWriteDotNew);
    }

    [Fact]
    public void AnalyzeStagingDirectory_DirectServerModLayout_MapsToExistingServerModDirectory()
    {
        var mod = CreateServerMod("ExistingMod");
        File.WriteAllText(Path.Combine(_stagingDirectory, "package.json"), "{\"name\":\"ExistingMod\"}");
        File.WriteAllText(Path.Combine(_stagingDirectory, "mod.js"), "console.log('update');");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Equal(2, plan.Actions.Count);
        Assert.All(plan.Actions, a => Assert.True(a.IsServerComponent));

        var expectedTargetDir = Path.Combine(_sptDirectory, "user", "mods", "ExistingMod");
        Assert.Contains(expectedTargetDir, plan.TargetDirectoriesToClean);
        Assert.All(
            plan.Actions,
            a => Assert.StartsWith(expectedTargetDir, a.TargetAbsolutePath, StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_DirectClientPluginLayout_MapsToExistingPluginDirectory()
    {
        var mod = CreateClientMod("CustomPlugin", loose: false);
        File.WriteAllText(Path.Combine(_stagingDirectory, "CustomPlugin.dll"), "DLLBYTES");
        File.WriteAllText(Path.Combine(_stagingDirectory, "plugin_settings.json"), "{}");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Equal(2, plan.Actions.Count);
        Assert.All(plan.Actions, a => Assert.False(a.IsServerComponent));

        var expectedTargetDir = Path.Combine(_sptDirectory, "BepInEx", "plugins", "CustomPlugin");
        Assert.Contains(expectedTargetDir, plan.TargetDirectoriesToClean);
        Assert.All(
            plan.Actions,
            a => Assert.StartsWith(expectedTargetDir, a.TargetAbsolutePath, StringComparison.OrdinalIgnoreCase)
        );

        var configAction = Assert.Single(plan.Actions, a => a.TargetAbsolutePath.EndsWith("plugin_settings.json"));
        Assert.True(configAction.IsConfigFile);
    }

    [Fact]
    public void AnalyzeStagingDirectory_LooseClientPlugin_NeverCleansPluginsRoot()
    {
        var mod = CreateClientMod("LoosePlugin", loose: true);
        File.WriteAllText(Path.Combine(_stagingDirectory, "LoosePlugin.dll"), "DLLBYTES");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Empty(plan.TargetDirectoriesToClean);

        var action = Assert.Single(plan.Actions);
        Assert.Equal(Path.Combine(_sptDirectory, "BepInEx", "plugins", "LoosePlugin.dll"), action.TargetAbsolutePath);
    }

    [Fact]
    public void AnalyzeStagingDirectory_SptSubfolder_StripsLeadingSptSegmentAndResolvesParentClientRoot()
    {
        // Setup split installation: GameRoot/BepInEx and GameRoot/SPT
        var gameRoot = Path.Combine(_testRoot, "GameRoot");
        var splitSptDir = Path.Combine(gameRoot, "SPT");
        var splitBepInExDir = Path.Combine(gameRoot, "BepInEx");
        Directory.CreateDirectory(splitSptDir);
        Directory.CreateDirectory(splitBepInExDir);

        var mod = CreateServerMod("DualComponentMod");

        var stagedSptUser = Path.Combine(_stagingDirectory, "SPT", "user", "mods", "DualComponentMod");
        var stagedSptClient = Path.Combine(_stagingDirectory, "SPT", "BepInEx", "plugins", "DualComponentMod");
        Directory.CreateDirectory(stagedSptUser);
        Directory.CreateDirectory(stagedSptClient);
        File.WriteAllText(Path.Combine(stagedSptUser, "package.json"), "{}");
        File.WriteAllText(Path.Combine(stagedSptClient, "DualComponentMod.dll"), "DLL");

        var result = _analyzer.AnalyzeStagingDirectory(mod, splitSptDir, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Equal(2, plan.Actions.Count);

        var serverAction = Assert.Single(plan.Actions, a => a.IsServerComponent);
        Assert.Equal(
            Path.Combine(splitSptDir, "user", "mods", "DualComponentMod", "package.json"),
            serverAction.TargetAbsolutePath
        );

        var clientAction = Assert.Single(plan.Actions, a => !a.IsServerComponent);
        // Client action should resolve to GameRoot/BepInEx, NOT GameRoot/SPT/BepInEx!
        Assert.Equal(
            Path.Combine(splitBepInExDir, "plugins", "DualComponentMod", "DualComponentMod.dll"),
            clientAction.TargetAbsolutePath
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_ComponentFilter_FiltersServerOrClientActions()
    {
        var mod = CreateServerMod("DualMod");
        var userDir = Path.Combine(_stagingDirectory, "user", "mods", "DualMod");
        var clientDir = Path.Combine(_stagingDirectory, "BepInEx", "plugins", "DualMod");
        Directory.CreateDirectory(userDir);
        Directory.CreateDirectory(clientDir);
        File.WriteAllText(Path.Combine(userDir, "package.json"), "{}");
        File.WriteAllText(Path.Combine(clientDir, "DualMod.dll"), "DLL");

        var serverResult = _analyzer.AnalyzeStagingDirectory(
            mod,
            _sptDirectory,
            _stagingDirectory,
            componentFilter: "server"
        );
        Assert.True(serverResult.IsT0);
        var serverPlan = serverResult.AsT0;
        Assert.Single(serverPlan.Actions);
        Assert.True(serverPlan.Actions[0].IsServerComponent);

        var clientResult = _analyzer.AnalyzeStagingDirectory(
            mod,
            _sptDirectory,
            _stagingDirectory,
            componentFilter: "client"
        );
        Assert.True(clientResult.IsT0);
        var clientPlan = clientResult.AsT0;
        Assert.Single(clientPlan.Actions);
        Assert.False(clientPlan.Actions[0].IsServerComponent);
    }

    [Fact]
    public void AnalyzeStagingDirectory_EmptyDirectory_ReturnsAmbiguousArchiveLayout()
    {
        var mod = CreateServerMod();

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT1);
        var ambiguous = result.AsT1;
        Assert.Equal(mod.DisplayName, ambiguous.ModName);
    }

    [Fact]
    public void AnalyzeStagingDirectory_UnrecognizableLayout_ReturnsAmbiguousArchiveLayout()
    {
        var mod = CreateServerMod();
        File.WriteAllText(Path.Combine(_stagingDirectory, "README.txt"), "readme");
        File.WriteAllText(Path.Combine(_stagingDirectory, "license.txt"), "mit");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT1);
        var ambiguous = result.AsT1;
        Assert.Equal(mod.DisplayName, ambiguous.ModName);
    }

    [Fact]
    public void AnalyzeStagingDirectory_ConfigFileClassification_FlagsConfigFilesCorrectly()
    {
        Assert.False(ArchiveLayoutAnalyzer.IsConfigFile("user/mods/MyMod/package.json"));
        Assert.False(ArchiveLayoutAnalyzer.IsConfigFile("BepInEx/plugins/MyMod/MyMod.dll"));
        Assert.True(ArchiveLayoutAnalyzer.IsConfigFile("BepInEx/config/com.author.mod.cfg"));
        Assert.True(ArchiveLayoutAnalyzer.IsConfigFile("BepInEx/plugins/MyMod/settings.ini"));
        Assert.True(ArchiveLayoutAnalyzer.IsConfigFile("user/mods/MyMod/config/config.json"));
        Assert.True(ArchiveLayoutAnalyzer.IsConfigFile("user/mods/MyMod/configs/item_settings.json"));
        Assert.True(ArchiveLayoutAnalyzer.IsConfigFile("user/mods/MyMod/mod_config.jsonc"));
    }

    [Fact]
    public void AnalyzeStagingDirectory_WillWriteDotNew_SetOnlyWhenTargetFileAlreadyExists()
    {
        var mod = CreateServerMod("CfgMod");
        var modTargetDir = Path.Combine(_sptDirectory, "user", "mods", "CfgMod");
        Directory.CreateDirectory(modTargetDir);
        var existingConfigFile = Path.Combine(modTargetDir, "config.json");
        File.WriteAllText(existingConfigFile, "{\"old\":1}");

        File.WriteAllText(Path.Combine(_stagingDirectory, "package.json"), "{}");
        File.WriteAllText(Path.Combine(_stagingDirectory, "config.json"), "{\"new\":2}");
        File.WriteAllText(Path.Combine(_stagingDirectory, "new_settings.json"), "{\"new\":3}");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;

        var existingConfigAction = Assert.Single(plan.Actions, a => a.TargetAbsolutePath.EndsWith("config.json"));
        Assert.True(existingConfigAction.IsConfigFile);
        Assert.True(existingConfigAction.WillWriteDotNew);

        var newConfigAction = Assert.Single(plan.Actions, a => a.TargetAbsolutePath.EndsWith("new_settings.json"));
        Assert.True(newConfigAction.IsConfigFile);
        Assert.False(newConfigAction.WillWriteDotNew);
    }

    [Fact]
    public void AnalyzeStagingDirectory_PairedServerAndClientMod_PopulatesTargetDirectoriesToCleanForBothComponents()
    {
        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-paired-guid",
                FilePath = "user\\mods\\PairedMod\\package.json",
                PairedComponentPath = "BepInEx\\plugins\\PairedPlugin\\PairedPlugin.dll",
                IsServerMod = true,
                LocalName = "PairedMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiName = "PairedMod" },
        };

        var serverDir = Path.Combine(_stagingDirectory, "user", "mods", "PairedMod");
        var clientDir = Path.Combine(_stagingDirectory, "BepInEx", "plugins", "PairedPlugin");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(clientDir);

        File.WriteAllText(Path.Combine(serverDir, "package.json"), "{}");
        File.WriteAllText(Path.Combine(clientDir, "PairedPlugin.dll"), "dummy");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory, "all");

        Assert.True(result.IsT0);
        var plan = result.AsT0;

        Assert.Contains(Path.Combine(_sptDirectory, "user", "mods", "PairedMod"), plan.TargetDirectoriesToClean);
        Assert.Contains(
            Path.Combine(_sptDirectory, "BepInEx", "plugins", "PairedPlugin"),
            plan.TargetDirectoriesToClean
        );
    }

    [Fact]
    public void IsSptServerSubfolderName_ReturnsTrueForSptAndSptRuntime_CaseInsensitive()
    {
        Assert.True(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("SPT"));
        Assert.True(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("spt"));
        Assert.True(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("SPT_Runtime"));
        Assert.True(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("spt_runtime"));
        Assert.False(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("BepInEx"));
        Assert.False(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("user"));
        Assert.False(CheckModsExtended.Services.Utils.ModPathUtils.IsSptServerSubfolderName("Client"));
    }

    [Fact]
    public void IsNoiseFile_CorrectlyIdentifiesNoiseAndNonNoiseFiles()
    {
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("README.md"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("README"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("readme_first.txt"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("LICENSE"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("license.txt"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("CHANGELOG.md"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile(".DS_Store"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("Thumbs.db"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("notes.txt"));
        Assert.True(ArchiveLayoutAnalyzer.IsNoiseFile("doc.md"));

        Assert.False(ArchiveLayoutAnalyzer.IsNoiseFile("package.json"));
        Assert.False(ArchiveLayoutAnalyzer.IsNoiseFile("mod.dll"));
        Assert.False(ArchiveLayoutAnalyzer.IsNoiseFile("mod.js"));
        Assert.False(ArchiveLayoutAnalyzer.IsNoiseFile("config.json"));
    }

    [Fact]
    public void AnalyzeStagingDirectory_SptRuntimeSplitLayout_ResolvesClientRootToParentDirectory()
    {
        var gameRoot = Path.Combine(_testRoot, "GameWithSptRuntime");
        var sptRuntimeDir = Path.Combine(gameRoot, "SPT_Runtime");
        var bepInExDir = Path.Combine(gameRoot, "BepInEx");
        Directory.CreateDirectory(sptRuntimeDir);
        Directory.CreateDirectory(bepInExDir);

        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-split-guid",
                FilePath = "user\\mods\\SplitMod\\package.json",
                PairedComponentPath = "BepInEx\\plugins\\SplitMod\\plugin.dll",
                IsServerMod = true,
                LocalName = "SplitMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiName = "SplitMod" },
        };

        var stagingServer = Path.Combine(_stagingDirectory, "user", "mods", "SplitMod");
        var stagingClient = Path.Combine(_stagingDirectory, "BepInEx", "plugins", "SplitMod");
        Directory.CreateDirectory(stagingServer);
        Directory.CreateDirectory(stagingClient);

        File.WriteAllText(Path.Combine(stagingServer, "package.json"), "{}");
        File.WriteAllText(Path.Combine(stagingClient, "plugin.dll"), "bin");

        var result = _analyzer.AnalyzeStagingDirectory(mod, sptRuntimeDir, _stagingDirectory, "all");

        Assert.True(result.IsT0);
        var plan = result.AsT0;

        var serverAction = Assert.Single(plan.Actions, a => a.IsServerComponent);
        Assert.Equal(
            Path.Combine(sptRuntimeDir, "user", "mods", "SplitMod", "package.json"),
            serverAction.TargetAbsolutePath
        );

        var clientAction = Assert.Single(plan.Actions, a => !a.IsServerComponent);
        Assert.Equal(
            Path.Combine(gameRoot, "BepInEx", "plugins", "SplitMod", "plugin.dll"),
            clientAction.TargetAbsolutePath
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_SptRuntimePrefixInArchive_StripsPrefixAndDeploysCorrectly()
    {
        var gameRoot = Path.Combine(_testRoot, "GameForPrefix");
        var sptRuntimeDir = Path.Combine(gameRoot, "SPT_Runtime");
        var bepInExDir = Path.Combine(gameRoot, "BepInEx");
        Directory.CreateDirectory(sptRuntimeDir);
        Directory.CreateDirectory(bepInExDir);

        var mod = CreateServerMod("RuntimePrefixedMod");

        var stagedModDir = Path.Combine(_stagingDirectory, "SPT_Runtime", "user", "mods", "RuntimePrefixedMod");
        Directory.CreateDirectory(stagedModDir);
        File.WriteAllText(Path.Combine(stagedModDir, "package.json"), "{}");

        var result = _analyzer.AnalyzeStagingDirectory(mod, sptRuntimeDir, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;

        var action = Assert.Single(plan.Actions);
        Assert.Equal(
            Path.Combine(sptRuntimeDir, "user", "mods", "RuntimePrefixedMod", "package.json"),
            action.TargetAbsolutePath
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_UnwrapsWrapperFolderWithRootNoiseFiles()
    {
        var mod = CreateServerMod("UnwrapNoiseMod");

        var wrapperDir = Path.Combine(_stagingDirectory, "Release-Archive-v1.0.0");
        var modUserDir = Path.Combine(wrapperDir, "user", "mods", "UnwrapNoiseMod");
        Directory.CreateDirectory(modUserDir);

        File.WriteAllText(Path.Combine(wrapperDir, "README.md"), "# Readme");
        File.WriteAllText(Path.Combine(wrapperDir, "LICENSE.txt"), "MIT");
        File.WriteAllText(Path.Combine(modUserDir, "package.json"), "{}");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;

        var action = Assert.Single(plan.Actions);
        Assert.Equal(
            Path.Combine(_sptDirectory, "user", "mods", "UnwrapNoiseMod", "package.json"),
            action.TargetAbsolutePath
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_FiltersOutRootNoiseFilesFromRootRelativeArchive()
    {
        var mod = CreateServerMod("RootNoiseMod");

        var modUserDir = Path.Combine(_stagingDirectory, "user", "mods", "RootNoiseMod");
        Directory.CreateDirectory(modUserDir);

        File.WriteAllText(Path.Combine(_stagingDirectory, "README.md"), "# Readme");
        File.WriteAllText(Path.Combine(_stagingDirectory, "LICENSE"), "MIT");
        File.WriteAllText(Path.Combine(_stagingDirectory, "CHANGELOG.md"), "v1.0");
        File.WriteAllText(Path.Combine(_stagingDirectory, ".DS_Store"), "binary");
        File.WriteAllText(Path.Combine(modUserDir, "package.json"), "{}");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;

        var action = Assert.Single(plan.Actions);
        Assert.Equal(
            Path.Combine(_sptDirectory, "user", "mods", "RootNoiseMod", "package.json"),
            action.TargetAbsolutePath
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_PairedModWithClientOnlyArchive_DoesNotCleanServerDirectory()
    {
        var serverDir = Path.Combine(_sptDirectory, "user", "mods", "PairedMod");
        var clientDir = Path.Combine(_sptDirectory, "BepInEx", "plugins", "PairedMod");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(clientDir);

        var mod = new Mod
        {
            Local = new LocalModIdentity
            {
                Guid = "test-guid-paired",
                FilePath = Path.Combine(serverDir, "package.json"),
                PairedComponentPath = Path.Combine(clientDir, "PairedMod.dll"),
                IsServerMod = true,
                LocalName = "PairedMod",
                LocalAuthor = "Author",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiName = "PairedMod" },
        };

        var stagedClientDir = Path.Combine(_stagingDirectory, "BepInEx", "plugins", "PairedMod");
        Directory.CreateDirectory(stagedClientDir);
        File.WriteAllText(Path.Combine(stagedClientDir, "PairedMod.dll"), "new-dll");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Contains(clientDir, plan.TargetDirectoriesToClean);
        Assert.DoesNotContain(serverDir, plan.TargetDirectoriesToClean);
    }

    [Fact]
    public void AnalyzeStagingDirectory_LowercaseBepInExAndUserFolders_MapToCanonicalCasing()
    {
        var mod = CreateServerMod("CaseMod");
        var stagedServer = Path.Combine(_stagingDirectory, "user", "mods", "CaseMod");
        var stagedClient = Path.Combine(_stagingDirectory, "bepinex", "plugins", "CaseMod");
        Directory.CreateDirectory(stagedServer);
        Directory.CreateDirectory(stagedClient);
        File.WriteAllText(Path.Combine(stagedServer, "package.json"), "{}");
        File.WriteAllText(Path.Combine(stagedClient, "CaseMod.dll"), "dll");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        Assert.Contains(
            plan.Actions,
            a =>
                a.TargetAbsolutePath.EndsWith(
                    Path.Combine("BepInEx", "plugins", "CaseMod", "CaseMod.dll"),
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public void AnalyzeStagingDirectory_RejectsUnexpectedNonNoiseRootFilesAlongsideBepInEx()
    {
        var mod = CreateClientMod("BadRootMod");
        var stagedClient = Path.Combine(_stagingDirectory, "BepInEx", "plugins", "BadRootMod");
        Directory.CreateDirectory(stagedClient);
        File.WriteAllText(Path.Combine(stagedClient, "BadRootMod.dll"), "dll");
        File.WriteAllText(Path.Combine(_stagingDirectory, "SPT.Server.exe"), "malicious-overwrite");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT1);
    }

    [Fact]
    public void IsConfigFile_ReturnsFalseForDotNewFiles()
    {
        Assert.False(ArchiveLayoutAnalyzer.IsConfigFile(Path.Combine("BepInEx", "config", "mod.cfg.new")));
        Assert.False(
            ArchiveLayoutAnalyzer.IsConfigFile(Path.Combine("user", "mods", "MyMod", "config", "config.json.new"))
        );
        Assert.True(ArchiveLayoutAnalyzer.IsConfigFile(Path.Combine("BepInEx", "config", "mod.cfg")));
    }

    [Fact]
    public void AnalyzeStagingDirectory_SptWrapperInsideRootContainingSptSubfolder_MapsServerAndClient()
    {
        var gameRoot = Path.Combine(_testRoot, "GameRoot");
        Directory.CreateDirectory(Path.Combine(gameRoot, "SPT", "user", "mods"));
        Directory.CreateDirectory(Path.Combine(gameRoot, "BepInEx", "plugins"));

        var mod = CreateServerMod("NestedSptMod");
        var stagedServer = Path.Combine(_stagingDirectory, "SPT", "user", "mods", "NestedSptMod");
        var stagedClient = Path.Combine(_stagingDirectory, "SPT", "BepInEx", "plugins", "NestedSptMod");
        Directory.CreateDirectory(stagedServer);
        Directory.CreateDirectory(stagedClient);
        File.WriteAllText(Path.Combine(stagedServer, "package.json"), "{\"name\":\"NestedSptMod\"}");
        File.WriteAllText(Path.Combine(stagedClient, "NestedSptMod.dll"), "dll");

        var result = _analyzer.AnalyzeStagingDirectory(mod, gameRoot, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        var serverAction = Assert.Single(plan.Actions, a => a.IsServerComponent);
        Assert.Equal(
            Path.Combine(gameRoot, "SPT", "user", "mods", "NestedSptMod", "package.json"),
            serverAction.TargetAbsolutePath
        );
        var clientAction = Assert.Single(plan.Actions, a => !a.IsServerComponent);
        Assert.Equal(
            Path.Combine(gameRoot, "BepInEx", "plugins", "NestedSptMod", "NestedSptMod.dll"),
            clientAction.TargetAbsolutePath
        );
        Assert.Contains(Path.Combine(gameRoot, "SPT", "user", "mods", "NestedSptMod"), plan.TargetDirectoriesToClean);
        Assert.Contains(Path.Combine(gameRoot, "BepInEx", "plugins", "NestedSptMod"), plan.TargetDirectoriesToClean);
    }

    [Fact]
    public void AnalyzeStagingDirectory_WhenSptPathIsSptRuntimeSubfolder_DoesNotDoubleSptRuntimeForNonModsUserFiles()
    {
        var gameRoot = Path.Combine(_testRoot, "SplitGame41");
        var sptRuntimeDir = Path.Combine(gameRoot, "SPT_Runtime");
        Directory.CreateDirectory(Path.Combine(sptRuntimeDir, "user", "mods"));
        Directory.CreateDirectory(Path.Combine(gameRoot, "BepInEx", "plugins"));

        var mod = CreateServerMod("SettingsMod");
        var stagedSettingsDir = Path.Combine(_stagingDirectory, "user", "sptSettings");
        Directory.CreateDirectory(stagedSettingsDir);
        File.WriteAllText(Path.Combine(stagedSettingsDir, "custom.json"), "{}");

        var result = _analyzer.AnalyzeStagingDirectory(mod, sptRuntimeDir, _stagingDirectory);

        Assert.True(result.IsT0);
        var plan = result.AsT0;
        var action = Assert.Single(plan.Actions);
        Assert.Equal(Path.Combine(sptRuntimeDir, "user", "sptSettings", "custom.json"), action.TargetAbsolutePath);
    }

    [Fact]
    public void AnalyzeStagingDirectory_ConsecutiveDotsInFileOrFolderName_IsAllowedWithoutFalseZipSlipError()
    {
        var mod = CreateServerMod("DotMod");
        var stagedModDir = Path.Combine(_stagingDirectory, "user", "mods", "Author..DotMod");
        Directory.CreateDirectory(stagedModDir);
        File.WriteAllText(Path.Combine(stagedModDir, "package.json"), "{\"name\":\"DotMod\"}");
        File.WriteAllText(Path.Combine(stagedModDir, "Mod..v2.dll"), "binary");

        var result = _analyzer.AnalyzeStagingDirectory(mod, _sptDirectory, _stagingDirectory);

        Assert.True(result.IsT0);
        Assert.Equal(2, result.AsT0.Actions.Count);
    }
}
