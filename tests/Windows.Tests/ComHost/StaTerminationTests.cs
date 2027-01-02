using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComHost;

public sealed class StaTerminationTests
{
    [Fact]
    public async Task CompletionConfirmsWorkerTerminationAfterNonblockingDisposal()
    {
        var limit = TimeSpan.FromSeconds(10);
        var releasing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var allowExit = new ManualResetEventSlim();
        Thread? worker = null;
        using IWaveLabHost host = new StaComHost(() =>
        {
            worker = Thread.CurrentThread;
            return new Session(() =>
            {
                releasing.SetResult();
                Assert.True(allowExit.Wait(limit));
            });
        }, TimeProvider.System, limit);
        Assert.True((await host.ActivateAsync().WaitAsync(limit)).Value);
        try
        {
            host.Dispose();
            await releasing.Task.WaitAsync(limit);
            Assert.True(worker!.IsAlive);
            Assert.False(host.Completion.IsCompleted);
        }
        finally
        {
            allowExit.Set();
            await host.Completion.WaitAsync(limit);
        }
        Assert.False(worker!.IsAlive);
    }

    private sealed class Session(Action dispose) : IComSession
    {
        public bool CheckReady() => true;
        public void Dispose() => dispose();
    }
}
