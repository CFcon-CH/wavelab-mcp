using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class CallbackPidMeasurementTests(ITestOutputHelper output)
{
    [Fact]
    public async Task RecordCallerPidInEachApartment()
    {
        using var identity = WindowsIdentity.GetCurrent();
        bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        output.WriteLine($"os={Environment.OSVersion.Version} x64={Environment.Is64BitProcess} effective-admin={admin}");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        using var pins = new ThreadPins();
        await using var bystander = new SilentChild();
        bool low = false;
        int high = 0;
        for (int i = 0; i < 9 && (!low || high < 2); i++)
        {
            Guid clsid = Guid.NewGuid();
            var child = ChildRoles.StartServer(clsid, ProbeMode.CallbackMeasurement);
            int pid = child.Id;
            bool isHigh = pid > ushort.MaxValue;
            output.WriteLine($"child-pid={pid} attempt={i}");
            try
            {
                if (isHigh ? high >= 2 : low)
                    continue;
                Assert.StartsWith("server-init=0x0000000", await child.StandardOutput.ReadLineAsync(deadline.Token));
                Assert.Equal("register=0x00000000", await child.StandardOutput.ReadLineAsync(deadline.Token));
                if (isHigh && bystander.Process is null)
                {
                    bystander.Process = child;
                    output.WriteLine($"silent-high-pid={pid} (registered, never activated)");
                    continue;
                }
                foreach (var apartment in new[] { ApartmentState.MTA, ApartmentState.STA })
                {
                    var samples = new ConcurrentQueue<string>();
                    try
                    {
                        await RunOnApartmentAsync(apartment, clsid, samples).WaitAsync(deadline.Token);
                    }
                    finally
                    {
                        foreach (string sample in samples)
                            output.WriteLine($"target-pid={pid} requested-apartment={apartment} {sample}");
                    }
                    string[] acknowledgements = ["factory-entered", $"server-pid={pid} advise=1 qi=0x00000000",
                        $"server-pid={pid} unadvise=1", $"server-pid={pid} advise=2 qi=0x00000000",
                        $"server-pid={pid} on-changed=0x00000000", $"server-pid={pid} unadvise=2"];
                    foreach (string expected in acknowledgements)
                    {
                        string? actual = await child.StandardOutput.ReadLineAsync(deadline.Token);
                        output.WriteLine($"requested-apartment={apartment} child: {actual}");
                        Assert.Equal(expected, actual);
                    }
                    Assert.Contains(samples, line => line.StartsWith("phase=method event=OnChanged(11) ", StringComparison.Ordinal));
                    Assert.DoesNotContain(samples, line => line.StartsWith("phase=advise event=OnChanged", StringComparison.Ordinal));
                    output.WriteLine($"target-pid={pid} requested-apartment={apartment} " +
                        $"matching-callbacks={samples.Count(line => line.Contains($"rpc-status=0 client-pid={pid} ", StringComparison.Ordinal))}");
                    if (bystander.Process is { } silent)
                    {
                        Assert.False(silent.HasExited);
                        Assert.DoesNotContain(samples, line => line.Contains($"client-pid={silent.Id} ", StringComparison.Ordinal));
                    }
                }
                if (isHigh)
                    high++;
                else
                    low = true;
            }
            finally
            {
                if (child != bystander.Process)
                    await StopAsync(child);
            }
            if (low && high == 0 && bystander.Process is null && pins.Count == 0)
            {
                pins.Prime(deadline.Token);
                output.WriteLine($"own-threads={pins.Count} max-tid={pins.MaxThreadId} wait={pins.WaitStatus} win32-error={pins.Error}");
            }
        }
        Assert.True(low && high == 2, "Inconclusive: the fixture needs one low and two high responding PIDs, plus a silent high PID.");
    }

    private static async ValueTask StopAsync(Process child)
    {
        using (child)
        {
            child.StandardInput.Close();
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { await child.WaitForExitAsync(shutdown.Token); }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                if (!child.HasExited)
                    child.Kill();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }

    private sealed class SilentChild : IAsyncDisposable
    {
        public Process? Process { get; set; }
        public ValueTask DisposeAsync() => Process is { } child ? StopAsync(child) : ValueTask.CompletedTask;
    }

    private static Task RunOnApartmentAsync(ApartmentState apartment, Guid clsid, ConcurrentQueue<string> samples)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Marshal.ThrowExceptionForHR(ComProbe.Initialize(apartment == ApartmentState.STA ? 2u : 0u));
                try { Measure(clsid, samples); }
                finally { ComProbe.Uninitialize(); }
                result.SetResult();
            }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(apartment);
        thread.Start();
        return result.Task;
    }

    private static void Measure(Guid clsid, ConcurrentQueue<string> samples)
    {
        CallbackSink.Record(samples, "baseline", "outside-rpc");
        Marshal.ThrowExceptionForHR(ComProbe.Create(clsid, out nint dispatch));
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dispatch, typeof(ICallbackContainer).GUID, out nint container));
            try
            {
                Marshal.ThrowExceptionForHR(CallbackAbi.Method<Find>(container, 4)(container, CallbackPoint.SinkId, out nint point));
                try
                {
                    Subscribe(point, "advise", samples);
                    Subscribe(point, "method", samples);
                }
                finally { Marshal.Release(point); }
            }
            finally { Marshal.Release(container); }
        }
        finally { Marshal.Release(dispatch); }
    }

    private static void Subscribe(nint point, string phase, ConcurrentQueue<string> samples)
    {
        using var sink = new CallbackSink(phase, samples);
        var unadvise = CallbackAbi.Method<Unadvise>(point, 6);
        int advise = CallbackAbi.Method<Advise>(point, 5)(point, sink.Pointer, out uint cookie);
        CallbackSink.Record(samples, phase, $"Advise-return(0x{advise:X8},cookie={cookie})");
        Marshal.ThrowExceptionForHR(advise);
        int unsubscribe = unadvise(point, cookie);
        CallbackSink.Record(samples, phase, $"Unadvise-return(0x{unsubscribe:X8})");
        Marshal.ThrowExceptionForHR(unsubscribe);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Find(nint self, in Guid iid, out nint point);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Advise(nint self, nint sink, out uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Unadvise(nint self, uint cookie);

    private sealed class ThreadPins : IDisposable
    {
        private const int Limit = 16_384;
        private static readonly ThreadStartCall ExitImmediately = static _ => 0;
        private readonly List<SafeWaitHandle> handles = new(Limit);
        public int Count => handles.Count;
        public uint MaxThreadId { get; private set; }
        public uint WaitStatus { get; private set; }
        public int Error { get; private set; }

        public void Prime(CancellationToken token)
        {
            var watch = Stopwatch.StartNew();
            while (Count < Limit && watch.Elapsed < TimeSpan.FromSeconds(25) && MaxThreadId <= ushort.MaxValue)
            {
                token.ThrowIfCancellationRequested();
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

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint ThreadStartCall(nint state);
        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern SafeWaitHandle CreateThread(nint attributes, nuint stackSize, ThreadStartCall start,
            nint state, uint flags, out uint threadId);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
    }
}
