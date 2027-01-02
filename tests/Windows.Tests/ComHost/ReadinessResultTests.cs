using System.Runtime.InteropServices;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComHost;

public sealed class ReadinessResultTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(PlatformErrors.CallRejected)]
    [InlineData(PlatformErrors.RetryLater)]
    public async Task BusyIsNotReadyAndTheSameHostCanObserveReady(int busy)
    {
        var session = new NativeReplySession(busy, PlatformErrors.Success);
        using var host = new StaComHost(() => session, new ManualTimeProvider(), Watchdog);
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        var first = await host.CheckReadyAsync().WaitAsync(Watchdog);
        Assert.Null(first.Error);
        Assert.False(first.Value);
        Assert.Equal(1, session.Calls);
        Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        Assert.Equal(2, session.Calls);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
    }

    private sealed class NativeReplySession(params int[] results) : IComSession
    {
        public int Calls { get; private set; }

        public unsafe bool CheckReady()
        {
            // Drive the actual IDispatch::Invoke call site with an ABI-shaped fixture.
            // This supplies a raw HRESULT; it does not simulate a server-side message filter.
            nint* table = stackalloc nint[7];
            table[6] = (nint)(delegate* unmanaged<nint, int, nint, uint, ushort, nint, nint, nint, nint, int>)&Invoke;
            nint* dispatch = stackalloc nint[2] { (nint)table, results[Calls++] };
            return DispatchNative.IsReady((nint)dispatch);
        }

        [UnmanagedCallersOnly]
        private static unsafe int Invoke(nint self, int member, nint iid, uint locale, ushort flags,
            nint args, nint result, nint exception, nint errorIndex)
        {
            int hr = (int)((nint*)self)[1];
            if (hr == PlatformErrors.Success)
            {
                *(ushort*)result = 11; // VT_BOOL
                *(short*)(result + 8) = -1;
            }
            return hr;
        }

        public void Dispose() { }
    }
}
