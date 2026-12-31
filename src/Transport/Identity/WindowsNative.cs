using Microsoft.Win32.SafeHandles;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace WaveLab.Mcp.Transport.Identity;

[SupportedOSPlatform("windows")]
internal static class WindowsNative
{
    // CreateFile adds SYNCHRONIZE and FILE_READ_ATTRIBUTES. No FILE_CREATE_PIPE_INSTANCE.
    private const uint PipeClientAccess = 0x00100083;
    private const uint Overlapped = 0x40000000;
    private const uint QueryToken = 8;
    private const string Kernel = "kernel32.dll";
    private const string Security = "advapi32.dll";

    internal static (string User, string Logon) CurrentIdentity()
    {
        if (!OpenProcessToken(GetCurrentProcess(), QueryToken, out SafeAccessTokenHandle token))
        {
            token.Dispose();
            throw Refusal();
        }
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
            return (identity.User?.Value ?? throw Refusal(), ReadSid(token, 28, group: true));
    }

    internal static bool IsKnownPeer(NamedPipeServerStream pipe, string user, string logon)
    {
        bool eligible = false;
        pipe.RunAsClient(() =>
        {
            using WindowsIdentity? identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
            if (identity is null)
                return;
            SafeAccessTokenHandle token = identity.AccessToken;
            string peerLogon = ReadSid(token, 28, group: true);
            string label = ReadSid(token, 25, group: false);
            int integrity = int.Parse(label.AsSpan(label.LastIndexOf('-') + 1), System.Globalization.CultureInfo.InvariantCulture);
            bool appContainer = ReadInformation(token, 29, static buffer => Marshal.ReadInt32(buffer)) != 0;
            bool restricted = IsTokenRestricted(token);
            if (!restricted && Marshal.GetLastPInvokeError() != 0)
                throw Refusal();
            eligible = LocalIdentityChannel.AllowsWindows(user, logon, identity.User?.Value, peerLogon, integrity, appContainer, restricted);
        });
        return eligible;
    }

    internal static NamedPipeServerStream OpenServer(string localName, string logon)
    {
        string sddl = $"D:P(D;;GA;;;NU)(A;;0x{PipeClientAccess:X8};;;{logon})S:(ML;;NRNW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out IntPtr descriptor, out _))
            throw Refusal();
        try
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            SafePipeHandle native = CreateNamedPipeW(localName, 3 | Overlapped | 0x80000, 8, 1, 128, 128, 0, ref attributes);
            if (native.IsInvalid)
            {
                native.Dispose();
                throw Refusal();
            }
            try
            {
                return new NamedPipeServerStream(PipeDirection.InOut, true, false, native);
            }
            catch
            {
                native.Dispose();
                throw;
            }
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    internal static async ValueTask<NamedPipeClientStream?> OpenClientAsync(string localName, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            const uint identificationQos = 0x00110000;
            SafePipeHandle native = CreateFileW(localName, PipeClientAccess, 0, IntPtr.Zero, 3, Overlapped | identificationQos, IntPtr.Zero);
            if (!native.IsInvalid)
            {
                try
                {
                    return new NamedPipeClientStream(PipeDirection.InOut, true, true, native);
                }
                catch
                {
                    native.Dispose();
                    throw;
                }
            }
            int error = Marshal.GetLastPInvokeError();
            native.Dispose();
            if (error == 2)
                return null;
            if (error == 5)
                throw Refusal();
            if (error != 231)
                throw new IOException("Local identity pipe is unavailable.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
        }
    }

    private static string ReadSid(SafeAccessTokenHandle token, int kind, bool group) =>
        ReadInformation(token, kind, buffer =>
        {
            if (group && Marshal.ReadInt32(buffer) != 1)
                throw Refusal();
            IntPtr sid = Marshal.ReadIntPtr(buffer, group ? IntPtr.Size : 0);
            return new SecurityIdentifier(sid).Value;
        });

    private static T ReadInformation<T>(SafeAccessTokenHandle token, int kind, Func<IntPtr, T> read)
    {
        _ = GetTokenInformation(token, kind, IntPtr.Zero, 0, out int size);
        if (size <= 0 || Marshal.GetLastPInvokeError() != 122)
            throw Refusal();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(token, kind, buffer, size, out _))
                throw Refusal();
            return read(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static UnauthorizedAccessException Refusal() => new("Windows local identity cannot be verified.");

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int Inherit;
    }

    [DllImport(Kernel)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

    [DllImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, IntPtr buffer, int length, out int needed);

    [DllImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsTokenRestricted(SafeAccessTokenHandle token);

    [DllImport(Security, CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, out IntPtr binary, out uint size);

    [DllImport(Kernel)]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint access, uint mode, uint instances,
        uint output, uint input, uint timeout, ref SecurityAttributes attributes);

    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafePipeHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
}
