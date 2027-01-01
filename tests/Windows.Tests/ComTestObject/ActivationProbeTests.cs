using System.Diagnostics;
using Microsoft.Win32;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Tests.ComHost;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class ActivationProbeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    [Fact]
    public Task StaActivatesAnUnregisteredLocalServerAndDetectsItsDeath() => WithServerAsync(ProbeMode.Normal,
        async (server, clsid) =>
        {
            using var host = new StaComHost(() => Open(clsid), new ManualTimeProvider(), Deadline);
            Assert.Equal(PlatformErrors.Success, (await host.ActivateAsync().WaitAsync(Watchdog)).Result);
            Assert.Equal("factory-entered", await ReadAsync(server));
            Assert.True((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
            Assert.Equal("server-ping", await ReadAsync(server));

            await EndAsync(server);
            var disconnected = await host.CheckReadyAsync().WaitAsync(Watchdog);
            string evidence = ChildRoles.HResult("disconnect", disconnected.Result);
            output.WriteLine(evidence);
            Assert.True(unchecked((uint)disconnected.Result) is 0x80010108 or 0x80010007 or 0x80010012 or 0x800706ba or 0x800706be or 0x800706bf, evidence);
            Assert.Equal(ErrorCode.OutcomeUnknown, disconnected.Error);
            await host.Completion.WaitAsync(Watchdog);
        });

    [Theory]
    [InlineData(ProbeMode.Denied, PlatformErrors.AccessDenied, ErrorCode.AccessDenied)]
    [InlineData(ProbeMode.Unknown, ProbeSession.Unclassified, ErrorCode.OutcomeUnknown)]
    public Task FactoryFailurePreservesHResultWithoutRetry(ProbeMode mode, int hr, ErrorCode expected) => WithServerAsync(mode,
        async (server, clsid) =>
        {
            using var host = new StaComHost(() => Open(clsid), new ManualTimeProvider(), Deadline);
            var result = await host.ActivateAsync().WaitAsync(Watchdog);
            Assert.Equal("factory-entered", await ReadAsync(server));
            Assert.Equal(hr, result.Result);
            Assert.Equal(expected, result.Error);
            ErrorCode refused = expected == ErrorCode.OutcomeUnknown ? ErrorCode.OutcomeUnknown : ErrorCode.NotDispatched;
            Assert.Equal(refused, (await host.ActivateAsync().WaitAsync(Watchdog)).Error);
            host.Dispose();
            await host.Completion.WaitAsync(Watchdog);
        });

    [Fact]
    public Task BlockedFactoryRemainsTheOnlyActivationAfterExpiry() => WithServerAsync(ProbeMode.Blocked,
        async (server, clsid) =>
        {
            var clock = new ManualTimeProvider();
            int attempts = 0;
            using var host = new StaComHost(() =>
            {
                Interlocked.Increment(ref attempts);
                return Open(clsid);
            }, clock, Deadline);
            var pending = host.ActivateAsync();
            Assert.Equal("factory-entered", await ReadAsync(server));

            clock.Advance(Deadline);
            Assert.Equal(ErrorCode.OutcomeUnknown, (await pending.WaitAsync(Watchdog)).Error);
            Assert.False((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
            Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
            Assert.False(host.Completion.IsCompleted);
            Assert.Equal(1, Volatile.Read(ref attempts));

            await EndAsync(server);
            await host.Completion.WaitAsync(Watchdog);
            Assert.False((await host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
            Assert.Equal(1, attempts);
        });

    private IComSession Open(Guid clsid) => ProbeSession.Open(clsid, text => output.WriteLine(text));

    private async Task WithServerAsync(ProbeMode mode, Func<Process, Guid, Task> test)
    {
        Guid clsid = Guid.NewGuid();
        AssertUnregistered(clsid);
        using var server = ChildRoles.StartServer(clsid, mode);
        try
        {
            string init = await ReadAsync(server);
            Assert.True(init is "server-init=0x00000000" or "server-init=0x00000001", init);
            Assert.Equal("register=0x00000000", await ReadAsync(server));
            AssertUnregistered(clsid);
            await test(server, clsid);
        }
        finally
        {
            if (!server.HasExited)
                await EndAsync(server);
        }
    }

    private static async Task EndAsync(Process server)
    {
        // This handle is owned by the fixture; no process lookup or tree termination.
        server.Kill();
        await server.WaitForExitAsync().WaitAsync(Watchdog);
    }

    private async Task<string> ReadAsync(Process server)
    {
        string line = await server.StandardOutput.ReadLineAsync().WaitAsync(Watchdog) ?? "server-eof";
        output.WriteLine(line);
        return line;
    }

    private static void AssertUnregistered(Guid clsid)
    {
        string path = $@"Software\Classes\CLSID\{clsid:B}";
        using var user = Registry.CurrentUser.OpenSubKey(path);
        using var machine = Registry.LocalMachine.OpenSubKey(path);
        Assert.Null(user);
        Assert.Null(machine);
    }
}
