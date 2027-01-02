using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class WaveLabOrderTests
{
    [Theory]
    [InlineData(WaveLabProcessState.Hidden, WaveLabOpening.ConnectedHidden)]
    [InlineData(WaveLabProcessState.WindowUnknown, WaveLabOpening.Unknown)]
    public async Task WindowStateDoesNotInterruptTheConnection(WaveLabProcessState state, WaveLabOpening opening)
    {
        var instance = new LifetimeHost();
        var capability = new ReadCapability(pause: true);
        await using var test = await LifetimeFixture.StartAsync([instance], configure: capability.Register);
        await test.Bridge.OpenWaveLabAsync();
        var running = test.SendAsync(HostFixture.Order("read"));
        try
        {
            await capability.Entered.Task.WaitAsync(HostFixture.Limit);
            instance.Process.State = state;
            Assert.Equal(opening, test.Bridge.Read().WaveLabOpening);
            Assert.Equal(WaveLabQuit.OfferEmergencyExit, test.Bridge.RequestQuit(false));
            Assert.Equal("ready", LifetimeFixture.State(await test.SendAsync(LifetimeFixture.Connect())));
        }
        finally { capability.Release.TrySetResult(); }
        Assert.IsType<OrderCompleted>(await running);
        Assert.Empty(test.Bridge.Read().Open);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(1, instance.Activations);
        Assert.Equal(1, test.Factories);
        instance.Process.State = WaveLabProcessState.Visible;
        Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(WaveLabQuit.KeepRunning, test.Bridge.RequestQuit(false));
    }

    [Theory]
    [InlineData(WaveLabProcessState.Exited)]
    [InlineData(WaveLabProcessState.Unknown)]
    public async Task LossWhileAnOrderRunsDrainsWaitingWorkAndPreventsReopenOnAnUnclearOutcome(WaveLabProcessState state)
    {
        var instance = new LifetimeHost();
        var capability = new ReadCapability(pause: true);
        await using var test = await LifetimeFixture.StartAsync([instance], configure: capability.Register);
        try
        {
            await test.Bridge.OpenWaveLabAsync();
            var running = test.SendAsync(HostFixture.Order("read"));
            await capability.Entered.Task.WaitAsync(HostFixture.Limit);
            var waiting = test.SendAsync(HostFixture.Order("read"));
            Assert.Single(test.Bridge.Read().Queue.Waiting);
            instance.Process.State = state;
            Assert.Equal(ErrorCode.NotReady, HostFixture.CodeOf(await test.SendAsync(LifetimeFixture.Connect())));
            Assert.Equal(ErrorCode.NotDispatched, HostFixture.CodeOf(await waiting));
            capability.Release.TrySetResult();
            Assert.Equal(ErrorCode.OutcomeUnknown, HostFixture.CodeOf(await running));
            Assert.Single(test.Bridge.Read().Open);
            if (state == WaveLabProcessState.Exited)
            {
                await HostFixture.UntilAsync(() => instance.Process.Disposals == 1);
                Assert.Equal(WaveLabOpening.RestartRequired, test.Bridge.Read().WaveLabOpening);
            }
            await test.Bridge.OpenWaveLabAsync();
            Assert.Equal(1, test.Factories);
            Assert.Equal(1, capability.Calls);
        }
        finally
        {
            capability.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task ExitBeforeIntentDoesNotDispatchARead()
    {
        var instance = new LifetimeHost();
        var capability = new ReadCapability(pause: false);
        await using var test = await LifetimeFixture.StartAsync([instance], configure: capability.Register);
        await test.Bridge.OpenWaveLabAsync();
        int samples = 0;
        instance.Process.Sample = () => Interlocked.Increment(ref samples) == 1
            ? WaveLabProcessState.Visible : WaveLabProcessState.Exited;
        Assert.Equal(ErrorCode.NotDispatched, HostFixture.CodeOf(await test.SendAsync(HostFixture.Order("read"))));
        Assert.Equal(0, capability.Calls);
    }

    [Fact]
    public async Task ExitAfterAdmissionButBeforeCapabilityEntryDoesNotDispatch()
    {
        var instance = new LifetimeHost();
        var capability = new ReadCapability(pause: false);
        await using var test = await LifetimeFixture.StartAsync([instance], configure: capability.Register);
        await test.Bridge.OpenWaveLabAsync();
        test.Host.BeforeFlush = () => instance.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(ErrorCode.NotDispatched, HostFixture.CodeOf(await test.SendAsync(HostFixture.Order("read"))));
        Assert.Equal(0, capability.Calls);
    }

    [Fact]
    public async Task ExitDuringOutcomePublicationWithholdsTheOldResult()
    {
        var instance = new LifetimeHost();
        var capability = new ReadCapability(pause: true);
        await using var test = await LifetimeFixture.StartAsync([instance], configure: capability.Register);
        await test.Bridge.OpenWaveLabAsync();
        var pending = test.SendAsync(HostFixture.Order("read"));
        try
        {
            await capability.Entered.Task.WaitAsync(HostFixture.Limit);
            test.Host.BeforeFlush = () => instance.Process.State = WaveLabProcessState.Exited;
        }
        finally { capability.Release.TrySetResult(); }
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await pending));
        Assert.Empty(test.Bridge.Read().Open);
    }

    [Fact]
    public async Task PendingConnectIsNotAcknowledgedAfterItsProvenProcessExits()
    {
        var instance = new LifetimeHost(pauseActivation: true);
        await using var test = await LifetimeFixture.StartAsync([instance]);
        var request = LifetimeFixture.Connect();
        Assert.Equal("connecting", LifetimeFixture.State(await test.SendAsync(request)));
        var publishing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finishPublication = new ManualResetEventSlim();
        try
        {
            await instance.Entered.Task.WaitAsync(HostFixture.Limit);
            test.Host.BeforeFlush = () =>
            {
                publishing.TrySetResult();
                Assert.True(finishPublication.Wait(HostFixture.Limit));
            };
            instance.ReleaseActivation();
            await publishing.Task.WaitAsync(HostFixture.Limit);
            instance.Process.State = WaveLabProcessState.Exited;
            Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await test.SendAsync(request)));
        }
        finally { finishPublication.Set(); }
        await HostFixture.UntilAsync(() => test.Bridge.Read().Queue.Running is null);
        Assert.Equal(1, instance.Activations);
    }

    [Fact]
    public async Task CompletedWorkIsNotReplayedOnAReplacementBinding()
    {
        var first = new LifetimeHost();
        var second = new LifetimeHost();
        var capability = new ReadCapability(pause: false);
        await using var test = await LifetimeFixture.StartAsync([first, second], configure: capability.Register);
        await test.Bridge.OpenWaveLabAsync();
        var request = HostFixture.Order("read");
        Assert.IsType<OrderCompleted>(await test.SendAsync(request));
        Assert.IsType<OrderCompleted>(await test.SendAsync(request));
        first.Process.State = WaveLabProcessState.Exited;
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await test.SendAsync(request)));
        await HostFixture.UntilAsync(() => test.Bridge.Read().WaveLabOpening == WaveLabOpening.Closed);
        await test.Bridge.OpenWaveLabAsync();
        Assert.Equal(WaveLabOpening.Connected, test.Bridge.Read().WaveLabOpening);
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await test.SendAsync(request)));
        Assert.Equal(1, capability.Calls);
    }

    private sealed class ReadCapability(bool pause) : ICapability
    {
        private int calls;
        public string Name => "read";
        public EffectClass Effect => EffectClass.None;
        public ErrorCode? Block => null;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls => Volatile.Read(ref calls);

        public async Task<OrderAnswer> ExecuteAsync(Order order)
        {
            Interlocked.Increment(ref calls);
            Entered.TrySetResult();
            if (pause)
                await Release.Task;
            return new OrderCompleted(order.RequestId, order.Arguments);
        }

        public HostParts Register(HostParts parts)
        {
            parts.Capabilities.Register(this);
            return parts with { Permission = new ReadPermission(parts.Permission) };
        }
    }

    private sealed class ReadPermission(IDispatchPermission connect) : IDispatchPermission
    {
        public ErrorCode? Check(Order order) => order.Capability == "read" ? null : connect.Check(order);
    }
}
