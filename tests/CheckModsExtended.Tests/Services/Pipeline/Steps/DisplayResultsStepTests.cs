using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Models;
using CheckModsExtended.Models.Pipeline;
using CheckModsExtended.Services.Pipeline.Steps;
using CheckModsExtended.Tests.Fakes;
using Xunit;

namespace CheckModsExtended.Tests.Services.Pipeline.Steps;

[Collection("Sequential")]
public class DisplayResultsStepTests
{
    [Fact]
    public async Task ExecuteAsync_DisplaysSummary()
    {
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<DisplayResultsStep>();
        var config = new RuntimeConfig();
        var step = new DisplayResultsStep(reporter, logger, config);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods = new List<Mod>
            {
                new Mod
                {
                    Status = ModStatus.Verified,
                    Local = new LocalModIdentity
                    {
                        Guid = "test",
                        FilePath = "t",
                        IsServerMod = false,
                        LocalName = "t",
                        LocalAuthor = "t",
                        LocalVersion = "1",
                    },
                },
            },
        };

        var ex = await Record.ExceptionAsync(() => step.ExecuteAsync(context, CancellationToken.None));
        Assert.Null(ex);
    }

    [Fact]
    public async Task Executeasync_format_csv_writes_headers_and_escaped_rows()
    {
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<DisplayResultsStep>();
        var config = new RuntimeConfig { Format = "csv" };
        var step = new DisplayResultsStep(reporter, logger, config);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods =
            [
                new Mod
                {
                    Status = ModStatus.Verified,
                    Local = new LocalModIdentity
                    {
                        Guid = "com.test.mod",
                        FilePath = "BepInEx/plugins/test.dll",
                        IsServerMod = false,
                        LocalName = "Test, Mod \"Special\"",
                        LocalAuthor = "Author",
                        LocalVersion = "1.0.0",
                    },
                    Api = new ForgeApiMetadata { ApiModId = 1234, ApiName = "Test, Mod \"Special\"" },
                    Update = new ModUpdateState
                    {
                        UpdateStatus = UpdateStatus.UpdateAvailable,
                        LatestVersion = "2.0.0",
                    },
                },
            ],
        };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);
        try
        {
            await step.ExecuteAsync(context, CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var output = stringWriter.ToString();
        var lines = output.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);

        Assert.True(lines.Length >= 2);
        Assert.Equal("Name,Status,InstalledVersion,LatestVersion,IsClientMod,IsServerMod,ApiModId", lines[0]);
        Assert.Equal("\"Test, Mod \"\"Special\"\"\",UpdateAvailable,1.0.0,2.0.0,True,False,1234", lines[1]);
    }

    [Fact]
    public async Task Executeasync_format_json_writes_json_output()
    {
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<DisplayResultsStep>();
        var config = new RuntimeConfig { Format = "json" };
        var step = new DisplayResultsStep(reporter, logger, config);

        var context = new UpdateWorkflowContext
        {
            Args = [],
            Mods =
            [
                new Mod
                {
                    Status = ModStatus.Verified,
                    Local = new LocalModIdentity
                    {
                        Guid = "com.test.mod",
                        FilePath = "user/mods/test",
                        IsServerMod = true,
                        LocalName = "Json Test Mod",
                        LocalAuthor = "Author",
                        LocalVersion = "1.0.0",
                    },
                },
            ],
        };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);
        try
        {
            await step.ExecuteAsync(context, CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var output = stringWriter.ToString();
        Assert.Contains("Json Test Mod", output);
        Assert.Contains("com.test.mod", output);
    }

    [Fact]
    public async Task Executeasync_zero_mods_emits_empty_json_array_and_csv_header()
    {
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<DisplayResultsStep>();
        var emptyContext = new UpdateWorkflowContext
        {
            Args = [],
            Mods = [],
            NoModsFound = true,
        };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var jsonWriter = new StringWriter();
        Console.SetOut(jsonWriter);
        try
        {
            var jsonStep = new DisplayResultsStep(reporter, logger, new RuntimeConfig { Format = "json" });
            await jsonStep.ExecuteAsync(emptyContext, CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOut);
        }
        Assert.Equal("[]", jsonWriter.ToString().Trim());

        using var csvWriter = new StringWriter();
        Console.SetOut(csvWriter);
        try
        {
            var csvStep = new DisplayResultsStep(reporter, logger, new RuntimeConfig { Format = "csv" });
            await csvStep.ExecuteAsync(emptyContext, CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOut);
        }
        Assert.Equal(
            "Name,Status,InstalledVersion,LatestVersion,IsClientMod,IsServerMod,ApiModId",
            csvWriter.ToString().Trim()
        );
    }

    [Fact]
    public async Task Executeasync_format_csv_does_not_attribute_unconfirmed_fuzzy_candidate_forge_fields()
    {
        var reporter = new FakeModCheckReporter();
        var logger = new FakeLogger<DisplayResultsStep>();
        var step = new DisplayResultsStep(reporter, logger, new RuntimeConfig { Format = "csv" });

        var fuzzyMod = new Mod
        {
            Status = ModStatus.NeedsConfirmation,
            Local = new LocalModIdentity
            {
                Guid = "com.local.fuzzy",
                FilePath = "BepInEx/plugins/fuzzy.dll",
                IsServerMod = false,
                LocalName = "Local Fuzzy Mod",
                LocalAuthor = "LocalAuthor",
                LocalVersion = "1.0.0",
            },
            Api = new ForgeApiMetadata { ApiModId = 9999, ApiName = "Unconfirmed Forge Name" },
            Update = new ModUpdateState { UpdateStatus = UpdateStatus.Unknown, LatestVersion = "9.9.9" },
        };

        var context = new UpdateWorkflowContext { Args = [], Mods = [fuzzyMod] };

        _ = Spectre.Console.AnsiConsole.Console;
        var originalOut = Console.Out;
        using var sw = new StringWriter();
        Console.SetOut(sw);
        try
        {
            await step.ExecuteAsync(context, CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var lines = sw.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Local Fuzzy Mod,NeedsConfirmation,1.0.0,,True,False,", lines[1]);
    }
}
