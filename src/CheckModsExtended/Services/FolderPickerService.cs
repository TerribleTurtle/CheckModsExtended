using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;
using CheckModsExtended.Services.Web;
using CheckModsExtended.Utils;
using Microsoft.Extensions.Logging;

namespace CheckModsExtended.Services;

/// <summary>
/// Provides local directory browsing and native OS folder selection dialogs.
/// </summary>
public sealed class FolderPickerService(IFileSystem fileSystem, ILogger<FolderPickerService> logger)
    : IFolderPickerService
{
    private static readonly string[] _sptCoreExecutableNames =
    [
        "SPT.Server.exe",
        "SPTarkov.Server.Core.dll",
        "SPT.Server.Linux",
        "SPT.Server",
        "Aki.Server.exe",
        "Aki.Server",
    ];

    private static readonly string[] _nestedSptFolderNames = ["SPT", "SPT_Runtime"];

    /// <inheritdoc />
    public bool IsNativeDialogSupported
    {
        get { return OperatingSystem.IsWindows() && Environment.UserInteractive; }
    }

    /// <inheritdoc />
    public DirectoryBrowseResponse BrowseDirectory(string path)
    {
        var currentPath = Path.GetFullPath(path);
        string? parentPath = null;
        try
        {
            parentPath = Directory.GetParent(currentPath)?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogDebug(ex, "Could not resolve parent directory for {Path}", currentPath);
        }

        var isCurrentSptRoot = IsSptDirectory(currentPath);
        var drives = GetAvailableDrives(currentPath);
        var directories = GetSubdirectories(currentPath);

        return new DirectoryBrowseResponse(currentPath, parentPath, isCurrentSptRoot, drives, directories);
    }

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(string? initialDirectory = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive)
        {
            return Task.FromResult<string?>(null);
        }

        return PickFolderWindowsAsync(initialDirectory, cancellationToken);
    }

    private List<string> GetAvailableDrives(string fallbackPath)
    {
        var drives = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady && drive.DriveType != DriveType.Network)
                {
                    drives.Add(drive.RootDirectory.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            logger.LogDebug(ex, "Could not enumerate system drives");
        }

        if (drives.Count == 0)
        {
            var root = Path.GetPathRoot(fallbackPath);
            if (!string.IsNullOrWhiteSpace(root))
            {
                drives.Add(root);
            }
        }

        drives.Sort(StringComparer.OrdinalIgnoreCase);
        return drives;
    }

    private List<DirectoryEntryDto> GetSubdirectories(string currentPath)
    {
        var entries = new List<DirectoryEntryDto>();
        string[] rawDirs;
        try
        {
            rawDirs = fileSystem.GetDirectories(currentPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            logger.LogDebug(ex, "Could not enumerate directories in {Path}", currentPath);
            return entries;
        }

        foreach (var rawDir in rawDirs)
        {
            var name = Path.GetFileName(rawDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (
                string.IsNullOrWhiteSpace(name)
                || name.StartsWith('.')
                || name.StartsWith('$')
                || string.Equals(name, "System Volume Information", StringComparison.OrdinalIgnoreCase)
            )
            {
                continue;
            }

            string fullDir;
            try
            {
                fullDir = Path.GetFullPath(rawDir);
            }
            catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
            {
                continue;
            }

            entries.Add(new DirectoryEntryDto(name, fullDir, IsSptDirectory(fullDir)));
        }

        return entries
            .OrderByDescending(d => d.IsSptRoot)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private bool IsSptDirectory(string dirPath)
    {
        try
        {
            foreach (var exe in _sptCoreExecutableNames)
            {
                if (fileSystem.FileExists(Path.Combine(dirPath, exe)))
                {
                    return true;
                }
            }

            foreach (var nested in _nestedSptFolderNames)
            {
                var nestedDir = Path.Combine(dirPath, nested);
                foreach (var exe in _sptCoreExecutableNames)
                {
                    if (fileSystem.FileExists(Path.Combine(nestedDir, exe)))
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }

        return false;
    }

    private static readonly SemaphoreSlim _dialogLock = new(1, 1);

    [SupportedOSPlatform("windows")]
    private Task<string?> PickFolderWindowsAsync(string? initialDirectory, CancellationToken cancellationToken)
    {
        if (!_dialogLock.Wait(0, cancellationToken))
        {
            return Task.FromResult<string?>(null);
        }

        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));

        var staThread = new Thread(() =>
        {
            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(cancellationToken);
                    return;
                }

                var selected = ShowWindowsFolderDialog(initialDirectory);
                tcs.TrySetResult(selected);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to open native Windows folder picker dialog");
                tcs.TrySetResult(null);
            }
            finally
            {
                registration.Dispose();
                _dialogLock.Release();
            }
        })
        {
            IsBackground = true,
            Name = "CheckModsFolderPickerSTA",
        };

        staThread.SetApartmentState(ApartmentState.STA);
        try
        {
            staThread.Start();
        }
        catch
        {
            registration.Dispose();
            _dialogLock.Release();
            throw;
        }

        return tcs.Task;
    }

    [SupportedOSPlatform("windows")]
    private static string? ShowWindowsFolderDialog(string? initialDirectory)
    {
        const uint COINIT_APARTMENTTHREADED = 0x2;
        const uint CLSCTX_INPROC_SERVER = 0x1;
        const uint FOS_PICKFOLDERS = 0x00000020;
        const uint FOS_FORCEFILESYSTEM = 0x00000040;
        const uint FOS_PATHMUSTEXIST = 0x00000800;
        const uint SIGDN_FILESYSPATH = 0x80058000;

        var hrInit = NativeMethods.CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
        var shouldUninit = hrInit is 0 or 1; // S_OK or S_FALSE

        var clsidFileOpenDialog = new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
        var iidFileOpenDialog = new Guid("d57c7288-d4ad-4768-be02-9d969532d960");
        var iidShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");

        var dialogPtr = IntPtr.Zero;
        try
        {
            var hr = NativeMethods.CoCreateInstance(
                in clsidFileOpenDialog,
                IntPtr.Zero,
                CLSCTX_INPROC_SERVER,
                in iidFileOpenDialog,
                out dialogPtr
            );
            if (hr < 0 || dialogPtr == IntPtr.Zero)
            {
                return null;
            }

            var vtable = Marshal.ReadIntPtr(dialogPtr);

            var getOptions = Marshal.GetDelegateForFunctionPointer<NativeMethods.GetOptionsDelegate>(
                Marshal.ReadIntPtr(vtable, 10 * IntPtr.Size)
            );
            var setOptions = Marshal.GetDelegateForFunctionPointer<NativeMethods.SetOptionsDelegate>(
                Marshal.ReadIntPtr(vtable, 9 * IntPtr.Size)
            );
            var setTitle = Marshal.GetDelegateForFunctionPointer<NativeMethods.SetTitleDelegate>(
                Marshal.ReadIntPtr(vtable, 17 * IntPtr.Size)
            );

            if (getOptions(dialogPtr, out var options) >= 0)
            {
                _ = setOptions(dialogPtr, options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
            }

            _ = setTitle(dialogPtr, "Select SPT Installation Folder");

            if (!string.IsNullOrWhiteSpace(initialDirectory))
            {
                var safeInitial = SecurityHelper.GetSafePath(initialDirectory);
                if (!string.IsNullOrWhiteSpace(safeInitial) && Directory.Exists(safeInitial))
                {
                    if (
                        NativeMethods.SHCreateItemFromParsingName(
                            safeInitial,
                            IntPtr.Zero,
                            in iidShellItem,
                            out var folderItemPtr
                        ) >= 0
                        && folderItemPtr != IntPtr.Zero
                    )
                    {
                        try
                        {
                            var setFolder = Marshal.GetDelegateForFunctionPointer<NativeMethods.SetFolderDelegate>(
                                Marshal.ReadIntPtr(vtable, 12 * IntPtr.Size)
                            );
                            _ = setFolder(dialogPtr, folderItemPtr);
                        }
                        finally
                        {
                            ReleaseComObject(folderItemPtr);
                        }
                    }
                }
            }

            var show = Marshal.GetDelegateForFunctionPointer<NativeMethods.ShowDelegate>(
                Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size)
            );
            var ownerHwnd = NativeMethods.GetForegroundWindow();
            var showHr = show(dialogPtr, ownerHwnd);
            if (showHr < 0)
            {
                return null;
            }

            var getResult = Marshal.GetDelegateForFunctionPointer<NativeMethods.GetResultDelegate>(
                Marshal.ReadIntPtr(vtable, 20 * IntPtr.Size)
            );
            if (getResult(dialogPtr, out var resultItemPtr) < 0 || resultItemPtr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var itemVtable = Marshal.ReadIntPtr(resultItemPtr);
                var getDisplayName = Marshal.GetDelegateForFunctionPointer<NativeMethods.GetDisplayNameDelegate>(
                    Marshal.ReadIntPtr(itemVtable, 5 * IntPtr.Size)
                );
                if (getDisplayName(resultItemPtr, SIGDN_FILESYSPATH, out var pszPath) >= 0 && pszPath != IntPtr.Zero)
                {
                    try
                    {
                        return Marshal.PtrToStringUni(pszPath);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(pszPath);
                    }
                }
            }
            finally
            {
                ReleaseComObject(resultItemPtr);
            }

            return null;
        }
        finally
        {
            if (dialogPtr != IntPtr.Zero)
            {
                ReleaseComObject(dialogPtr);
            }

            if (shouldUninit)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    private static void ReleaseComObject(IntPtr comPtr)
    {
        if (comPtr == IntPtr.Zero)
        {
            return;
        }

        var vtable = Marshal.ReadIntPtr(comPtr);
        var release = Marshal.GetDelegateForFunctionPointer<NativeMethods.ReleaseDelegate>(
            Marshal.ReadIntPtr(vtable, 2 * IntPtr.Size)
        );
        _ = release(comPtr);
    }

    private static class NativeMethods
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate uint ReleaseDelegate(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int ShowDelegate(IntPtr self, IntPtr hwndOwner);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int SetOptionsDelegate(IntPtr self, uint fos);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int GetOptionsDelegate(IntPtr self, out uint pfos);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int SetFolderDelegate(IntPtr self, IntPtr psi);

        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        internal delegate int SetTitleDelegate(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string pszTitle);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int GetResultDelegate(IntPtr self, out IntPtr ppsi);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int GetDisplayNameDelegate(IntPtr self, uint sigdnName, out IntPtr ppszName);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ole32.dll", ExactSpelling = true)]
        internal static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ole32.dll", ExactSpelling = true)]
        internal static extern void CoUninitialize();

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ole32.dll", ExactSpelling = true)]
        internal static extern int CoCreateInstance(
            in Guid rclsid,
            IntPtr pUnkOuter,
            uint dwClsContext,
            in Guid riid,
            out IntPtr ppv
        );

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            in Guid riid,
            out IntPtr ppv
        );

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("user32.dll", ExactSpelling = true)]
        internal static extern IntPtr GetForegroundWindow();
    }
}
