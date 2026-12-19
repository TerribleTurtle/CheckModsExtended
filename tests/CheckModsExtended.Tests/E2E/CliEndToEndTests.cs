using System;
using System.IO;
using System.Threading.Tasks;
using CheckModsExtended;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using Xunit;

namespace CheckModsExtended.Tests.E2E;

[Collection("Sequential")]
public sealed class CliEndToEndTests
{
    [Fact]
    public async Task Program_main_when_given_valid_args_returns_success_exit_code()
    {
        // Arrange
        var server = WireMockServer.Start();
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var sptRoot = Path.Combine(tempDir, "SPT");

        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");

        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");
            Directory.CreateDirectory(tempDir);

            Directory.CreateDirectory(sptRoot);
            // 1. Mock the Scanner Directory
            var fakeModDir = Path.Combine(sptRoot, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);

            var packageJsonPath = Path.Combine(fakeModDir, "package.json");
            File.WriteAllText(
                packageJsonPath,
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0",
                  "author": "FakeAuthor"
                }
                """
            );

            // SPT version file for SptInstallationService to detect
            var sptVersionPath = Path.Combine(sptRoot, "Aki_Data", "Server", "configs", "core.json");
            Directory.CreateDirectory(Path.GetDirectoryName(sptVersionPath)!);
            File.WriteAllText(
                sptVersionPath,
                """
                {
                  "akiVersion": "3.8.0"
                }
                """
            );

            // Mock the SPT core DLL so the file exists
            var coreDllPath = Path.Combine(sptRoot, "SPTarkov.Server.Core.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(coreDllPath)!);
            File.WriteAllText(coreDllPath, "dummy");

            // Mock the SPT version using the test override file
            var testVersionFile = Path.Combine(sptRoot, ".spt_version_test");
            File.WriteAllText(testVersionFile, "3.8.0");

            // 2. Mock Forge API Endpoints
            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            $$"""
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "3.8.0",
                                  "version_major": 3,
                                  "version_minor": 8,
                                  "version_patch": 0,
                                  "version_labels": "",
                                  "mod_count": 1
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "name": "FakeMod",
                                  "slug": "fakemod",
                                  "downloads": 0,
                                  "owner": {
                                    "id": 1,
                                    "name": "FakeAuthor"
                                  },
                                  "versions": [
                                    {
                                      "id": 1,
                                      "mod_id": 1,
                                      "version": "1.0.0",
                                      "spt_versions": ["3.8.0"]
                                    }
                                  ]
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/updates").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": {
                                "updates": [
                                  {
                                    "current_version": {
                                      "mod_id": 1,
                                      "version": "1.0.0"
                                    },
                                    "recommended_version": {
                                      "mod_id": 1,
                                      "version": "1.0.1"
                                    }
                                  }
                                ]
                              }
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/dependencies").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": []
                            }
                            """
                        )
                );

            // Act
            // Provide the mocked sptRoot as the argument and use -y for headless
            var exitCode = await Program.Main(new[] { sptRoot, "-y" });

            // Assert
            Assert.Equal(ExitCodes.Success, exitCode);
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);

            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_spt_path_is_invalid_returns_invalid_path_exit_code()
    {
        var nonExistentPath = Path.Combine(Path.GetTempPath(), "NonExistentSptPath_" + Guid.NewGuid().ToString("N"));
        var exitCode = await Program.Main(["cli", nonExistentPath, "-y"]);
        Assert.Equal(ExitCodes.InvalidPath, exitCode);
    }

    [Fact]
    public async Task Program_main_when_format_is_json_outputs_pure_valid_json()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var sptRoot = Path.Combine(tempDir, "SPT");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");

        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Directory.CreateDirectory(tempDir);
            var fakeModDir = Path.Combine(sptRoot, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);
            File.WriteAllText(
                Path.Combine(fakeModDir, "package.json"),
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0",
                  "author": "FakeAuthor"
                }
                """
            );
            File.WriteAllText(Path.Combine(sptRoot, "SPTarkov.Server.Core.dll"), "dummy");
            File.WriteAllText(Path.Combine(sptRoot, ".spt_version_test"), "3.8.0");

            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var testConsole = new Spectre.Console.Testing.TestConsole();
            var originalOut = Console.Out;
            var stringWriter = new StringWriter();

            int exitCode;
            try
            {
                Spectre.Console.AnsiConsole.Console = testConsole;
                Console.SetOut(stringWriter);
                exitCode = await Program.Main(["cli", "list", sptRoot, "-y", "-f", "json"]);
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal(string.Empty, testConsole.Output.Trim());

            var jsonOutput = stringWriter.ToString().Trim();
            using var doc = System.Text.Json.JsonDocument.Parse(jsonOutput);
            Assert.Equal(1, doc.RootElement.GetArrayLength());
            Assert.Contains("FakeMod", jsonOutput);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_update_spt_path_is_invalid_returns_invalid_path_exit_code()
    {
        var nonExistentPath = Path.Combine(Path.GetTempPath(), "NonExistentSptPath_" + Guid.NewGuid().ToString("N"));
        var exitCode = await Program.Main(["cli", "update", nonExistentPath, "-y"]);
        Assert.Equal(ExitCodes.InvalidPath, exitCode);
    }

    [Fact]
    public async Task Program_main_when_rollback_spt_path_is_invalid_returns_invalid_path_exit_code()
    {
        var nonExistentPath = Path.Combine(Path.GetTempPath(), "NonExistentSptPath_" + Guid.NewGuid().ToString("N"));
        var exitCode = await Program.Main(["cli", "rollback", nonExistentPath, "-y"]);
        Assert.Equal(ExitCodes.InvalidPath, exitCode);
    }

    [Fact]
    public async Task Program_main_when_rollback_list_returns_success_exit_code()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Directory.CreateDirectory(tempDir);
            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var originalOut = Console.Out;
            var sw = new StringWriter();

            int exitCode;
            try
            {
                Console.SetOut(sw);
                exitCode = await Program.Main(["cli", "rollback", "--list", "-y", "-f", "json"]);
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }

            Assert.Equal(ExitCodes.Success, exitCode);
            var json = sw.ToString().Trim();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(0, doc.RootElement.GetArrayLength());
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_update_format_is_json_outputs_pure_valid_json()
    {
        var server = WireMockServer.Start();
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var sptRoot = Path.Combine(tempDir, "SPT");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");
            Directory.CreateDirectory(tempDir);
            var fakeModDir = Path.Combine(sptRoot, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);
            File.WriteAllText(
                Path.Combine(fakeModDir, "package.json"),
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0",
                  "author": "FakeAuthor"
                }
                """
            );
            File.WriteAllText(Path.Combine(sptRoot, "SPTarkov.Server.Core.dll"), "dummy");
            File.WriteAllText(Path.Combine(sptRoot, ".spt_version_test"), "4.1.6");

            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "4.1.6",
                                  "version_major": 4,
                                  "version_minor": 1,
                                  "version_patch": 6,
                                  "version_labels": "",
                                  "mod_count": 1
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("""{"success": true, "data": []}"""));

            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var testConsole = new Spectre.Console.Testing.TestConsole();
            var originalOut = Console.Out;
            var stringWriter = new StringWriter();

            int exitCode;
            try
            {
                Spectre.Console.AnsiConsole.Console = testConsole;
                Console.SetOut(stringWriter);
                exitCode = await Program.Main(["cli", "update", sptRoot, "-y", "-a", "-f", "json"]);
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal(string.Empty, testConsole.Output.Trim());

            var jsonOutput = stringWriter.ToString().Trim();
            using var doc = System.Text.Json.JsonDocument.Parse(jsonOutput);
            Assert.Equal(System.Text.Json.JsonValueKind.Array, doc.RootElement.ValueKind);
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_existing_directory_has_no_spt_executable_returns_invalid_path_exit_code()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Directory.CreateDirectory(tempDir);
            var exitCode = await Program.Main(["cli", tempDir, "-y"]);
            Assert.Equal(ExitCodes.InvalidPath, exitCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_spt_41_runtime_layout_and_fail_on_outdated_returns_updates_available_exit_code()
    {
        var server = WireMockServer.Start();
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var gameRoot = Path.Combine(tempDir, "SPTnewer");
        var sptRuntime = Path.Combine(gameRoot, "SPT_Runtime");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");
            Directory.CreateDirectory(Path.Combine(gameRoot, "BepInEx", "plugins"));
            var fakeModDir = Path.Combine(sptRuntime, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);
            File.WriteAllText(
                Path.Combine(fakeModDir, "package.json"),
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0",
                  "author": "FakeAuthor"
                }
                """
            );
            File.WriteAllText(Path.Combine(sptRuntime, "SPT.Server.exe"), "dummy");
            File.WriteAllText(Path.Combine(sptRuntime, ".spt_version_test"), "4.1.6");

            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "4.1.6",
                                  "version_major": 4,
                                  "version_minor": 1,
                                  "version_patch": 6,
                                  "version_labels": "",
                                  "mod_count": 1
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "name": "FakeMod",
                                  "slug": "fakemod",
                                  "downloads": 0,
                                  "owner": {
                                    "id": 1,
                                    "name": "FakeAuthor"
                                  },
                                  "versions": [
                                    {
                                      "id": 1,
                                      "mod_id": 1,
                                      "version": "1.0.0",
                                      "spt_version_constraint": "~4.1.0"
                                    }
                                  ]
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/updates").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": {
                                "updates": [
                                  {
                                    "current_version": { "mod_id": 1, "version": "1.0.0" },
                                    "recommended_version": { "mod_id": 1, "version": "1.0.1", "link": "https://example.com/FakeMod.zip" }
                                  }
                                ]
                              }
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/dependencies").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("""{"success": true, "data": []}"""));

            var exitCode = await Program.Main(["cli", gameRoot, "-y", "--fail-on", "outdated"]);
            Assert.Equal(ExitCodes.UpdatesAvailable, exitCode);
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_spt_40_mod_is_incompatible_with_spt_41_returns_incompatible_exit_code()
    {
        var server = WireMockServer.Start();
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var gameRoot = Path.Combine(tempDir, "SPTnewer");
        var sptRuntime = Path.Combine(gameRoot, "SPT_Runtime");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");
            Directory.CreateDirectory(Path.Combine(gameRoot, "BepInEx", "plugins"));
            var fakeModDir = Path.Combine(sptRuntime, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);
            File.WriteAllText(
                Path.Combine(fakeModDir, "package.json"),
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0.0",
                  "author": "FakeAuthor"
                }
                """
            );
            File.WriteAllText(Path.Combine(sptRuntime, "SPT.Server.exe"), "dummy");
            File.WriteAllText(Path.Combine(sptRuntime, ".spt_version_test"), "4.1.6");

            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "4.1.6",
                                  "version_major": 4,
                                  "version_minor": 1,
                                  "version_patch": 6,
                                  "version_labels": "",
                                  "mod_count": 1
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "name": "FakeMod",
                                  "slug": "fakemod",
                                  "downloads": 0,
                                  "owner": {
                                    "id": 1,
                                    "name": "FakeAuthor"
                                  },
                                  "versions": [
                                    {
                                      "id": 1,
                                      "mod_id": 1,
                                      "version": "1.0.0",
                                      "spt_version_constraint": "~4.0.0"
                                    }
                                  ]
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/updates").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("""{"success": true, "data": {}}"""));

            server
                .Given(Request.Create().WithPath("/mods/dependencies").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("""{"success": true, "data": []}"""));

            var exitCode = await Program.Main(["cli", gameRoot, "-y", "--fail-on", "incompatible"]);
            Assert.Equal(ExitCodes.IncompatibleMods, exitCode);
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_rollback_restore_format_is_json_outputs_pure_valid_json()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var sptRoot = Path.Combine(tempDir, "SPT");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(sptRoot);
            File.WriteAllText(Path.Combine(sptRoot, "SPTarkov.Server.Core.dll"), "dummy");
            File.WriteAllText(Path.Combine(sptRoot, ".spt_version_test"), "3.8.0");

            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var originalOut = Console.Out;
            var sw = new StringWriter();

            int exitCode;
            try
            {
                Console.SetOut(sw);
                exitCode = await Program.Main(["cli", "rollback", sptRoot, "-y", "-f", "json"]);
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }

            Assert.Equal(ExitCodes.Error, exitCode);
            var json = sw.ToString().Trim();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(0, doc.RootElement.GetArrayLength());
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_full_update_config_diff_backup_and_rollback_roundtrip_succeeds()
    {
        var server = WireMockServer.Start();
        var tempDir = Path.Combine(Path.GetTempPath(), "cme_roundtrip_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(tempDir, "SPT");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        var originalForgeApiUrl = Environment.GetEnvironmentVariable("ForgeApiOptions__BaseUrl");

        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);
        Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", server.Urls[0] + "/");

        try
        {
            var modDir = Path.Combine(sptRoot, "user", "mods", "RealMod");
            var configDir = Path.Combine(modDir, "config");
            Directory.CreateDirectory(configDir);

            var packageJsonPath = Path.Combine(modDir, "package.json");
            var configJsonPath = Path.Combine(configDir, "config.json");
            var legacyJsPath = Path.Combine(modDir, "legacy.js");
            var newJsPath = Path.Combine(modDir, "new_feature.js");

            await File.WriteAllTextAsync(
                packageJsonPath,
                """
                {
                  "name": "RealMod",
                  "version": "1.0.0",
                  "author": "RealAuthor"
                }
                """
            );
            await File.WriteAllTextAsync(configJsonPath, """{"existingKey": true}""");
            await File.WriteAllTextAsync(legacyJsPath, "legacy");
            await File.WriteAllTextAsync(Path.Combine(sptRoot, "SPT.Server.exe"), "dummy");
            await File.WriteAllTextAsync(Path.Combine(sptRoot, ".spt_version_test"), "3.11.0");

            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (
                    var archive = new System.IO.Compression.ZipArchive(
                        ms,
                        System.IO.Compression.ZipArchiveMode.Create,
                        true
                    )
                )
                {
                    var pkgEntry = archive.CreateEntry("user/mods/RealMod/package.json");
                    using (var w = new StreamWriter(pkgEntry.Open()))
                    {
                        await w.WriteAsync(
                            """
                            {
                              "name": "RealMod",
                              "version": "1.1.0",
                              "author": "RealAuthor"
                            }
                            """
                        );
                    }

                    var cfgEntry = archive.CreateEntry("user/mods/RealMod/config/config.json");
                    using (var w = new StreamWriter(cfgEntry.Open()))
                    {
                        await w.WriteAsync("""{"existingKey": false, "newKey": 42}""");
                    }

                    var jsEntry = archive.CreateEntry("user/mods/RealMod/new_feature.js");
                    using (var w = new StreamWriter(jsEntry.Open()))
                    {
                        await w.WriteAsync("updated");
                    }
                }

                zipBytes = ms.ToArray();
            }

            var downloadUrl = $"{server.Urls[0]}/downloads/realmod-1.1.0.zip";

            server
                .Given(Request.Create().WithPath("/spt/versions").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            """
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 1,
                                  "version": "3.11.0",
                                  "version_major": 3,
                                  "version_minor": 11,
                                  "version_patch": 0,
                                  "version_labels": "",
                                  "mod_count": 1
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            $$"""
                            {
                              "success": true,
                              "data": [
                                {
                                  "id": 777,
                                  "name": "RealMod",
                                  "slug": "realmod",
                                  "downloads": 100,
                                  "owner": { "id": 1, "name": "RealAuthor" },
                                  "versions": [
                                    {
                                      "id": 10,
                                      "mod_id": 777,
                                      "version": "1.0.0",
                                      "spt_version_constraint": "~3.11.0",
                                      "link": "{{downloadUrl}}"
                                    },
                                    {
                                      "id": 11,
                                      "mod_id": 777,
                                      "version": "1.1.0",
                                      "spt_version_constraint": "~3.11.0",
                                      "link": "{{downloadUrl}}"
                                    }
                                  ]
                                }
                              ]
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/updates").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithBody(
                            $$"""
                            {
                              "success": true,
                              "data": {
                                "updates": [
                                  {
                                    "current_version": {
                                      "mod_id": 777,
                                      "version": "1.0.0",
                                      "spt_version_constraint": "~3.11.0"
                                    },
                                    "recommended_version": {
                                      "mod_id": 777,
                                      "version": "1.1.0",
                                      "spt_version_constraint": "~3.11.0",
                                      "link": "{{downloadUrl}}"
                                    }
                                  }
                                ]
                              }
                            }
                            """
                        )
                );

            server
                .Given(Request.Create().WithPath("/mods/dependencies").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("""{"success": true, "data": []}"""));

            server
                .Given(Request.Create().WithPath("/downloads/realmod-1.1.0.zip").UsingGet())
                .RespondWith(
                    Response
                        .Create()
                        .WithStatusCode(200)
                        .WithHeader("Content-Type", "application/zip")
                        .WithBody(zipBytes)
                );

            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var originalOut = Console.Out;

            try
            {
                // 1. Run real update command
                var updateOut = new StringWriter();
                Console.SetOut(updateOut);
                var updateExit = await Program.Main(["cli", "update", sptRoot, "--all", "-y", "-f", "json"]);
                Assert.Equal(ExitCodes.Success, updateExit);

                using (var updateDoc = System.Text.Json.JsonDocument.Parse(updateOut.ToString().Trim()))
                {
                    var item = Assert.Single(updateDoc.RootElement.EnumerateArray());
                    Assert.True(item.GetProperty("success").GetBoolean());
                    Assert.Equal("1.1.0", item.GetProperty("newVersion").GetString());
                    Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("backupPath").GetString()));
                }

                // Verify on-disk post-update state & config preservation
                Assert.Contains("1.1.0", await File.ReadAllTextAsync(packageJsonPath));
                Assert.True(File.Exists(newJsPath));
                Assert.False(File.Exists(legacyJsPath));
                Assert.Contains("true", await File.ReadAllTextAsync(configJsonPath));
                Assert.True(File.Exists(configJsonPath + ".new"));
                Assert.Contains("newKey", await File.ReadAllTextAsync(configJsonPath + ".new"));

                // 2. List backups scoped to sptRoot
                var listOut = new StringWriter();
                Console.SetOut(listOut);
                var listExit = await Program.Main(["cli", "rollback", sptRoot, "--list", "-f", "json"]);
                Assert.Equal(ExitCodes.Success, listExit);

                using (var listDoc = System.Text.Json.JsonDocument.Parse(listOut.ToString().Trim()))
                {
                    var backupItem = Assert.Single(listDoc.RootElement.EnumerateArray());
                    Assert.Equal("RealMod", backupItem.GetProperty("modName").GetString());
                    Assert.Equal("1.0.0", backupItem.GetProperty("version").GetString());
                }

                // 3. Roll back the update and verify disk returns to pre-update state
                var rollbackOut = new StringWriter();
                Console.SetOut(rollbackOut);
                var rollbackExit = await Program.Main([
                    "cli",
                    "rollback",
                    sptRoot,
                    "--mod",
                    "RealMod",
                    "-y",
                    "-f",
                    "json",
                ]);
                Assert.Equal(ExitCodes.Success, rollbackExit);

                using (var rollbackDoc = System.Text.Json.JsonDocument.Parse(rollbackOut.ToString().Trim()))
                {
                    var restoreItem = Assert.Single(rollbackDoc.RootElement.EnumerateArray());
                    Assert.Equal("RealMod", restoreItem.GetProperty("modName").GetString());
                    Assert.Equal("1.0.0", restoreItem.GetProperty("version").GetString());
                }

                Assert.Contains("1.0.0", await File.ReadAllTextAsync(packageJsonPath));
                Assert.True(File.Exists(legacyJsPath));
                Assert.False(File.Exists(newJsPath));
                Assert.False(File.Exists(configJsonPath + ".new"));
                Assert.Contains("true", await File.ReadAllTextAsync(configJsonPath));
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }
        }
        finally
        {
            server.Stop();
            server.Dispose();
            Environment.SetEnvironmentVariable("ForgeApiOptions__BaseUrl", originalForgeApiUrl);
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_utility_commands_rollback_create_ignore_diag_clean_preserve_backups()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "cme_utils_e2e_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(tempDir, "SPT");
        var diagOutputZip = Path.Combine(tempDir, "exported", "custom-diag.zip");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");

        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            var modDir = Path.Combine(sptRoot, "user", "mods", "UtilMod");
            Directory.CreateDirectory(modDir);
            await File.WriteAllTextAsync(
                Path.Combine(modDir, "package.json"),
                """
                {
                  "name": "UtilMod",
                  "version": "1.0.0",
                  "author": "UtilAuthor"
                }
                """
            );
            await File.WriteAllTextAsync(Path.Combine(sptRoot, "SPT.Server.exe"), "dummy");
            await File.WriteAllTextAsync(Path.Combine(sptRoot, ".spt_version_test"), "3.11.0");

            var logsDir = Path.Combine(tempDir, "logs");
            Directory.CreateDirectory(logsDir);
            await File.WriteAllTextAsync(Path.Combine(logsDir, "app.log"), "sample-log-entry");

            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var originalOut = Console.Out;

            try
            {
                // 1. Create manual backup via rollback --create
                var createOut = new StringWriter();
                Console.SetOut(createOut);
                var createExit = await Program.Main(["cli", "rollback", sptRoot, "--create", "-y", "-f", "json"]);
                Assert.Equal(ExitCodes.Success, createExit);

                string backupZipPath;
                using (var createDoc = System.Text.Json.JsonDocument.Parse(createOut.ToString().Trim()))
                {
                    var created = Assert.Single(createDoc.RootElement.EnumerateArray());
                    backupZipPath = created.GetProperty("backupZipPath").GetString()!;
                    Assert.True(File.Exists(backupZipPath));
                }

                // 2. Reject invalid ignore add, then add/list/remove valid ignore
                var badIgnoreOut = new StringWriter();
                Console.SetOut(badIgnoreOut);
                var badIgnoreExit = await Program.Main(["cli", "ignore", "add", "0", "1.0.0", "2.0.0", "-f", "json"]);
                Assert.Equal(ExitCodes.Error, badIgnoreExit);

                var addIgnoreOut = new StringWriter();
                Console.SetOut(addIgnoreOut);
                var addIgnoreExit = await Program.Main([
                    "cli",
                    "ignore",
                    "add",
                    "555",
                    "1.0.0",
                    "1.2.0",
                    "--name",
                    "UtilMod",
                    "-f",
                    "json",
                ]);
                Assert.Equal(ExitCodes.Success, addIgnoreExit);

                var rmIgnoreOut = new StringWriter();
                Console.SetOut(rmIgnoreOut);
                var rmIgnoreExit = await Program.Main(["cli", "ignore", "remove", "555", "-f", "json"]);
                Assert.Equal(ExitCodes.Success, rmIgnoreExit);
                using (var rmDoc = System.Text.Json.JsonDocument.Parse(rmIgnoreOut.ToString().Trim()))
                {
                    Assert.Equal(1, rmDoc.RootElement.GetProperty("removedCount").GetInt32());
                }

                // 3. Export diagnostics to custom -o path
                var diagOut = new StringWriter();
                Console.SetOut(diagOut);
                var diagExit = await Program.Main(["cli", "diag", "-o", diagOutputZip, "-f", "json"]);
                Assert.Equal(ExitCodes.Success, diagExit);
                Assert.True(File.Exists(diagOutputZip));

                // 4. Clean AppData and confirm backups survive while logs/cache are cleared
                var cleanOut = new StringWriter();
                Console.SetOut(cleanOut);
                var cleanExit = await Program.Main(["cli", "clean", "--yes", "-f", "json"]);
                Assert.Equal(ExitCodes.Success, cleanExit);
                Assert.True(File.Exists(backupZipPath));
                Assert.False(File.Exists(Path.Combine(logsDir, "app.log")));
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_when_gui_help_passed_prints_usage_and_exits_without_starting_kestrel()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "cme_gui_help_" + Guid.NewGuid().ToString("N"));
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
        var testConsole = new Spectre.Console.Testing.TestConsole();
        Spectre.Console.AnsiConsole.Console = testConsole;

        try
        {
            var exitLong = await Program.Main(["gui", "--help"]);
            Assert.Equal(ExitCodes.Success, exitLong);
            Assert.Contains("--host", testConsole.Output);
            Assert.Contains("--allowed-hosts", testConsole.Output);
            Assert.Contains("--port", testConsole.Output);
            Assert.Contains("--no-browser", testConsole.Output);
            Assert.DoesNotContain("Starting CheckModsExtended Web Manager", testConsole.Output);

            var shortConsole = new Spectre.Console.Testing.TestConsole();
            Spectre.Console.AnsiConsole.Console = shortConsole;
            var exitShort = await Program.Main(["gui", "-h"]);
            Assert.Equal(ExitCodes.Success, exitShort);
            Assert.Contains("gui", shortConsole.Output);
            Assert.DoesNotContain("Starting CheckModsExtended Web Manager", shortConsole.Output);
        }
        finally
        {
            Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Program_main_accepts_short_equals_type_switch_in_cli_and_gui_modes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "cme_short_eq_" + Guid.NewGuid().ToString("N"));
        var sptRoot = Path.Combine(tempDir, "SPT");
        var originalAppDir = Environment.GetEnvironmentVariable("AppPaths__AppDataDirectory");
        Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", tempDir);

        try
        {
            var fakeModDir = Path.Combine(sptRoot, "user", "mods", "FakeMod");
            Directory.CreateDirectory(fakeModDir);
            await File.WriteAllTextAsync(
                Path.Combine(fakeModDir, "package.json"),
                """
                {
                  "name": "FakeMod",
                  "version": "1.0.0",
                  "author": "FakeAuthor"
                }
                """
            );
            await File.WriteAllTextAsync(Path.Combine(sptRoot, "SPTarkov.Server.Core.dll"), "dummy");
            await File.WriteAllTextAsync(Path.Combine(sptRoot, ".spt_version_test"), "3.8.0");

            var originalAnsiConsole = Spectre.Console.AnsiConsole.Console;
            var testConsole = new Spectre.Console.Testing.TestConsole();
            var originalOut = Console.Out;
            var sw = new StringWriter();

            try
            {
                Spectre.Console.AnsiConsole.Console = testConsole;
                Console.SetOut(sw);

                var cliExit = await Program.Main(["cli", "list", sptRoot, "-t=server", "-y", "-f=json"]);
                Assert.Equal(ExitCodes.Success, cliExit);
                using var doc = System.Text.Json.JsonDocument.Parse(sw.ToString().Trim());
                Assert.Equal(1, doc.RootElement.GetArrayLength());

                var guiHelpExit = await Program.Main(["gui", "-t=server", "--help"]);
                Assert.Equal(ExitCodes.Success, guiHelpExit);
            }
            finally
            {
                Console.SetOut(originalOut);
                Spectre.Console.AnsiConsole.Console = originalAnsiConsole;
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AppPaths__AppDataDirectory", originalAppDir);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException) { }
            }
        }
    }
}
