using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Extensions;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fixtures;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public class DiagnosticServiceTests : IDisposable
{
    private readonly string _testBaseDir;

    public DiagnosticServiceTests()
    {
        _testBaseDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testBaseDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testBaseDir))
        {
            try
            {
                Directory.Delete(_testBaseDir, true);
            }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task ExportLogsAsync_NoLogsDir_ReturnsNull()
    {
        var appPaths = new AppPaths { AppDataDirectory = _testBaseDir };
        var options = Options.Create(appPaths);
        var service = new DiagnosticService(options, Options.Create(new LoggingOptions()), new FileSystem());

        var result = await service.ExportLogsAsync();

        Assert.Null(result);
    }

    [Fact]
    public async Task ExportLogsAsync_WithLogsDir_ReturnsZipPath()
    {
        var appPaths = new AppPaths { AppDataDirectory = _testBaseDir };
        var logsDir = Path.Combine(_testBaseDir, "logs");
        Directory.CreateDirectory(logsDir);
        File.WriteAllText(Path.Combine(logsDir, "test-log.txt"), "fake log data");

        var options = Options.Create(appPaths);
        var service = new DiagnosticService(options, Options.Create(new LoggingOptions()), new FileSystem());

        var result = await service.ExportLogsAsync();

        Assert.NotNull(result);
        Assert.True(File.Exists(result));

        // Cleanup the created zip file in current directory
        if (File.Exists(result))
        {
            File.Delete(result);
        }
    }

    [Fact]
    public async Task ExportLogsAsync_CustomRootedLogFilePath_BundlesMatchingRolledLogsOnlyOverIFileSystem()
    {
        var fakeFs = new FakeFileSystem();
        var customLogsDir = Path.Combine(Path.GetTempPath(), "custom_diag_logs");
        var customLogPath = Path.Combine(customLogsDir, "my-app.log");
        var rolledLogPath = Path.Combine(customLogsDir, "my-app_001.log");
        var datedLogPath = Path.Combine(customLogsDir, "my-app20261127.log");
        var unrelatedTxtPath = Path.Combine(customLogsDir, "secrets.txt");
        var otherLogPath = Path.Combine(customLogsDir, "other.log");
        var outputZipPath = Path.Combine(Path.GetTempPath(), "diag_out", "bundle.zip");

        fakeFs.CreateDirectory(customLogsDir);
        fakeFs.Files[customLogPath] = Encoding.UTF8.GetBytes("primary log");
        fakeFs.Files[rolledLogPath] = Encoding.UTF8.GetBytes("rolled log");
        fakeFs.Files[datedLogPath] = Encoding.UTF8.GetBytes("dated log");
        fakeFs.Files[unrelatedTxtPath] = Encoding.UTF8.GetBytes("do not include");
        fakeFs.Files[otherLogPath] = Encoding.UTF8.GetBytes("other app log");

        var service = new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = Path.Combine(Path.GetTempPath(), "missing_appdata") }),
            Options.Create(new LoggingOptions { LogFilePath = customLogPath }),
            fakeFs
        );

        var result = await service.ExportLogsAsync(outputZipPath);

        Assert.Equal(outputZipPath, result);
        Assert.True(fakeFs.Files.ContainsKey(outputZipPath));

        using var ms = new MemoryStream(fakeFs.Files[outputZipPath], writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        var entryNames = archive.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(["my-app.log", "my-app20261127.log", "my-app_001.log"], entryNames);
    }

    [Fact]
    public async Task ExportLogsAsync_CustomRootedLogFilePath_ReturnsNullWhenNoMatchingLogFilesExist()
    {
        var fakeFs = new FakeFileSystem();
        var customLogsDir = Path.Combine(Path.GetTempPath(), "custom_empty_logs");
        fakeFs.CreateDirectory(customLogsDir);
        fakeFs.Files[Path.Combine(customLogsDir, "unrelated.txt")] = Encoding.UTF8.GetBytes("ignore me");

        var service = new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = Path.Combine(Path.GetTempPath(), "appdata_unused") }),
            Options.Create(new LoggingOptions { LogFilePath = Path.Combine(customLogsDir, "my-app.log") }),
            fakeFs
        );

        var result = await service.ExportLogsAsync();

        Assert.Null(result);
    }

    [Fact]
    public async Task ExportLogsAsync_WhenMoveToDestinationFails_CleansUpOrphanTempArchiveOverIFileSystem()
    {
        var fakeFs = new FakeFileSystem();
        var appDataDir = Path.Combine(Path.GetTempPath(), "diag_fake_appdata");
        var logsDir = Path.Combine(appDataDir, "logs");
        fakeFs.CreateDirectory(logsDir);
        fakeFs.Files[Path.Combine(logsDir, "checkmod.log")] = Encoding.UTF8.GetBytes("log");

        var blockedZip = Path.Combine(Path.GetTempPath(), "diag_blocked", "out.zip");
        fakeFs.CreateDirectory(blockedZip);

        var service = new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = appDataDir }),
            Options.Create(new LoggingOptions()),
            fakeFs
        );

        await Assert.ThrowsAsync<IOException>(() => service.ExportLogsAsync(blockedZip));
        Assert.DoesNotContain(fakeFs.Files.Keys, k => k.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ResolveLogFilePath_HandlesDefaultRelativeAndRootedPaths()
    {
        var appData = Path.Combine(Path.GetTempPath(), "resolve_appdata");
        var appPaths = new AppPaths { AppDataDirectory = appData };

        var defaultResolved = LoggingServiceCollectionExtensions.ResolveLogFilePath(new LoggingOptions(), appPaths);
        Assert.Equal(Path.Combine(appData, "logs", "checkmod.log"), defaultResolved);

        var rootedInput = Path.Combine(Path.GetTempPath(), "custom", "my.log");
        var rootedResolved = LoggingServiceCollectionExtensions.ResolveLogFilePath(
            new LoggingOptions { LogFilePath = rootedInput },
            appPaths
        );
        Assert.Equal(rootedInput, rootedResolved);
    }
}
