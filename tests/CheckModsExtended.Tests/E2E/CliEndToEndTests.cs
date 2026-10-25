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
}
