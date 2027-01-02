using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Windows.ComHost;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class HighPidMeasurementTests(ITestOutputHelper output)
{
    private const int ThreadLimit = 16_384;
    private const int ChildLimit = 8;
    private static readonly Guid DispatchId = new(ComProbe.DispatchId);
    private static readonly Guid RpcOptionsId = new("00000144-0000-0000-C000-000000000046");
    private static readonly Guid OleWindowId = new("00000114-0000-0000-C000-000000000046");
    private static readonly ThreadStartCall ExitImmediately = static _ => 0;

    [Fact]
    public async Task RecordTheRawIpidOfTheChildThatAnswers()
    {
        using var identity = WindowsIdentity.GetCurrent();
        bool administrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        output.WriteLine($"os={Environment.OSVersion.Version} x64={Environment.Is64BitProcess} effective-admin={administrator}");

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        using var pins = new ThreadPins();
        var seedClsid = Guid.NewGuid();
        bool seedIsHigh = await SampleChildAsync(seedClsid, ChildRoles.StartServer(seedClsid, ProbeMode.Normal), true, deadline.Token);
        if (!seedIsHigh)
            pins.Prime();
        output.WriteLine($"own-threads={pins.Count} max-tid={pins.MaxThreadId} wait-status=0x{pins.WaitStatus:X8} win32-error={pins.Error}");

        int highSamples = seedIsHigh ? 1 : 0;
        for (int attempt = 0; attempt < ChildLimit && highSamples < 2; attempt++)
        {
            deadline.Token.ThrowIfCancellationRequested();
            Guid clsid = Guid.NewGuid();
            if (await SampleChildAsync(clsid, ChildRoles.StartServer(clsid, ProbeMode.Normal), false, deadline.Token))
                highSamples++;
        }

        output.WriteLine($"high-server-samples={highSamples}");
        Assert.True(highSamples >= 2, "Inconclusive: the bounded fixture did not obtain two high-PID COM samples.");
    }

    private async Task<bool> SampleChildAsync(Guid clsid, Process server, bool seed, CancellationToken token)
    {
        using (server)
        {
            try
            {
                int pid = server.Id;
                output.WriteLine($"child-pid={pid} seed={seed}");
                if (!seed && pid <= ushort.MaxValue)
                    return false;

                Assert.StartsWith("server-init=0x0000000", await server.StandardOutput.ReadLineAsync(token));
                Assert.Equal("register=0x00000000", await server.StandardOutput.ReadLineAsync(token));
                Snapshot before = default;
                Snapshot after = default;
                using var host = new StaComHost(() =>
                {
                    nint proxy = DispatchNative.Activate(clsid);
                    try
                    {
                        before = ReadSnapshot(proxy);
                        bool ready = DispatchNative.IsReady(proxy);
                        after = ReadSnapshot(proxy);
                        return new CompletedProbe(ready);
                    }
                    finally
                    {
                        Marshal.Release(proxy);
                    }
                }, TimeProvider.System, TimeSpan.FromSeconds(10));
                Assert.True((await host.ActivateAsync().WaitAsync(token)).Value);
                Assert.Equal("factory-entered", await server.StandardOutput.ReadLineAsync(token));
                Assert.Equal($"ready-called={pid}", await server.StandardOutput.ReadLineAsync(token));
                Assert.True((await host.CheckReadyAsync().WaitAsync(token)).Value);
                host.Dispose();
                await host.Completion.WaitAsync(token);

                output.WriteLine($"pid={pid} low16=0x{pid & 0xFFFF:X4} started-utc={server.StartTime.ToUniversalTime():O} child-ack=true");
                WriteSnapshot("before", before);
                WriteSnapshot("after", after);
                Assert.Equal(before.Ipid, after.Ipid);
                return pid > ushort.MaxValue;
            }
            finally
            {
                server.StandardInput.Close();
                if (!await ExitWithinAsync(server, TimeSpan.FromSeconds(2)))
                {
                    if (!server.HasExited)
                        server.Kill();
                    await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
        }
    }

    private static async Task<bool> ExitWithinAsync(Process child, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        try
        {
            await child.WaitForExitAsync(deadline.Token);
            return true;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return child.HasExited;
        }
    }

    private void WriteSnapshot(string label, Snapshot value) => output.WriteLine(
        $"{label}: ipid={value.Ipid:D} bytes={value.Bytes} data2=0x{value.Data2:X4} " +
        $"oxid=0x{value.Oxid:X16} resolver-entries={value.ResolverEntries} " +
        $"rpc-options-hr=0x{value.LocalityHr:X8} locality={value.Locality} iolewindow-qi=0x{value.OleWindowHr:X8}");

    private static Snapshot ReadSnapshot(nint proxy)
    {
        Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(0, 1, out var stream));
        try
        {
            Marshal.ThrowExceptionForHR(CoMarshalInterface(stream, DispatchId, proxy, 0, 0, 0));
            try
            {
                var bytes = new byte[68];
                stream.Seek(0, 0, 0);
                nint count = Marshal.AllocCoTaskMem(sizeof(int));
                try
                {
                    stream.Read(bytes, bytes.Length, count);
                    Assert.Equal(bytes.Length, Marshal.ReadInt32(count));
                }
                finally
                {
                    Marshal.FreeCoTaskMem(count);
                }
                Assert.Equal(0x574F454Du, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
                Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
                Assert.Equal(DispatchId, new Guid(bytes.AsSpan(8, 16)));
                var ipid = bytes.AsSpan(48, 16);
                int localityHr = QueryLocality(proxy, out nuint locality);
                int oleWindowHr = Marshal.QueryInterface(proxy, OleWindowId, out nint oleWindow);
                if (oleWindow != 0)
                    Marshal.Release(oleWindow);
                return new(new Guid(ipid), Convert.ToHexString(ipid), BinaryPrimitives.ReadUInt16LittleEndian(ipid[4..]),
                    BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(32)), BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(64)),
                    localityHr, locality, oleWindowHr);
            }
            finally
            {
                stream.Seek(0, 0, 0);
                Marshal.ThrowExceptionForHR(CoReleaseMarshalData(stream));
            }
        }
        finally
        {
            Marshal.ReleaseComObject(stream);
        }
    }

    private static int QueryLocality(nint proxy, out nuint locality)
    {
        locality = 0;
        int hr = Marshal.QueryInterface(proxy, RpcOptionsId, out nint options);
        if (hr != 0)
            return hr;
        try
        {
            nint vtable = Marshal.ReadIntPtr(options);
            var query = Marshal.GetDelegateForFunctionPointer<QueryCall>(Marshal.ReadIntPtr(vtable, 4 * IntPtr.Size));
            return query(options, proxy, 2, out locality); // COMBND_SERVER_LOCALITY
        }
        finally
        {
            Marshal.Release(options);
        }
    }

    private readonly record struct Snapshot(Guid Ipid, string Bytes, ushort Data2, ulong Oxid,
        ushort ResolverEntries, int LocalityHr, nuint Locality, int OleWindowHr);

    private sealed class CompletedProbe(bool ready) : IComSession
    {
        public bool CheckReady() => ready;
        public void Dispose() { }
    }

    // A fresh hosted VM can have few live IDs. Retain only handles to our own already
    // exited threads, one active at a time; do not assume Windows allocation order.
    private sealed class ThreadPins : IDisposable
    {
        private readonly List<SafeWaitHandle> handles = new(ThreadLimit);
        public int Count => handles.Count;
        public uint MaxThreadId { get; private set; }
        public uint WaitStatus { get; private set; }
        public int Error { get; private set; }

        public void Prime()
        {
            var watch = Stopwatch.StartNew();
            while (Count < ThreadLimit && watch.Elapsed < TimeSpan.FromSeconds(25) && MaxThreadId <= ushort.MaxValue)
            {
                var handle = CreateThread(0, 0, ExitImmediately, 0, 0, out uint tid);
                if (handle.IsInvalid)
                {
                    Error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    break;
                }
                handles.Add(handle);
                WaitStatus = WaitForSingleObject(handle, 1000);
                if (WaitStatus != 0)
                    break;
                MaxThreadId = Math.Max(MaxThreadId, tid);
            }
        }

        public void Dispose()
        {
            foreach (var handle in handles)
                handle.Dispose();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int QueryCall(nint self, nint proxy, uint property, out nuint value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint ThreadStartCall(nint state);

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateStreamOnHGlobal(nint memory, int deleteOnRelease, [MarshalAs(UnmanagedType.Interface)] out IStream stream);
    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoMarshalInterface(IStream stream, in Guid iid, nint proxy, uint context, nint reserved, uint flags);
    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoReleaseMarshalData(IStream stream);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeWaitHandle CreateThread(nint attributes, nuint stackSize, ThreadStartCall start, nint state, uint flags, out uint threadId);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
}
