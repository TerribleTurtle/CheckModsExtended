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

    [Fact]
    public async Task CleanAppDataAsync_deletes_only_owned_files_and_folders_preserving_non_owned_user_data()
    {
        var fakeFs = new FakeFileSystem();
        var appData = Path.Combine(Path.GetTempPath(), "fake_maint_allowlist_" + Guid.NewGuid().ToString("N"));
        var backupsDir = Path.Combine(appData, "backups");
        var scanCachesDir = Path.Combine(appData, "scan_caches");
        var logsDir = Path.Combine(appData, "logs");
        var stagingDir = Path.Combine(appData, "staging", "job1");
        var userModsDir = Path.Combine(appData, "user", "mods", "MyMod");
        var bepInExDir = Path.Combine(appData, "BepInEx", "plugins");

        fakeFs.CreateDirectory(backupsDir);
        fakeFs.CreateDirectory(scanCachesDir);
        fakeFs.CreateDirectory(logsDir);
        fakeFs.CreateDirectory(stagingDir);
        fakeFs.CreateDirectory(userModsDir);
        fakeFs.CreateDirectory(bepInExDir);

        // Owned files
        var scanCache = Path.Combine(appData, "scan_cache.json");
        var confirmedMatches = Path.Combine(appData, "confirmed_matches.json");
        var ignoredUpdates = Path.Combine(appData, "ignored-updates.json");
        var customRelativeIgnores = Path.Combine(appData, "custom-ignores.json");
        var apiKeyFile = Path.Combine(appData, "apikey.txt");
        var orphanTmp = Path.Combine(appData, "scan_cache.json.deadbeef.tmp");
        var perPathCache = Path.Combine(scanCachesDir, "scan_cache_111.json");
        var logFile = Path.Combine(logsDir, "checkmod.log");
        var stagedZip = Path.Combine(stagingDir, "archive.zip");
        fakeFs.Files[scanCache] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[confirmedMatches] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[ignoredUpdates] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[customRelativeIgnores] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[apiKeyFile] = Encoding.UTF8.GetBytes("secret");
        fakeFs.Files[orphanTmp] = Encoding.UTF8.GetBytes("tmp");
        fakeFs.Files[perPathCache] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[logFile] = Encoding.UTF8.GetBytes("log");
        fakeFs.Files[stagedZip] = Encoding.UTF8.GetBytes("zip");

        // Preserved backups + non-owned user/SPT files
        var backupZip = Path.Combine(backupsDir, "mod-1.0.0.zip");
        var sptServerExe = Path.Combine(appData, "SPT.Server.exe");
        var userNotes = Path.Combine(appData, "important-notes.txt");
        var userModPkg = Path.Combine(userModsDir, "package.json");
        var clientPluginDll = Path.Combine(bepInExDir, "SAIN.dll");
        fakeFs.Files[backupZip] = Encoding.UTF8.GetBytes("backup");
        fakeFs.Files[sptServerExe] = Encoding.UTF8.GetBytes("exe");
        fakeFs.Files[userNotes] = Encoding.UTF8.GetBytes("notes");
        fakeFs.Files[userModPkg] = Encoding.UTF8.GetBytes("{}");
        fakeFs.Files[clientPluginDll] = Encoding.UTF8.GetBytes("dll");

        var service = new MaintenanceService(
            Options.Create(new AppPaths { AppDataDirectory = appData }),
            fakeFs,
            Options.Create(new IgnoredUpdateOptions { FilePath = "custom-ignores.json" })
        );

        var cleaned = await service.CleanAppDataAsync();

        Assert.True(cleaned);
        Assert.False(fakeFs.FileExists(scanCache));
        Assert.False(fakeFs.FileExists(confirmedMatches));
        Assert.False(fakeFs.FileExists(ignoredUpdates));
        Assert.False(fakeFs.FileExists(customRelativeIgnores));
        Assert.False(fakeFs.FileExists(apiKeyFile));
        Assert.False(fakeFs.FileExists(orphanTmp));
        Assert.False(fakeFs.FileExists(perPathCache));
        Assert.False(fakeFs.FileExists(logFile));
        Assert.False(fakeFs.FileExists(stagedZip));
        Assert.False(fakeFs.DirectoryExists(scanCachesDir));
        Assert.False(fakeFs.DirectoryExists(logsDir));
        Assert.False(fakeFs.DirectoryExists(Path.Combine(appData, "staging")));

        Assert.True(fakeFs.FileExists(backupZip));
        Assert.True(fakeFs.FileExists(sptServerExe));
        Assert.True(fakeFs.FileExists(userNotes));
        Assert.True(fakeFs.FileExists(userModPkg));
        Assert.True(fakeFs.FileExists(clientPluginDll));
        Assert.True(fakeFs.DirectoryExists(appData));
    }

    [Fact]
    public async Task CleanAppDataAsync_unlinks_directory_symlinks_and_junctions_without_deleting_external_target_files()
    {
        var externalRoot = Path.Combine(Path.GetTempPath(), "MaintenanceExternal_" + Guid.NewGuid().ToString("N"));
        var externalStagingTarget = Path.Combine(externalRoot, "ExternalStagingTarget");
        var externalLogsTarget = Path.Combine(externalRoot, "ExternalLogsTarget");
        Directory.CreateDirectory(externalStagingTarget);
        Directory.CreateDirectory(externalLogsTarget);

        var stagingCanary = Path.Combine(externalStagingTarget, "do_not_delete.txt");
        var logsCanary = Path.Combine(externalLogsTarget, "keep_external_log.txt");
        await File.WriteAllTextAsync(stagingCanary, "external-staging-data");
        await File.WriteAllTextAsync(logsCanary, "external-logs-data");

        var stagingDir = Path.Combine(_appDataDir, "staging");
        Directory.CreateDirectory(stagingDir);
        var realStagedFile = Path.Combine(stagingDir, "temp.zip");
        await File.WriteAllTextAsync(realStagedFile, "staged");

        var nestedLink = Path.Combine(stagingDir, "escaped_junction");
        var rootOwnedLink = Path.Combine(_appDataDir, "logs");

        try
        {
            CreateDirectoryReparsePoint(nestedLink, externalStagingTarget);
            CreateDirectoryReparsePoint(rootOwnedLink, externalLogsTarget);

            var service = new MaintenanceService(
                Options.Create(new AppPaths { AppDataDirectory = _appDataDir }),
                new FileSystem()
            );

            var result = await service.CleanAppDataAsync();

            Assert.True(result);
            Assert.False(Directory.Exists(nestedLink));
            Assert.False(Directory.Exists(stagingDir));
            Assert.False(Directory.Exists(rootOwnedLink));
            Assert.True(File.Exists(stagingCanary));
            Assert.Equal("external-staging-data", await File.ReadAllTextAsync(stagingCanary));
            Assert.True(File.Exists(logsCanary));
            Assert.Equal("external-logs-data", await File.ReadAllTextAsync(logsCanary));
        }
        finally
        {
            if (Directory.Exists(nestedLink))
            {
                Directory.Delete(nestedLink, recursive: false);
            }

            if (Directory.Exists(rootOwnedLink))
            {
                Directory.Delete(rootOwnedLink, recursive: false);
            }

            if (Directory.Exists(externalRoot))
            {
                try
                {
                    Directory.Delete(externalRoot, recursive: true);
                }
                catch (IOException) { }
            }
        }
    }

    private static void CreateDirectoryReparsePoint(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var mklink = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            )!;
            mklink.WaitForExit();
            if (mklink.ExitCode != 0)
            {
                throw new IOException($"mklink /J failed with exit code {mklink.ExitCode}");
            }

            return;
        }

        Directory.CreateSymbolicLink(linkPath, targetPath);
    }
}
