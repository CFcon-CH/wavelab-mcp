using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.Session.Ownership.Windows;

internal static class WindowsNative
{
    internal const int FileNotFound = 2;
    internal const int NoMoreFiles = 18;
    internal const int SharingViolation = 32;
    internal const uint WriteThrough = 8;
    internal const uint InvalidAttributes = uint.MaxValue;
    internal const uint SnapshotProcesses = 2;
    private const string Library = "kernel32.dll";

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool MoveFileFunction(string source, string target, uint flags);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    internal delegate uint AttributesFunction(string path);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    internal delegate nint SnapshotFunction(uint flags, uint processId);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal delegate bool ProcessFunction(SafeFileHandle snapshot, [In, Out] byte[] entry);

    internal static readonly MoveFileFunction MoveFile = HostPlatforms.Function<MoveFileFunction>(Library, "MoveFileExW");
    internal static readonly AttributesFunction GetFileAttributes = HostPlatforms.Function<AttributesFunction>(Library, "GetFileAttributesW");
    internal static readonly SnapshotFunction CreateSnapshot = HostPlatforms.Function<SnapshotFunction>(Library, "CreateToolhelp32Snapshot");
    internal static readonly ProcessFunction FirstProcess = HostPlatforms.Function<ProcessFunction>(Library, "Process32FirstW");
    internal static readonly ProcessFunction NextProcess = HostPlatforms.Function<ProcessFunction>(Library, "Process32NextW");
}
