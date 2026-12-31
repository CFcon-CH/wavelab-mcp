using Microsoft.Win32.SafeHandles;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;

namespace WaveLab.Mcp.Transport.Identity;

[SupportedOSPlatform("windows")]
internal static class WindowsNative
{
    // CreateFile adds SYNCHRONIZE and FILE_READ_ATTRIBUTES. No FILE_CREATE_PIPE_INSTANCE.
    private const uint PipeClientAccess = 0x00100083;
    private const uint Overlapped = 0x40000000;
    // Keep the system modules loaded for the lifetime of these delegates.
    private static class Exports
    {
        private static readonly IntPtr Kernel = LoadSystemLibrary("kernel32.dll");
        private static readonly IntPtr Security = LoadSystemLibrary("advapi32.dll");
        internal static readonly GetTokenInformationCall GetTokenInformation = Bind<GetTokenInformationCall>(Security, "GetTokenInformation");
        internal static readonly IsTokenRestrictedCall IsTokenRestricted = Bind<IsTokenRestrictedCall>(Security, "IsTokenRestricted");
        internal static readonly ConvertStringSecurityDescriptorToSecurityDescriptorWCall ConvertSecurityDescriptor =
            Bind<ConvertStringSecurityDescriptorToSecurityDescriptorWCall>(Security, "ConvertStringSecurityDescriptorToSecurityDescriptorW");
        internal static readonly LocalFreeCall LocalFree = Bind<LocalFreeCall>(Kernel, "LocalFree");
        internal static readonly CreateNamedPipeWCall CreateNamedPipe = Bind<CreateNamedPipeWCall>(Kernel, "CreateNamedPipeW");
        internal static readonly DisconnectNamedPipeCall DisconnectNamedPipe = Bind<DisconnectNamedPipeCall>(Kernel, "DisconnectNamedPipe");
        internal static readonly CreateFileWCall CreateFile = Bind<CreateFileWCall>(Kernel, "CreateFileW");

        private static IntPtr LoadSystemLibrary(string name) =>
            NativeLibrary.Load(name, typeof(WindowsNative).Assembly, DllImportSearchPath.System32);

        private static T Bind<T>(IntPtr library, string name) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
    }

    internal static (string User, string Logon) CurrentIdentity()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return (SidValue(identity.User), ReadSid(identity.AccessToken, 28, group: true));
    }

    internal static bool IsKnownPeer(NamedPipeServerStream pipe, string user, string logon) => ReadPeer(() =>
    {
        bool eligible = false;
        pipe.RunAsClient(() =>
        {
            using WindowsIdentity? identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
            Require(identity is not null);
            SafeAccessTokenHandle token = identity.AccessToken;
            string peerLogon = ReadSid(token, 28, group: true);
            string label = ReadSid(token, 25, group: false);
            int integrity = int.Parse(label.AsSpan(label.LastIndexOf('-') + 1), System.Globalization.CultureInfo.InvariantCulture);
            bool appContainer = ReadInformation(token, 29, static buffer => Marshal.ReadInt32(buffer)) != 0;
            bool restricted = Exports.IsTokenRestricted(token);
            Require(IsRestrictionKnown(restricted, Marshal.GetLastPInvokeError()));
            eligible = LocalIdentityChannel.AllowsWindows(user, logon, SidValue(identity.User), peerLogon, integrity, appContainer, restricted);
        });
        return eligible;
    });

    private static bool ReadPeer(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (SecurityException)
        {
            // A token the OS will not open proves no identity, on either pipe.
            return false;
        }
    }

    internal static void ResetPendingPipe(NamedPipeServerStream pipe)
    {
        // A failed wait does not set the stream's managed state to Connected.
        // Keep the first-instance handle and reset its native state instead.
        bool disconnected = Exports.DisconnectNamedPipe(pipe.SafePipeHandle);
        RequirePendingReset(disconnected, Marshal.GetLastPInvokeError());
    }

    private static void RequirePendingReset(bool disconnected, int error)
    {
        const int pipeNotConnected = 233;
        if (!disconnected && error != pipeNotConnected)
            throw new IOException("Local identity pipe could not be reset.");
    }

    internal static NamedPipeServerStream OpenServer(string localName, string logon)
    {
        string sddl = $"D:P(D;;GA;;;NU)(A;;0x{PipeClientAccess:X8};;;{logon})S:(ML;;NRNW;;;ME)";
        Require(Exports.ConvertSecurityDescriptor(sddl, 1, out IntPtr descriptor, out _));
        try
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            SafePipeHandle native = Exports.CreateNamedPipe(localName, 3 | Overlapped | 0x80000, 8, 1, 128, 128, 0, ref attributes);
            return TransferPipeHandle(native, static handle =>
            {
                Require(!handle.IsInvalid);
                return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle);
            });
        }
        finally
        {
            _ = Exports.LocalFree(descriptor);
        }
    }

    internal static async ValueTask<NamedPipeClientStream?> OpenClientAsync(string localName, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            const uint identificationQos = 0x00110000;
            SafePipeHandle native = Exports.CreateFile(localName, PipeClientAccess, 0, IntPtr.Zero, 3, Overlapped | identificationQos, IntPtr.Zero);
            int error = Marshal.GetLastPInvokeError();
            if (!native.IsInvalid)
                return TransferPipeHandle(native, static handle => new NamedPipeClientStream(PipeDirection.InOut, true, true, handle));
            native.Dispose();
            if (!ShouldRetryOpen(error))
                return null;
            await Task.Delay(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
        }
    }

    private static bool IsRestrictionKnown(bool restricted, int error) => restricted || error == 0;

    private static bool ShouldRetryOpen(int error)
    {
        if (error == 2)
            return false;
        if (error == 5)
            throw Refusal();
        if (error != 231)
            throw new IOException("Local identity pipe is unavailable.");
        return true;
    }

    private static T TransferPipeHandle<T>(SafePipeHandle handle, Func<SafePipeHandle, T> wrap)
    {
        try
        {
            return wrap(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static string ReadSid(SafeAccessTokenHandle token, int kind, bool group) =>
        ReadInformation(token, kind, buffer =>
        {
            if (group)
                Require(Marshal.ReadInt32(buffer) == 1);
            IntPtr sid = Marshal.ReadIntPtr(buffer, group ? IntPtr.Size : 0);
            return new SecurityIdentifier(sid).Value;
        });

    private static T ReadInformation<T>(SafeAccessTokenHandle token, int kind, Func<IntPtr, T> read)
    {
        _ = Exports.GetTokenInformation(token, kind, IntPtr.Zero, 0, out int size);
        Require(Marshal.GetLastPInvokeError() == 122);
        Require(size > 0);
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            Require(Exports.GetTokenInformation(token, kind, buffer, size, out _));
            return read(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string SidValue(SecurityIdentifier? sid)
    {
        Require(sid is not null);
        return sid.Value;
    }

    internal static void Require([DoesNotReturnIf(false)] bool found)
    {
        if (!found)
            throw Refusal();
    }

    private static UnauthorizedAccessException Refusal() => new("Windows local identity cannot be verified.");

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int Inherit;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool GetTokenInformationCall(SafeAccessTokenHandle token, int kind, IntPtr buffer, int length, out int needed);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool IsTokenRestrictedCall(SafeAccessTokenHandle token);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool ConvertStringSecurityDescriptorToSecurityDescriptorWCall(string text, uint revision, out IntPtr binary, out uint size);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr LocalFreeCall(IntPtr memory);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private delegate SafePipeHandle CreateNamedPipeWCall(string name, uint access, uint mode, uint instances,
        uint output, uint input, uint timeout, ref SecurityAttributes attributes);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool DisconnectNamedPipeCall(SafePipeHandle pipe);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private delegate SafePipeHandle CreateFileWCall(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
}
