using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PlayMap.Engine.Tests.Export;

/// <summary>A file as long as asked for that takes no room: NTFS writes every byte of one that nobody marked as sparse.</summary>
internal static class SparseFile
{
    private const uint FsctlSetSparse = 0x000900C4;

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint inBuffer, int inSize, nint outBuffer, int outSize, out int returned, nint overlapped);

    public static void Make(string path, long length)
    {
        using var file = new FileStream(path, FileMode.CreateNew);
        if (OperatingSystem.IsWindows())
        {
            Assert.True(DeviceIoControl(file.SafeFileHandle, FsctlSetSparse, 0, 0, 0, 0, out _, 0),
                "FSCTL_SET_SPARSE was refused: " + new Win32Exception(Marshal.GetLastPInvokeError()).Message);
        }
        file.SetLength(length);
    }
}
