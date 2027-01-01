using System.Runtime.InteropServices;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class ProxyProcessTests
{
    [Fact]
    public async Task MarshaledDispatchIdentifiesTheChildThatAnswers()
    {
        Guid clsid = Guid.NewGuid();
        using var server = ChildRoles.StartServer(clsid, ProbeMode.Normal);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        try
        {
            Assert.StartsWith("server-init=0x0000000", await server.StandardOutput.ReadLineAsync().WaitAsync(token));
            Assert.Equal("register=0x00000000", await server.StandardOutput.ReadLineAsync().WaitAsync(token));
            int? before = null;
            int? after = null;
            using var host = new StaComHost(() =>
            {
                nint proxy = DispatchNative.Activate(clsid);
                try
                {
                    before = DispatchNative.ProxyPid(proxy);
                    bool ready = DispatchNative.IsReady(proxy);
                    after = DispatchNative.ProxyPid(proxy);
                    return new CompletedProbe(ready);
                }
                finally
                {
                    Marshal.Release(proxy);
                }
            }, TimeProvider.System, TimeSpan.FromSeconds(10));
            Assert.True((await host.ActivateAsync().WaitAsync(token)).Value);
            Assert.Equal("factory-entered", await server.StandardOutput.ReadLineAsync().WaitAsync(token));
            Assert.Equal($"ready-called={server.Id}", await server.StandardOutput.ReadLineAsync().WaitAsync(token));
            Assert.True((await host.CheckReadyAsync().WaitAsync(token)).Value);
            Assert.Equal(server.Id, before);
            Assert.Equal(server.Id, after);
            host.Dispose();
            await host.Completion.WaitAsync(token);
        }
        finally
        {
            if (!server.HasExited)
                server.Kill();
            await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class CompletedProbe(bool ready) : IComSession
    {
        public bool CheckReady() => ready;
        public void Dispose() { }
    }
}
