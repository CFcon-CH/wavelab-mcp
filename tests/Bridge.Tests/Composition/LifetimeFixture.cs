using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

internal sealed class LifetimeFixture : IAsyncDisposable
{
    private readonly HostFixture fixture = new();
    private readonly LifetimeHost[] instances;
    private Action? beforeCreate;
    private int factories;

    private LifetimeFixture(LifetimeHost[] instances) => this.instances = instances;

    public BridgeHost Bridge { get; private set; } = null!;
    public HostFixture Host => fixture;
    public Guid Connection { get; } = Guid.NewGuid();
    public int Factories => Volatile.Read(ref factories);

    public static async Task<LifetimeFixture> StartAsync(LifetimeHost[] hosts, ErrorCode? profileBlock = null,
        bool openOrder = false, Func<IReadOnlyDictionary<int, string>>? readProcesses = null,
        Func<HostParts, HostParts>? configure = null, Func<Task<ErrorCode?>>? listener = null, Action? beforeCreate = null,
        TimeProvider? clock = null)
    {
        var test = new LifetimeFixture(hosts);
        test.beforeCreate = beforeCreate;
        test.fixture.Listener = listener;
        if (openOrder)
            await test.fixture.LeaveOpenOrderAsync();
        else
            await test.fixture.SetUpAsync();
        var parts = test.fixture.Parts() with
        {
            Clock = clock ?? test.fixture.Clock,
            Capabilities = new CapabilityRegistry(),
            ReadProcesses = readProcesses ?? test.fixture.Parts().ReadProcesses,
        };
        var registered = ConnectionTools.RegisterLifecycle(parts, profileBlock, test.CreateHost);
        test.Bridge = new BridgeHost(configure?.Invoke(registered) ?? registered);
        test.fixture.Reports.Began(test.Connection);
        return test;
    }

    private (IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure) CreateHost()
    {
        int index = Interlocked.Increment(ref factories) - 1;
        beforeCreate?.Invoke();
        var host = instances[index];
        return (host, host.Verify, () => host.ProofFailure);
    }

    public Task<BridgeMessage> SendAsync(BridgeMessage message) => fixture.SendAsync(Connection, message);

    public static OrderRequest Connect(bool allow = true) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "connect", JsonSerializer.SerializeToElement(new { allow_start = allow }));

    public static string? State(BridgeMessage message) => Assert.IsType<OrderCompleted>(message).Data.GetProperty("state").GetString();

    /// <summary>Ends the bridge and starts the next one as its own process on the same files.</summary>
    public async Task RestartAsync(Func<IReadOnlyDictionary<int, string>> readProcesses)
    {
        fixture.Reports.Ended(Connection);
        await Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        var parts = fixture.Parts() with
        {
            Process = new ProcessIdentity(4713, fixture.Clock.GetUtcNow()),
            Capabilities = new CapabilityRegistry(),
            ReadProcesses = readProcesses,
            Activations = null,
            Reconciliation = new NoReconciliation(),
        };
        Bridge = new BridgeHost(ConnectionTools.RegisterLifecycle(parts, null, CreateHost));
        fixture.Reports.Began(Connection);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in instances)
        {
            host.ReleaseActivation();
            host.EndThread();
        }
        if (Bridge is not null)
        {
            fixture.Reports.Ended(Connection);
            await Bridge.StopAsync().WaitAsync(HostFixture.Limit);
        }
        fixture.Dispose();
    }
}

internal sealed class LifetimeHost(bool pauseActivation = false, bool pauseTermination = false) : IWaveLabHost
{
    private static readonly PlatformReply Success = new(PlatformErrors.Success, true, default);
    private readonly TaskCompletionSource<PlatformReply> activation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int activations;
    private int verifies;
    private int disposals;

    public LifetimeProcess Process { get; } = new();
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource DisposeRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Completion => ended.Task;
    public int Activations => Volatile.Read(ref activations);
    public int Verifies => Volatile.Read(ref verifies);
    public int Disposals => Volatile.Read(ref disposals);
    public Version Version { get; init; } = new(13, 0);
    public PlatformReply ActivationReply { get; init; } = Success;
    public Action? BeforeActivationReturn { get; set; }
    public Func<VerifiedWaveLab?>? ReadProof { get; set; }
    public Func<PlatformReply>? ReadReady { get; init; }
    public StartProofFailure? ProofFailure { get; set; }

    public async Task<PlatformReply> ActivateAsync()
    {
        Interlocked.Increment(ref activations);
        Entered.TrySetResult();
        var reply = pauseActivation ? await activation.Task : ActivationReply;
        BeforeActivationReturn?.Invoke();
        return reply;
    }

    public Task<PlatformReply> CheckReadyAsync() => Task.FromResult(ReadReady?.Invoke() ?? Success);
    public Task<PlatformReply> ExecuteAsync(Order order) => throw new NotSupportedException();
    public VerifiedWaveLab? Verify()
    {
        Interlocked.Increment(ref verifies);
        return ReadProof is null ? new(Version, Process) : ReadProof();
    }

    public void Dispose()
    {
        Interlocked.Increment(ref disposals);
        DisposeRequested.TrySetResult();
        if (!pauseTermination)
            EndThread();
    }

    public void ReleaseActivation() => activation.TrySetResult(Success);
    public void EndThread() => ended.TrySetResult();
    public void FailTermination() => ended.TrySetException(new IOException());
}

internal sealed class LifetimeProcess : IWaveLabProcess
{
    private int state = (int)WaveLabProcessState.Visible;
    private int disposals;
    public int Disposals => Volatile.Read(ref disposals);
    public WaveLabProcessState State
    {
        get => (WaveLabProcessState)Volatile.Read(ref state);
        set => Volatile.Write(ref state, (int)value);
    }
    public Func<WaveLabProcessState>? Sample { get; set; }
    public Action? BeforeDispose { get; set; }
    public WaveLabProcessState Read() => Sample?.Invoke() ?? State;
    public void Dispose()
    {
        Interlocked.Increment(ref disposals);
        BeforeDispose?.Invoke();
    }
}
