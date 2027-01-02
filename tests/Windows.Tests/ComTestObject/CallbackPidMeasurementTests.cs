using System.Runtime.InteropServices;
using System.Security.Principal;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class CallbackPidMeasurementTests(ITestOutputHelper output)
{
    private static readonly Guid GitClass = new("00000323-0000-0000-C000-000000000046");
    private static readonly Guid GitInterface = new("00000146-0000-0000-C000-000000000046");

    [Fact]
    public async Task StaAdviseReachesRejectingMtaSink()
    {
        using var identity = WindowsIdentity.GetCurrent();
        output.WriteLine($"effective-admin={new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)}");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Guid clsid = Guid.NewGuid();
        using var child = ChildRoles.StartServer(clsid, ProbeMode.CallbackMeasurement);
        int expectedPid = child.Id;
        try
        {
            Assert.StartsWith("server-init=0x0000000", await child.StandardOutput.ReadLineAsync(deadline.Token));
            Assert.Equal("register=0x00000000", await child.StandardOutput.ReadLineAsync(deadline.Token));
            await InApartment(ApartmentState.MTA, () => Measure(clsid, expectedPid)).WaitAsync(deadline.Token);
            Assert.Equal("factory-entered", await child.StandardOutput.ReadLineAsync(deadline.Token));
            string? response = await child.StandardOutput.ReadLineAsync(deadline.Token);
            output.WriteLine($"server: {response}");
            Assert.Equal($"server-pid={expectedPid} qi=0x80004002", response);
        }
        finally
        {
            child.StandardInput.Close();
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await child.WaitForExitAsync(shutdown.Token); }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                if (!child.HasExited)
                    child.Kill();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }

    private void Measure(Guid clsid, int expectedPid)
    {
        using var sink = new CallbackSink();
        Marshal.ThrowExceptionForHR(CoCreateInstance(GitClass, 0, 1, GitInterface, out nint git));
        try
        {
            Marshal.ThrowExceptionForHR(Slot<Register>(git, 3)(git, sink.Pointer, CallbackSink.UnknownId, out uint cookie));
            try
            {
                InApartment(ApartmentState.STA, () => Advise(clsid, cookie)).GetAwaiter().GetResult();
            }
            finally
            {
                Marshal.ThrowExceptionForHR(Slot<Revoke>(git, 4)(git, cookie));
                foreach (var sample in sink.Samples)
                    output.WriteLine($"callback: status={sample.Status} pid={sample.Pid} apartment-hr={sample.ApartmentResult} type={sample.Apartment}");
            }
        }
        finally { Marshal.Release(git); }
        Assert.NotEmpty(sink.Samples);
        Assert.All(sink.Samples, sample => Assert.Equal((0, (nuint)expectedPid, 0, 1), sample));
    }

    private void Advise(Guid clsid, uint gitCookie)
    {
        Assert.Equal(0, CallbackSink.CoGetApartmentType(out int caller, out _));
        Assert.True(caller is 0 or 3);
        Marshal.ThrowExceptionForHR(CoCreateInstance(GitClass, 0, 1, GitInterface, out nint git));
        try
        {
            Marshal.ThrowExceptionForHR(Slot<Get>(git, 5)(git, gitCookie, CallbackSink.UnknownId, out nint sink));
            try { AdviseServer(clsid, sink, caller); }
            finally { Marshal.Release(sink); }
        }
        finally { Marshal.Release(git); }
    }

    private void AdviseServer(Guid clsid, nint sink, int caller)
    {
        Marshal.ThrowExceptionForHR(ComProbe.Create(clsid, out nint dispatch));
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dispatch, typeof(ICallbackContainer).GUID, out nint container));
            try
            {
                Marshal.ThrowExceptionForHR(Slot<Find>(container, 4)(container, CallbackPoint.SinkId, out nint point));
                try
                {
                    int result = Slot<Subscribe>(point, 5)(point, sink, out uint cookie);
                    output.WriteLine($"caller-apartment={caller} advise=0x{result:X8} cookie={cookie}");
                    Assert.Equal(CallbackPoint.CannotConnect, result);
                    Assert.Equal(0u, cookie);
                }
                finally { Marshal.Release(point); }
            }
            finally { Marshal.Release(container); }
        }
        finally { Marshal.Release(dispatch); }
    }

    private static Task InApartment(ApartmentState apartment, Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Marshal.ThrowExceptionForHR(ComProbe.Initialize(apartment == ApartmentState.STA ? 2u : 0u));
                try { action(); }
                finally { ComProbe.Uninitialize(); }
                completion.SetResult();
            }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(apartment);
        thread.Start();
        return completion.Task;
    }

    private static T Slot<T>(nint self, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Register(nint self, nint value, in Guid iid, out uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Revoke(nint self, uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Get(nint self, uint cookie, in Guid iid, out nint value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Find(nint self, in Guid iid, out nint point);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Subscribe(nint self, nint sink, out uint cookie);

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
}
