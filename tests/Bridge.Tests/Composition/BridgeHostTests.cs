using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class BridgeHostTests : IDisposable
{
    private readonly HostFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public async Task FirstStartListensAndIsBlockedBecauseNothingIsSetUp()
    {
        var host = fixture.Start();

        var shown = host.Read();

        Assert.True(shown.Listening);
        Assert.Null(shown.StartError);
        Assert.Equal((BlockScope.Session, ErrorCode.InstallationUnproven), (shown.Status.Block, shown.BlockReason));
        Assert.Equal((0, "13", 7730, 0), (shown.Connections, shown.TargetVersion, shown.Port, shown.Open.Count));
        Assert.Equal(fixture.Clock.GetUtcNow(), shown.At);
        Assert.False(shown.OffersReading);
        await host.StopAsync();
    }

    [Fact]
    public async Task SecondBridgeInTheSessionTouchesNeitherJournalNorPort()
    {
        var first = fixture.Start();

        var second = fixture.Start().Read();

        Assert.Equal((false, ErrorCode.SessionInUse), (second.Listening, second.StartError));
        Assert.Equal(1, fixture.Listeners);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
        await first.StopAsync();
    }

    [Fact]
    public async Task OccupiedPortIsReportedAndLeavesOwnershipAndJournalFree()
    {
        await fixture.SetUpAsync();
        fixture.Listener = () => Task.FromResult<ErrorCode?>(ErrorCode.PortInUse);
        var refused = fixture.Start().Read();
        fixture.Listener = null;

        var next = fixture.Start();

        Assert.Equal((false, ErrorCode.PortInUse), (refused.Listening, refused.StartError));
        Assert.Equal((true, BlockScope.None), (next.Read().Listening, next.Read().Status.Block));
        await next.StopAsync();
    }

    [Fact]
    public async Task FailedListenerIsShownAndCanStillBeStopped()
    {
        var failure = new TaskCompletionSource<ErrorCode?>();
        fixture.Listener = () => failure.Task;
        var host = fixture.Start();
        Assert.True(host.Read().Listening);

        failure.SetException(new IOException());

        await HostFixture.UntilAsync(() => !host.Read().Listening);
        Assert.Null(host.Read().StartError);
        await host.StopAsync();
    }

    [Fact]
    public async Task JournalIsClosedBeforeTheOwnershipIsReleased()
    {
        await fixture.SetUpAsync();
        var ownership = new WatchedOwnership(Path.Combine(fixture.Folders.Journal, "journal.jsonl"));
        var host = new BridgeHost(fixture.Parts(ownership));

        await host.StopAsync();

        Assert.Equal([true], ownership.JournalWasFree);
    }

    [Fact]
    public async Task StopWithoutOrdersLeavesAFreeSession()
    {
        await fixture.SetUpAsync();
        var host = fixture.Start();
        await fixture.ConnectAsync(host);

        await host.StopAsync();
        await host.StopAsync();

        var next = fixture.Start();
        Assert.Equal((BlockScope.None, 0), (next.Read().Status.Block, next.Read().Open.Count));
        await next.StopAsync();
    }

    [Fact]
    public async Task StopDuringABlockedOrderAnswersWaitingOnesAndKeepsTheIntentOpen()
    {
        await fixture.SetUpAsync();
        var host = fixture.Start();
        var client = await fixture.ConnectAsync(host);
        var running = fixture.OrderAsync(client, "read");
        await HostFixture.UntilAsync(() => fixture.Handoffs == 1);
        var waiting = fixture.OrderAsync(client, "read");
        var before = host.Read();
        Assert.Equal((SessionState.Busy, 1, 0), (before.Status.State, before.Queue.Waiting.Length, before.Open.Count));

        await host.StopAsync().WaitAsync(HostFixture.Limit);

        Assert.Equal(ErrorCode.NotDispatched, HostFixture.CodeOf(await waiting));
        Assert.False(running.IsCompleted);
        var next = fixture.Start();
        var after = next.Read();
        Assert.Equal((SessionState.ReconciliationRequired, ErrorCode.PredecessorUnresolved), (after.Status.State, after.BlockReason));
        Assert.Equal(EffectClass.None, Assert.Single(after.Open).Effect);

        // The late return of the old call changes nothing any more.
        fixture.Release.SetResult();
        Assert.Equal(ErrorCode.OutcomeUnknown, HostFixture.CodeOf(await running));
        Assert.Single(next.Read().Open);
        Assert.Equal(1, fixture.Handoffs);
        await next.StopAsync();
    }

    [Fact]
    public async Task UnclearOrderIsShownAsOpenOnlyAfterItEnded()
    {
        await fixture.SetUpAsync();
        fixture.CapabilityError = ErrorCode.OutcomeUnknown;
        var host = fixture.Start();
        var client = await fixture.ConnectAsync(host);
        var running = fixture.OrderAsync(client, "read");
        await HostFixture.UntilAsync(() => fixture.Handoffs == 1);
        Assert.Empty(host.Read().Open);

        fixture.Release.SetResult();
        await running;

        await HostFixture.UntilAsync(() => host.Read().Open.Count == 1);
        Assert.Equal(ErrorCode.PredecessorUnresolved, host.Read().BlockReason);
        await host.StopAsync();
    }

    [Fact]
    public async Task DiagnosticsReadTheCurrentFindingAndPermitThroughTheHost()
    {
        await fixture.SetUpAsync();
        var observedAt = fixture.Clock.GetUtcNow();
        ReadinessFinding? observation = null;
        bool allowed = false;
        var host = new BridgeHost(fixture.Parts() with
        {
            Permits = name => name == CapabilityName.Connect && allowed,
            ReadReadiness = () => observation,
        });
        try
        {
            var connection = Guid.NewGuid();
            var request = new DiagnosticsRequest(Guid.NewGuid());
            var first = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, request));
            Assert.Null(first.Readiness);
            Assert.DoesNotContain(first.Capabilities, finding => finding.Released);

            observation = new ReadinessFinding(SessionState.Ready, observedAt, new Version(13, 0, 40));
            allowed = true;
            fixture.Clock.Advance(TimeSpan.FromSeconds(3));
            var next = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, request));

            Assert.Equal(observation, next.Readiness);
            Assert.Equal(CapabilityName.Connect, Assert.Single(next.Capabilities, finding => finding.Released).Name);
            Assert.Equal(SessionState.Disconnected, host.Read().Status.State);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public void ProductPartsKeepReadingLockedAndRefuseEveryHandoff()
    {
        var parts = new HostParts(fixture, new FakeSessionOwnership(new SemaphoreSlim(1)), fixture.Folders, new ProcessIdentity(1, default));
        var order = new Order(Guid.Empty, Guid.Empty, Guid.Empty, 1, "read", EffectClass.None, default);

        Assert.False(parts.ReadingUnlocked);
        Assert.Equal(OperatingSystem.IsWindows(), parts.OnWindows);
        Assert.Empty(parts.Capabilities.All);
        Assert.True(parts.Measuring.Selection.IsCancellationRequested);
        Assert.Equal(new AudioFileOpening(null, new MeasurementFailure(ErrorCode.MeasurementOff, null)), parts.AudioFiles.Open("x", CancellationToken.None));
        Assert.Null(parts.Activations);
        Assert.Null(parts.Permits);
        Assert.Null(parts.ReadReadiness);
        Assert.Equal(ErrorCode.NotDispatched, parts.Permission.Check(order));
        Assert.Contains(Environment.ProcessId, parts.ReadProcesses().Keys);
    }

    private sealed class WatchedOwnership(string journal) : ISessionOwnership
    {
        public List<bool> JournalWasFree { get; } = [];

        public bool IsHeld { get; private set; }

        public ErrorCode? Acquire()
        {
            IsHeld = true;
            return null;
        }

        public void Dispose()
        {
            IsHeld = false;
            try
            {
                using var file = new FileStream(journal, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                JournalWasFree.Add(true);
            }
            catch (IOException)
            {
                JournalWasFree.Add(false);
            }
        }
    }
}
