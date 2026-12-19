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

    [Fact]
    public async Task ExportLogsAsync_DefaultLogsDir_ExcludesZipFilesAndReturnsNullWhenNoEligibleFilesRemain()
    {
        var fakeFs = new FakeFileSystem();
        var appDataDir = Path.Combine(Path.GetTempPath(), "diag_zip_filter_appdata");
        var logsDir = Path.Combine(appDataDir, "logs");
        var outputZipPath = Path.Combine(Path.GetTempPath(), "diag_zip_filter_out", "export.zip");
        fakeFs.CreateDirectory(logsDir);

        var service = new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = appDataDir }),
            Options.Create(new LoggingOptions()),
            fakeFs
        );

        Assert.Null(await service.ExportLogsAsync(outputZipPath));
        Assert.False(fakeFs.Files.ContainsKey(outputZipPath));

        fakeFs.Files[Path.Combine(logsDir, "spt-check-mods-logs-old.zip")] = Encoding.UTF8.GetBytes("old zip");
        Assert.Null(await service.ExportLogsAsync(outputZipPath));
        Assert.False(fakeFs.Files.ContainsKey(outputZipPath));

        fakeFs.Files[Path.Combine(logsDir, "checkmod.log")] = Encoding.UTF8.GetBytes("fresh log");
        var exported = await service.ExportLogsAsync(outputZipPath);

        Assert.Equal(outputZipPath, exported);
        using var ms = new MemoryStream(fakeFs.Files[outputZipPath], writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        var entryNames = archive.Entries.Select(e => e.FullName).ToArray();
        Assert.Equal(["checkmod.log"], entryNames);
    }

    [Fact]
    public async Task ExportLogsAsync_CustomRootedLogFilePath_ExcludesPrefixCollisionsAndZipFiles()
    {
        var fakeFs = new FakeFileSystem();
        var customLogsDir = Path.Combine(Path.GetTempPath(), "custom_strict_diag_logs");
        var customLogPath = Path.Combine(customLogsDir, "my-app.log");
        var outputZipPath = Path.Combine(Path.GetTempPath(), "diag_strict_out", "bundle.zip");

        fakeFs.CreateDirectory(customLogsDir);
        fakeFs.Files[customLogPath] = Encoding.UTF8.GetBytes("primary");
        fakeFs.Files[Path.Combine(customLogsDir, "my-app_001.log")] = Encoding.UTF8.GetBytes("rolled");
        fakeFs.Files[Path.Combine(customLogsDir, "my-app20261127.log")] = Encoding.UTF8.GetBytes("dated");
        fakeFs.Files[Path.Combine(customLogsDir, "my-app20261127_002.log")] = Encoding.UTF8.GetBytes("dated+rolled");
        fakeFs.Files[Path.Combine(customLogsDir, "my-application.log")] = Encoding.UTF8.GetBytes("other app");
        fakeFs.Files[Path.Combine(customLogsDir, "my-app-other.log")] = Encoding.UTF8.GetBytes("hyphen sibling");
        fakeFs.Files[Path.Combine(customLogsDir, "my-app_backup.log")] = Encoding.UTF8.GetBytes("backup");
        fakeFs.Files[Path.Combine(customLogsDir, "my-app.zip")] = Encoding.UTF8.GetBytes("zip");

        var service = new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = Path.Combine(Path.GetTempPath(), "unused_appdata") }),
            Options.Create(new LoggingOptions { LogFilePath = customLogPath }),
            fakeFs
        );

        var result = await service.ExportLogsAsync(outputZipPath);

        Assert.Equal(outputZipPath, result);
        using var ms = new MemoryStream(fakeFs.Files[outputZipPath], writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        var entryNames = archive.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["my-app.log", "my-app20261127.log", "my-app20261127_002.log", "my-app_001.log"], entryNames);
    }

    [Fact]
    public async Task ResolveLogFilePath_And_ExportLogsAsync_HandleTrailingSeparatorAndDriveRelativePathsSafely()
    {
        var fakeFs = new FakeFileSystem();
        var appData = Path.Combine(Path.GetTempPath(), "safe_resolve_appdata");
        var appPaths = new AppPaths { AppDataDirectory = appData };
        var customDir = Path.Combine(Path.GetTempPath(), "trailing_custom_logs");
        var trailingDirInput = customDir + Path.DirectorySeparatorChar;
        var outputZipPath = Path.Combine(Path.GetTempPath(), "trailing_diag_out", "bundle.zip");

        var trailingResolved = LoggingServiceCollectionExtensions.ResolveLogFilePath(
            new LoggingOptions { LogFilePath = trailingDirInput },
            appPaths
        );
        Assert.Equal(Path.Combine(customDir, "checkmod.log"), trailingResolved);

        fakeFs.CreateDirectory(customDir);
        fakeFs.Files[Path.Combine(customDir, "checkmod.log")] = Encoding.UTF8.GetBytes("active");
        fakeFs.Files[Path.Combine(customDir, "unrelated.txt")] = Encoding.UTF8.GetBytes("secret");

        var trailingService = new DiagnosticService(
            Options.Create(appPaths),
            Options.Create(new LoggingOptions { LogFilePath = trailingDirInput }),
            fakeFs
        );
        var trailingExport = await trailingService.ExportLogsAsync(outputZipPath);

        Assert.Equal(outputZipPath, trailingExport);
        using (var ms = new MemoryStream(fakeFs.Files[outputZipPath], writable: false))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            Assert.Equal(["checkmod.log"], archive.Entries.Select(e => e.FullName).ToArray());
        }

        if (OperatingSystem.IsWindows())
        {
            var drivePrefix = Path.GetPathRoot(Path.GetTempPath())!
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var driveRelativeInput = $"{drivePrefix}drive-rel.log";
            var driveRelativeResolved = LoggingServiceCollectionExtensions.ResolveLogFilePath(
                new LoggingOptions { LogFilePath = driveRelativeInput },
                appPaths
            );

            Assert.True(Path.IsPathFullyQualified(driveRelativeResolved));
            Assert.Equal(Path.Combine(appData, "logs", "drive-rel.log"), driveRelativeResolved);
        }
    }

    [Fact]
    public async Task ExportLogsAsync_ExplicitZipTarget_PreservesCheckModsDiagnosticsNameWhenNew_AndNeverOverwritesExistingZip()
    {
        var fakeFs = new FakeFileSystem();
        var appDataDir = Path.Combine(Path.GetTempPath(), "diag_no_overwrite_appdata");
        var logsDir = Path.Combine(appDataDir, "logs");
        var outDir = Path.Combine(Path.GetTempPath(), "diag_no_overwrite_out");
        var requestedZip = Path.Combine(outDir, "CheckMods-Diagnostics.zip");

        fakeFs.CreateDirectory(logsDir);
        fakeFs.Files[Path.Combine(logsDir, "checkmod.log")] = Encoding.UTF8.GetBytes("log entry");

        var service = new DiagnosticService(
            Options.Create(new AppPaths { AppDataDirectory = appDataDir }),
            Options.Create(new LoggingOptions()),
            fakeFs
        );

        // 1. Non-colliding export keeps exact CheckMods-Diagnostics.zip filename
        var firstExport = await service.ExportLogsAsync(requestedZip);
        Assert.Equal(requestedZip, firstExport);
        Assert.True(fakeFs.FileExists(requestedZip));

        // 2. Colliding export NEVER overwrites existing .zip archive (e.g. an existing backup or prior export)
        var protectedBytes = Encoding.UTF8.GetBytes("EXISTING-ARCHIVE-MUST-SURVIVE");
        fakeFs.Files[requestedZip] = protectedBytes;

        var secondExport = await service.ExportLogsAsync(requestedZip);
        Assert.NotNull(secondExport);
        Assert.NotEqual(requestedZip, secondExport);
        Assert.Equal(Path.Combine(outDir, "CheckMods-Diagnostics-1.zip"), secondExport);
        Assert.Equal(protectedBytes, fakeFs.Files[requestedZip]);
        Assert.True(fakeFs.FileExists(secondExport!));
    }
}
