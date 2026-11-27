using System;
using System.IO;
using System.Threading.Tasks;
using CheckModsExtended.Models;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fakes;
using CheckModsExtended.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class ModScannerServiceTests : IDisposable
{
    private readonly SptSandboxFixture _fixture;
    private readonly FakePluginScanCache _scanCache;
    private readonly ModScannerService _service;
    private readonly FakeModCheckReporter _reporter;
    private readonly FakePluginMetadataExtractor _pluginExtractor;
    private readonly FakeServerModExtractor _serverExtractor;
    private readonly FakeMisplacedModDetector _misplacedDetector;
    private readonly string _sptPath;

    public ModScannerServiceTests()
    {
        _fixture = new SptSandboxFixture();
        _sptPath = _fixture.SandboxPath;
        _reporter = new FakeModCheckReporter();

        _pluginExtractor = new FakePluginMetadataExtractor();
        _serverExtractor = new FakeServerModExtractor();
        _misplacedDetector = new FakeMisplacedModDetector();

        _scanCache = new FakePluginScanCache();
        _service = new ModScannerService(
            _scanCache,
            _pluginExtractor,
            _serverExtractor,
            _misplacedDetector,
            _reporter,
            NullLogger<ModScannerService>.Instance,
            _fixture.FileSystem
        );
    }

    [Fact]
    public async Task Scanservermodsasync_returnsvalidmods()
    {
        var modPath = Path.Combine("user", "mods", "test-server-mod", "TestServerMod.dll");
        var serverCode =
            @"
            using System;
            public abstract class AbstractModMetadata { }
            public class ValidModMetadata : AbstractModMetadata 
            {
                public string ModGuid { get; } = ""ServerAuthor-Test Server Mod"";
                public string Name { get; } = ""Test Server Mod"";
                public string Author { get; } = ""ServerAuthor"";
                public string Version { get; } = ""1.0.0"";
                public string SptVersion { get; } = ""3.8.0"";
            }
        ";
        _fixture.CompileDummyDll(modPath, serverCode);

        var fakeMod = ModFixture.CreateServerMod(
            "ServerAuthor-Test Server Mod",
            "Test Server Mod",
            "1.0.0",
            "ServerAuthor"
        );
        fakeMod = fakeMod with { Local = fakeMod.Local with { FilePath = "test", LocalSptVersion = "3.8.0" } };
        _serverExtractor.ExtractedMod = fakeMod;

        var mods = await _service.ScanServerModsAsync(_sptPath);

        Assert.Single(mods);
        Assert.Same(fakeMod, mods[0]);
    }

    [Fact]
    public async Task Scanservermodsasync_includes_package_only_server_mods()
    {
        var modDir = Path.Combine(_sptPath, "user", "mods", "PackageOnlyMod");
        _fixture.FileSystem.CreateDirectory(modDir);
        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(modDir, "package.json"), "{}");

        var fakeMod = ModFixture.CreateServerMod("PackageOnlyMod", "PackageOnlyMod", "1.0.0", "Unknown");
        fakeMod = fakeMod with { Local = fakeMod.Local with { FilePath = "test.json", LocalSptVersion = "3.8.0" } };
        // FakeServerModExtractor returns this mod for BOTH metadata extraction methods.
        // Because there are no DLLs in the directory, it will skip the DLL loop and hit the package fallback.
        _serverExtractor.ExtractedMod = fakeMod;

        var mods = await _service.ScanServerModsAsync(_sptPath);

        Assert.Single(mods);
        Assert.Same(fakeMod, mods[0]);
    }

    [Fact]
    public async Task Scanclientmodsasync_returnsvalidmods()
    {
        var pluginsDir = Path.Combine(_sptPath, "BepInEx", "plugins");
        _fixture.FileSystem.CreateDirectory(pluginsDir);

        var dllPath = Path.Combine(pluginsDir, "TestClient.dll");
        await _fixture.FileSystem.WriteAllTextAsync(dllPath, "dummy");

        _pluginExtractor.ValidClientDllFilesToReturn = [dllPath];

        var fakeMod = ModFixture.CreateClientMod("com.client.test", "Test Client Mod", "1.0.0", "client");
        fakeMod = fakeMod with { Local = fakeMod.Local with { FilePath = "test" } };
        _pluginExtractor.ProcessedClientMods = [fakeMod];

        var mods = await _service.ScanClientModsAsync(_sptPath);

        Assert.Single(mods);
        Assert.Same(fakeMod, mods[0]);
    }

    [Fact]
    public async Task Scanclientmodsasync_falls_back_to_parent_bepinex_for_split_installations()
    {
        // Simulate a split installation: sptPath is a nested subdirectory,
        // but BepInEx/plugins lives in the parent (game root).
        var gameRoot = _sptPath;
        var nestedSptPath = Path.Combine(gameRoot, "SPT");
        _fixture.FileSystem.CreateDirectory(nestedSptPath);

        // Parent has BepInEx (making it a valid game root for the safety check)
        var pluginsDir = Path.Combine(gameRoot, "BepInEx", "plugins");
        _fixture.FileSystem.CreateDirectory(pluginsDir);

        var dllPath = Path.Combine(pluginsDir, "TestClient.dll");
        _fixture.FileSystem.Files[dllPath] = System.Text.Encoding.UTF8.GetBytes("dummy");

        _pluginExtractor.ValidClientDllFilesToReturn = [dllPath];

        var fakeMod = ModFixture.CreateClientMod("com.client.test", "Test Client Mod", "1.0.0", "client");
        fakeMod = fakeMod with { Local = fakeMod.Local with { FilePath = "test" } };
        _pluginExtractor.ProcessedClientMods = [fakeMod];

        // Scan from the nested path — should find mods via parent fallback
        var mods = await _service.ScanClientModsAsync(nestedSptPath);

        Assert.Single(mods);
        Assert.Same(fakeMod, mods[0]);
    }

    [Fact]
    public async Task Scanclientmodsasync_does_not_use_parent_fallback_without_game_root_indicators()
    {
        // Simulate a nested path where the parent is NOT a game root
        var parentDir = _sptPath;
        var nestedPath = Path.Combine(parentDir, "SomeSubDir");
        _fixture.FileSystem.CreateDirectory(nestedPath);

        // Parent has BepInEx/plugins but NO EscapeFromTarkov.exe and NO BepInEx dir indicator
        // (Note: BepInEx dir itself IS the indicator, so this test verifies that if neither
        // EscapeFromTarkov.exe nor BepInEx directory exist, fallback is skipped.)
        // The parent doesn't have BepInEx at all — no fallback should occur.

        var mods = await _service.ScanClientModsAsync(nestedPath);

        Assert.Empty(mods);
    }

    [Fact]
    public async Task Scanallmodsasync_withmissingdirectories_returnsempty()
    {
        var (serverMods, clientMods) = await _service.ScanAllModsAsync(_sptPath);

        Assert.Empty(serverMods);
        Assert.Empty(clientMods);
    }

    [Fact]
    public async Task Detectmisplacedmodsasync_callsdetector()
    {
        var expectedReport = new MisplacedModReport([], []);
        _misplacedDetector.ReportToReturn = expectedReport;

        var report = await _service.DetectMisplacedModsAsync(_sptPath);

        Assert.Same(expectedReport, report);
    }

    [Fact]
    public async Task ScanServerModsAsync_ThrowsUnauthorizedAccess_LogsWarningAndContinues()
    {
        var modDir = Path.Combine(_sptPath, "user", "mods", "TestMod");
        _fixture.FileSystem.CreateDirectory(modDir);
        var dllPath = Path.Combine(modDir, "TestMod.dll");
        await _fixture.FileSystem.WriteAllTextAsync(dllPath, "dummy");

        _serverExtractor.ThrowUnauthorizedAccess = true;

        var mods = await _service.ScanServerModsAsync(_sptPath);

        Assert.Empty(mods);
        Assert.Contains(_reporter.Warnings, w => w.Contains("CouldNotReadModDll"));
    }

    [Fact]
    public void GetSptVersion_ThrowsIOException_ReturnsNull()
    {
        var coreDllPath = Path.Combine(_sptPath, "SPTarkov.Server.Core.dll");
        _fixture.FileSystem.CreateDirectory(Path.GetDirectoryName(coreDllPath)!);
        _fixture.FileSystem.Files[coreDllPath] = new byte[10];

        _fixture.FileSystem.PathsToThrowIOException.Add(coreDllPath);

        var version = _service.GetSptVersion(_sptPath);

        Assert.Null(version);
        Assert.Contains(_reporter.Warnings, w => w.Contains("CouldNotReadSptVersion"));
    }

    public void Dispose()
    {
        _fixture.Dispose();
    }

    [Fact]
    public async Task E2e_scan_all_mods_async_returns_valid_mods()
    {
        // Setup real extractors
        var options = Microsoft.Extensions.Options.Options.Create(
            new CheckModsExtended.Configuration.ModScannerOptions()
        );
        var realPluginExtractor = new PluginMetadataExtractor(
            new ModPartitioner(),
            options,
            NullLogger<PluginMetadataExtractor>.Instance,
            _reporter,
            _fixture.FileSystem,
            new BinaryParser(_fixture.FileSystem)
        );
        var realServerExtractor = new ServerModExtractor(
            NullLogger<ServerModExtractor>.Instance,
            _reporter,
            new BinaryParser(_fixture.FileSystem),
            new JsonManifestParser(_fixture.FileSystem),
            _fixture.FileSystem
        );
        var realMisplacedDetector = new MisplacedModDetector(
            _scanCache,
            new ModPartitioner(),
            realPluginExtractor,
            realServerExtractor,
            NullLogger<MisplacedModDetector>.Instance,
            _fixture.FileSystem
        );
        var realService = new ModScannerService(
            _scanCache,
            realPluginExtractor,
            realServerExtractor,
            realMisplacedDetector,
            _reporter,
            NullLogger<ModScannerService>.Instance,
            _fixture.FileSystem
        );

        // Generate dummy client mod (BepInEx Plugin)
        var clientModCode =
            @"
using BepInEx;
[BepInPlugin(""com.client.test"", ""Test Client Mod"", ""1.0.0"")]
public class TestClientPlugin : BaseUnityPlugin {}
namespace BepInEx {
    public class BaseUnityPlugin {}
    public class BepInPlugin : System.Attribute {
        public BepInPlugin(string guid, string name, string version) {}
    }
}";
        _fixture.CompileDummyDll(Path.Combine("BepInEx", "plugins", "TestClient.dll"), clientModCode);

        // Generate dummy server mod
        var modPath = Path.Combine("user", "mods", "test-server-mod", "TestServerMod.dll");
        var serverCode =
            @"
            using System;
            public abstract class AbstractModMetadata { }
            public class ValidModMetadata : AbstractModMetadata 
            {
                public string ModGuid { get; } = ""ServerAuthor-Test Server Mod"";
                public string Name { get; } = ""Test Server Mod"";
                public string Author { get; } = ""ServerAuthor"";
                public string Version { get; } = ""1.0.0"";
                public string SptVersion { get; } = ""3.8.0"";
            }
        ";
        _fixture.CompileDummyDll(modPath, serverCode);

        // Run the real service
        var (serverMods, clientMods) = await realService.ScanAllModsAsync(_sptPath);

        // Assert
        Assert.Single(clientMods);
        Assert.Equal("com.client.test", clientMods[0].Local.Guid);
        Assert.Equal("Test Client Mod", clientMods[0].Local.LocalName);

        Assert.Single(serverMods);
        Assert.Equal("ServerAuthor-Test Server Mod", serverMods[0].Local.Guid);
        Assert.Equal("Test Server Mod", serverMods[0].Local.LocalName);
    }

    [Fact]
    public async Task Scanclientmodsasync_reuses_cached_plugins_without_calling_dll_consolidation()
    {
        var pluginsDir = Path.Combine(_sptPath, "BepInEx", "plugins");
        var modDir = Path.Combine(pluginsDir, "CachedDirectoryMod");
        _fixture.FileSystem.CreateDirectory(modDir);

        var dllPath = Path.Combine(modDir, "CachedMod.dll");
        await _fixture.FileSystem.WriteAllTextAsync(dllPath, "dummy");

        _pluginExtractor.ValidClientDllFilesToReturn = [dllPath];

        var fakePlugin = new PluginDll(
            dllPath,
            new BepInPluginAttribute("com.cached.mod", "Cached Mod", "1.0.0"),
            "CachedMod",
            new HashSet<string>()
        );
        _scanCache.AddPlugins(modDir, [fakePlugin]);

        var fakeMod = ModFixture.CreateClientMod("com.cached.mod", "Cached Mod", "1.0.0", "author");
        _pluginExtractor.ConsolidatedMods = [fakeMod];

        var mods = await _service.ScanClientModsAsync(_sptPath);

        Assert.Single(mods);
        Assert.Equal(1, _pluginExtractor.ConsolidateCachedPluginsCallCount);
        Assert.Equal(0, _pluginExtractor.ConsolidateDirectoryModsCallCount);
    }

    [Fact]
    public async Task Scanservermodsasync_discovers_dll_in_subdirectory_of_server_mod()
    {
        var modDir = Path.Combine("user", "mods", "SubfolderServerMod");
        var subDirDllPath = Path.Combine(modDir, "bin", "ServerModInSubdir.dll");
        var serverCode =
            @"
            using System;
            public abstract class AbstractModMetadata { }
            public class ValidModMetadata : AbstractModMetadata 
            {
                public string ModGuid { get; } = ""ServerAuthor-SubfolderMod"";
                public string Name { get; } = ""Subfolder Server Mod"";
                public string Author { get; } = ""ServerAuthor"";
                public string Version { get; } = ""1.0.0"";
                public string SptVersion { get; } = ""3.8.0"";
            }
        ";
        _fixture.CompileDummyDll(subDirDllPath, serverCode);

        var fakeMod = ModFixture.CreateServerMod(
            "ServerAuthor-SubfolderMod",
            "Subfolder Server Mod",
            "1.0.0",
            "ServerAuthor"
        );
        fakeMod = fakeMod with { Local = fakeMod.Local with { FilePath = "test", LocalSptVersion = "3.8.0" } };
        _serverExtractor.ExtractedMod = fakeMod;

        var mods = await _service.ScanServerModsAsync(_sptPath);

        Assert.Single(mods);
        Assert.Same(fakeMod, mods[0]);
    }

    [Fact]
    public async Task Scanservermodsasync_sorts_dll_files_by_depth_ascending_then_by_path_alphabetically()
    {
        var modDir = Path.Combine(_sptPath, "user", "mods", "SortTestMod");
        var subDir = Path.Combine(modDir, "sub");
        var nestedDir = Path.Combine(subDir, "nested");

        _fixture.FileSystem.CreateDirectory(nestedDir);

        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(nestedDir, "Nested.dll"), "");
        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(subDir, "Z_Sub.dll"), "");
        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(subDir, "A_Sub.dll"), "");
        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(modDir, "B_Root.dll"), "");
        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(modDir, "A_Root.dll"), "");

        var recordingExtractor = new RecordingServerModExtractor();
        var scanner = new ModScannerService(
            _scanCache,
            _pluginExtractor,
            recordingExtractor,
            _misplacedDetector,
            _reporter,
            NullLogger<ModScannerService>.Instance,
            _fixture.FileSystem
        );

        await scanner.ScanServerModsAsync(_sptPath);

        var fileNames = recordingExtractor.ScannedPaths.Select(Path.GetFileName).ToList();
        Assert.Equal(["A_Root.dll", "B_Root.dll", "A_Sub.dll", "Z_Sub.dll", "Nested.dll"], fileNames);
    }

    [Fact]
    public async Task ScanClientModsAsync_resolves_parent_bepinex_when_spt_path_has_trailing_separator()
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), "SplitGameRoot_" + Guid.NewGuid().ToString("N"));
        var sptRuntime = Path.Combine(gameRoot, "SPT_Runtime");
        var pluginsDir = Path.Combine(gameRoot, "BepInEx", "plugins");
        _fixture.FileSystem.CreateDirectory(sptRuntime);
        _fixture.FileSystem.CreateDirectory(pluginsDir);
        _fixture.FileSystem.Files[Path.Combine(gameRoot, "EscapeFromTarkov.exe")] = [];

        var clientDll = Path.Combine(pluginsDir, "SplitMod.dll");
        _fixture.FileSystem.Files[clientDll] = [1, 2, 3];
        _pluginExtractor.ValidClientDllFilesToReturn.Add(clientDll);
        var expectedMod = ModFixture.CreateClientMod("com.split.mod", "SplitMod", "1.0.0", "Author");
        _pluginExtractor.ProcessedClientMods.Add(expectedMod);

        var trailingSptPath = sptRuntime + Path.DirectorySeparatorChar;
        var mods = await _service.ScanClientModsAsync(trailingSptPath);

        Assert.Single(mods);
        Assert.Equal("SplitMod", mods[0].Local.LocalName);
    }

    [Fact]
    public async Task ScanServerModsAsync_scans_spt_runtime_user_mods_when_root_user_mods_missing()
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), "RuntimeServerRoot_" + Guid.NewGuid().ToString("N"));
        var modDir = Path.Combine(gameRoot, "SPT_Runtime", "user", "mods", "RuntimeMod");
        _fixture.FileSystem.CreateDirectory(modDir);
        await _fixture.FileSystem.WriteAllTextAsync(Path.Combine(modDir, "package.json"), "{}");

        var expectedMod = ModFixture.CreateServerMod("com.runtime.mod", "RuntimeMod", "1.0.0", "Author");
        _serverExtractor.ExtractedMod = expectedMod;

        var mods = await _service.ScanServerModsAsync(gameRoot);

        Assert.Single(mods);
        Assert.Equal("RuntimeMod", mods[0].Local.LocalName);
    }

    [Fact]
    public async Task ScanClientModsAsync_resolves_parent_plugins_for_custom_server_with_non_plugin_bepinex_and_spt_with_empty_stray_plugins()
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), "SplitEdgeGame_" + Guid.NewGuid().ToString("N"));
        var parentPlugins = Path.Combine(gameRoot, "BepInEx", "plugins");
        var customServer = Path.Combine(gameRoot, "CustomServer");
        var sptSubfolder = Path.Combine(gameRoot, "SPT");

        _fixture.FileSystem.CreateDirectory(parentPlugins);
        _fixture.FileSystem.CreateDirectory(Path.Combine(customServer, "BepInEx", "config"));
        _fixture.FileSystem.CreateDirectory(Path.Combine(sptSubfolder, "BepInEx", "plugins"));
        _fixture.FileSystem.Files[Path.Combine(gameRoot, "EscapeFromTarkov.exe")] = [];

        var clientDll = Path.Combine(parentPlugins, "ParentClientMod.dll");
        _fixture.FileSystem.Files[clientDll] = [1, 2, 3];
        _pluginExtractor.ValidClientDllFilesToReturn.Add(clientDll);
        var expectedMod = ModFixture.CreateClientMod("com.parent.client", "ParentClientMod", "1.0.0", "Author");
        _pluginExtractor.ProcessedClientMods.Add(expectedMod);

        var customServerMods = await _service.ScanClientModsAsync(customServer);
        Assert.Single(customServerMods);
        Assert.Equal("ParentClientMod", customServerMods[0].Local.LocalName);

        var sptSubfolderMods = await _service.ScanClientModsAsync(sptSubfolder);
        Assert.Single(sptSubfolderMods);
        Assert.Equal("ParentClientMod", sptSubfolderMods[0].Local.LocalName);
    }

    private sealed class RecordingServerModExtractor : CheckModsExtended.Services.Interfaces.IServerModExtractor
    {
        public List<string> ScannedPaths { get; } = [];

        public Task<Mod?> ExtractServerModMetadataAsync(
            string dllPath,
            string sptDirectory,
            CancellationToken cancellationToken = default
        )
        {
            ScannedPaths.Add(dllPath);
            return Task.FromResult<Mod?>(null);
        }

        public Task<Mod?> ExtractServerModPackageMetadataAsync(
            string modDirectory,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<Mod?>(null);
        }
    }
}
