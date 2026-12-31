using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WaveLab.Mcp.Session.Ownership.MacOS;

internal static class MacNative
{
    internal const int NoEntry = 2;
    internal const int NoSuchProcess = 3;
    internal const int LockExclusiveNow = 2 | 4;
    internal const int FullSync = 51;
    internal const uint RenameExclusive = 4;
    internal const uint CallerSession = uint.MaxValue;
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private const string SecurityFramework = "/System/Library/Frameworks/Security.framework/Security";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, SetLastError = true)]
    internal delegate int FileFunction(SafeFileHandle file, int command);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, SetLastError = true)]
    internal delegate int RenameFunction([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string target, uint flags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, SetLastError = true)]
    internal delegate nint ReadLinkFunction([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] buffer, nint size);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, SetLastError = true)]
    internal delegate int SignalFunction(int processId, int signal);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int SessionFunction(uint session, out uint sessionId, out uint attributes);

    internal static readonly FileFunction Lock = HostPlatforms.Function<FileFunction>(SystemLibrary, "flock");

    /// <summary>F_FULLFSYNC ignores the variable argument of fcntl, so the fixed two are enough.</summary>
    internal static readonly FileFunction Control = HostPlatforms.Function<FileFunction>(SystemLibrary, "fcntl");
    internal static readonly RenameFunction Rename = HostPlatforms.Function<RenameFunction>(SystemLibrary, "renamex_np");

    /// <summary>Unlike access or stat it looks at the name itself, not at the target of a link.</summary>
    internal static readonly ReadLinkFunction ReadLink = HostPlatforms.Function<ReadLinkFunction>(SystemLibrary, "readlink");
    internal static readonly SignalFunction Signal = HostPlatforms.Function<SignalFunction>(SystemLibrary, "kill");
    internal static readonly SessionFunction SessionGetInfo = HostPlatforms.Function<SessionFunction>(SecurityFramework, "SessionGetInfo");
}
