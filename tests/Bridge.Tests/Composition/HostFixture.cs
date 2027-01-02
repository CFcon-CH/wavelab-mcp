using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.TestDoubles.Fakes;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

/// <summary>A composed bridge with real journal files. Port, platform calls and system calls are replaced and counted.</summary>
internal sealed class HostFixture : IHostPlatform, IDispatchPermission, IActivationEvidence, IFirstInstallationProof, IDisposable
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private readonly string root = Directory.CreateTempSubdirectory("wavelab-b2-").FullName;
    private readonly SemaphoreSlim slot = new(1, 1);

    public ManualClock Clock { get; } = new();
    public FakeReconciliation Reconciliation { get; } = new();
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public SessionFolders Folders => new(root, SessionFolders.PilotVersion);
    public string Root => root;

    /// <summary>Handoffs to a capability other than connect.</summary>
    public int Handoffs { get; private set; }
    public int Listeners { get; private set; }
    public ErrorCode? CapabilityError { get; set; }
    public bool ProcessesAbsent { get; set; }

    /// <summary>Exceptions from <see cref="ProcessesAbsent"/>.</summary>
    public HashSet<int> UsedNumbers { get; } = [];
    public bool ActivationsEnded { get; set; }
    public bool RenameFails { get; set; }
    public Action? BeforeFlush { get; set; }
    public Func<string, string, RenameOutcome>? RenameOverride { get; set; }
    public long AvailableBytes { get; set; } = long.MaxValue;

    /// <summary>What the listener does instead of waiting for the stop.</summary>
    public Func<Task<ErrorCode?>>? Listener { get; set; }

    public Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> Dispatch { get; private set; } = null!;
    public ConnectionReports Reports { get; private set; } = null!;

    public HostParts Parts(ISessionOwnership? ownership = null)
    {
        var capabilities = new CapabilityRegistry();
        capabilities.Register(new Capability(this, "connect"));
        capabilities.Register(new Capability(this, "read"));
        return new HostParts(this, ownership ?? new FakeSessionOwnership(slot), Folders, new ProcessIdentity(4711, Clock.GetUtcNow()))
        {
            Clock = Clock,
            Listen = ListenAsync,
            Capabilities = capabilities,
            Permission = this,
            Reconciliation = Reconciliation,
            Activations = this,
            ReadProcesses = () => new Dictionary<int, string> { [Environment.ProcessId] = SurroundingsCheck.BridgeProcess },
        };
    }

    public BridgeHost Start() => new(Parts());

    public async Task SetUpAsync()
    {
        using var ownership = Own();
        Assert.Equal(SetupOutcome.Completed, await new SessionSetup(ownership, Folders, this, Clock).InstallAsync(this));
    }

    /// <summary>Leaves what a bridge leaves that ended during an order with a known WaveLab process.</summary>
    public async Task LeaveOpenOrderAsync(EffectClass effect = EffectClass.HelperDocument)
    {
        await SetUpAsync();
        using var ownership = Own();
        using var journal = new SessionJournal(ownership, Folders, this, Clock, new ProcessIdentity(4710, Clock.GetUtcNow()));
        var request = Guid.NewGuid();
        Assert.Null(journal.RecordIntent(new JournalEntry(request, Guid.NewGuid(), 1, effect, Clock.GetUtcNow(), default, null)));
        Assert.Null(journal.RecordProcess(request, new ProcessIdentity(4712, Clock.GetUtcNow())));
    }

    public async Task<BridgeMessage> SendAsync(Guid connection, BridgeMessage message) =>
        await Dispatch(connection, message, CancellationToken.None).AsTask().WaitAsync(Limit);

    public Task<BridgeMessage> OrderAsync(Guid connection, string capability) => SendAsync(connection, Order(capability));

    public static OrderRequest Order(string capability) =>
        new(Guid.NewGuid(), Guid.NewGuid(), capability, JsonSerializer.SerializeToElement(new { }));

    /// <summary>Connects one client and brings the session to ready.</summary>
    public async Task<Guid> ConnectAsync(BridgeHost host)
    {
        var connection = Guid.NewGuid();
        Reports.Began(connection);
        Assert.IsType<OrderCompleted>(await OrderAsync(connection, "connect"));
        await UntilAsync(() => host.Read().Status.State == SessionState.Ready);
        return connection;
    }

    public static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (!condition())
            await Task.Delay(5, limit.Token);
    }

    public static ErrorCode CodeOf(BridgeMessage answer) => Assert.IsType<OrderFailed>(answer).Code;

    public ErrorCode? Check(Order order) => null;

    public Task<bool> AllEndedAsync(JournalEntry entry) => Task.FromResult(ActivationsEnded);

    public Task<bool> ProveAsync() => Task.FromResult(true);

    public IDisposable? TryOwn(SessionFolders folders) => throw new NotSupportedException();

    public void CreateFolder(string path) => Directory.CreateDirectory(path);

    public bool IsTrusted(string folder) => true;

    public long FreeBytes(string folder) => AvailableBytes;

    public FileStream Open(string path, FileMode mode) => new(path, mode, FileAccess.ReadWrite, FileShare.None);

    public void Flush(FileStream file)
    {
        BeforeFlush?.Invoke();
        file.Flush(flushToDisk: true);
    }

    public RenameOutcome Rename(string source, string target)
    {
        if (RenameOverride is { } rename)
            return rename(source, target);
        if (RenameFails)
            return RenameOutcome.Failed;
        File.Move(source, target);
        return RenameOutcome.Done;
    }

    public bool IsAbsent(string path) => !File.Exists(path);

    public bool ProvesProcessAbsent(int processId) => ProcessesAbsent && !UsedNumbers.Contains(processId);

    public void Dispose()
    {
        Release.TrySetResult();
        slot.Dispose();
        Directory.Delete(root, recursive: true);
    }

    private FakeSessionOwnership Own()
    {
        var ownership = new FakeSessionOwnership(slot);
        Assert.Null(ownership.Acquire());
        return ownership;
    }

    private async Task<ErrorCode?> ListenAsync(ISessionOwnership ownership,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // Like the real listener: it takes the ownership again and gives it back at its own end.
        using (ownership)
        {
            Assert.Null(ownership.Acquire());
            Assert.True(ownership.IsHeld);
            Listeners++;
            Dispatch = dispatch;
            Reports = reports;
            if (Listener is not null)
                return await Listener();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return null;
        }
    }

    private sealed class Capability(HostFixture fixture, string name) : ICapability
    {
        public string Name => name;

        public EffectClass Effect => EffectClass.None;

        public ErrorCode? Block => null;

        public async Task<OrderAnswer> ExecuteAsync(Order order)
        {
            if (name == "read")
            {
                fixture.Handoffs++;
                await fixture.Release.Task;
                if (fixture.CapabilityError is { } error)
                    return new OrderFailed(order.RequestId, error);
            }
            return new OrderCompleted(order.RequestId, order.Arguments);
        }
    }
}
