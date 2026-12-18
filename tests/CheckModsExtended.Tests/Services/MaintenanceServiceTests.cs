using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using CheckModsExtended.Configuration;
using CheckModsExtended.Services;
using CheckModsExtended.Tests.Fixtures;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Options;
using Xunit;

namespace CheckModsExtended.Tests.Services;

public sealed class MaintenanceServiceTests : IDisposable
{
    private readonly string _appDataDir;

    public MaintenanceServiceTests()
    {
        _appDataDir = Path.Combine(Path.GetTempPath(), "MaintenanceServiceTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_appDataDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_appDataDir))
        {
            try
            {
                Directory.Delete(_appDataDir, true);
            }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task CleanAppDataAsync_preserves_backups_folder_and_succeeds_when_log_file_is_locked_open()
    {
        var backupsDir = Path.Combine(_appDataDir, "backups");
        var logsDir = Path.Combine(_appDataDir, "logs");
        var scanCachesDir = Path.Combine(_appDataDir, "scan_caches");
        Directory.CreateDirectory(backupsDir);
        Directory.CreateDirectory(logsDir);
        Directory.CreateDirectory(scanCachesDir);

        var backupZip = Path.Combine(backupsDir, "my_mod_backup.zip");
        var lockedLog = Path.Combine(logsDir, "checkmod.log");
        var cacheFile = Path.Combine(_appDataDir, "scan_cache.json");
        var perPathCacheFile = Path.Combine(scanCachesDir, "scan_cache_abc.json");

        await File.WriteAllTextAsync(backupZip, "keep-me");
        await File.WriteAllTextAsync(lockedLog, "active-log");
        await File.WriteAllTextAsync(cacheFile, "{}");
        await File.WriteAllTextAsync(perPathCacheFile, "{}");

        var service = new MaintenanceService(
            Options.Create(new AppPaths { AppDataDirectory = _appDataDir }),
            new FileSystem()
        );

        using var lockStream = new FileStream(lockedLog, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        var result = await service.CleanAppDataAsync();

        Assert.True(result);
        Assert.True(File.Exists(backupZip));
        Assert.False(File.Exists(cacheFile));
        Assert.False(File.Exists(perPathCacheFile));
        Assert.False(Directory.Exists(scanCachesDir));
        if (OperatingSystem.IsWindows())
        {
            // Windows mandatory file locks prevent deleting an open FileShare.Read log handle;
            // POSIX unlinks the directory entry cleanly while keeping the open descriptor alive.
            Assert.True(File.Exists(lockedLog));
        }
    }

    [Fact]
    public async Task CleanAppDataAsync_tolerates_io_exception_on_locked_file_and_cleans_other_entries()
    {
        var fakeFs = new FakeFileSystem();
        var appData = Path.Combine(Path.GetTempPath(), "fake_maint_locked_" + Guid.NewGuid().ToString("N"));
        var backupsDir = Path.Combine(appData, "backups");
        var logsDir = Path.Combine(appData, "logs");
        var scanCachesDir = Path.Combine(appData, "scan_caches");
        fakeFs.CreateDirectory(backupsDir);
        fakeFs.CreateDirectory(logsDir);
        fakeFs.CreateDirectory(scanCachesDir);

        var backupZip = Path.Combine(backupsDir, "my_mod_backup.zip");
        var lockedLog = Path.Combine(logsDir, "checkmod.log");
        var cacheFile = Path.Combine(appData, "scan_cache.json");
        var perPathCacheFile = Path.Combine(scanCachesDir, "scan_cache_abc.json");
        fakeFs.Files[backupZip] = Encoding.UTF8.GetBytes("keep-me");
        fakeFs.Files[lockedLog] = Encoding.UTF8.GetBytes("active-log");
        fakeFs.Files[cacheFile] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[perPathCacheFile] = Encoding.UTF8.GetBytes("{}");
        fakeFs.PathsToThrowIOException.Add(lockedLog);

        var service = new MaintenanceService(Options.Create(new AppPaths { AppDataDirectory = appData }), fakeFs);

        var result = await service.CleanAppDataAsync();

        Assert.True(result);
        Assert.True(fakeFs.Files.ContainsKey(backupZip));
        Assert.True(fakeFs.Files.ContainsKey(lockedLog));
        Assert.True(fakeFs.DirectoryExists(logsDir));
        Assert.False(fakeFs.FileExists(cacheFile));
        Assert.False(fakeFs.FileExists(perPathCacheFile));
        Assert.False(fakeFs.DirectoryExists(scanCachesDir));
    }

    [Fact]
    public async Task CleanAppDataAsync_routes_operations_through_ifilesystem_and_preserves_backups()
    {
        var fakeFs = new FakeFileSystem();
        var appData = Path.Combine(Path.GetTempPath(), "fake_maint_appdata");
        var backupsDir = Path.Combine(appData, "backups");
        var cacheDir = Path.Combine(appData, "scan_caches");
        fakeFs.CreateDirectory(backupsDir);
        fakeFs.CreateDirectory(cacheDir);

        var backupFile = Path.Combine(backupsDir, "mod.zip");
        var cacheFile = Path.Combine(cacheDir, "cache.json");
        var rootFile = Path.Combine(appData, "scan_cache.json");
        fakeFs.Files[backupFile] = Encoding.UTF8.GetBytes("backup");
        fakeFs.Files[cacheFile] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[rootFile] = Encoding.UTF8.GetBytes("{}");

        var service = new MaintenanceService(Options.Create(new AppPaths { AppDataDirectory = appData }), fakeFs);

        var result = await service.CleanAppDataAsync();

        Assert.True(result);
        Assert.True(fakeFs.FileExists(backupFile));
        Assert.False(fakeFs.FileExists(cacheFile));
        Assert.False(fakeFs.FileExists(rootFile));
        Assert.False(fakeFs.DirectoryExists(cacheDir));
    }
}
