using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class ActivationProbeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task StaActivatesAnUnregisteredLocalServerAndDetectsItsDeath()
    {
        Guid clsid = Guid.NewGuid();
        AssertUnregistered(clsid);
        using var server = ChildRoles.StartServer(clsid);
        try
        {
            string init = await ReadAsync(server);
            Assert.True(init is "server-init=0x00000000" or "server-init=0x00000001", init);
            string register = await ReadAsync(server);
            Assert.Equal("register=0x00000000", register);
            AssertUnregistered(clsid);

            var probe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var client = new Thread(() => RunSta(clsid, server, probe)) { IsBackground = true };
            client.SetApartmentState(ApartmentState.STA);
            client.Start();
            await probe.Task.WaitAsync(Limit);
        }
        finally
        {
            if (!server.HasExited)
            {
                server.StandardInput.Close();
                if (!await ExitWithinLimitAsync(server))
                {
                    server.Kill();
                    await server.WaitForExitAsync().WaitAsync(Limit);
                }
            }
        }
    }

    private void RunSta(Guid clsid, Process server, TaskCompletionSource probe)
    {
        try
        {
            RequireSuccess("client-init", ComProbe.Initialize(2));
            try
            {
                RequireSuccess("activate", ComProbe.Create(clsid, out nint instance));
                try
                {
                    ProveDisconnect(server, instance);
                }
                finally
                {
                    Marshal.Release(instance);
                }
            }
            finally
            {
                ComProbe.Uninitialize();
            }

            probe.SetResult();
        }
        catch (Exception error)
        {
            probe.SetException(error);
        }
    }

    private void ProveDisconnect(Process server, nint instance)
    {
        RequireSuccess("call", ComProbe.Ping(instance));
        Assert.Equal("factory-entered", ReadAsync(server).GetAwaiter().GetResult());
        Assert.Equal("server-ping", ReadAsync(server).GetAwaiter().GetResult());

        server.Kill();
        Assert.True(server.WaitForExit((int)Limit.TotalMilliseconds), "The test server did not exit.");
        uint disconnected = unchecked((uint)ComProbe.Ping(instance));
        string evidence = ChildRoles.HResult("disconnect", unchecked((int)disconnected));
        output.WriteLine(evidence);
        Assert.True(disconnected is 0x80010108 or 0x80010007 or 0x80010012 or 0x800706ba or 0x800706be or 0x800706bf, evidence);
    }

    private void RequireSuccess(string stage, int hr)
    {
        string evidence = ChildRoles.HResult(stage, hr);
        output.WriteLine(evidence);
        Assert.True(hr >= 0, evidence);
    }

    private async Task<string> ReadAsync(Process server)
    {
        string line = await server.StandardOutput.ReadLineAsync().WaitAsync(Limit) ?? "server-eof";
        output.WriteLine(line);
        return line;
    }

    private static async Task<bool> ExitWithinLimitAsync(Process server)
    {
        using var deadline = new CancellationTokenSource(Limit);
        try
        {
            await server.WaitForExitAsync(deadline.Token);
            return true;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return false;
        }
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
