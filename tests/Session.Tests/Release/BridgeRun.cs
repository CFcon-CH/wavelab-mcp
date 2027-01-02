using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Setup;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Session.Tests.Release;

/// <summary>One bridge from its start to its end, without WaveLab. Disposing it and creating another one is a restart.</summary>
internal sealed class BridgeRun : IDisposable
{
    private static readonly DateTimeOffset Started = new(2026, 12, 31, 8, 0, 0, TimeSpan.Zero);

    public static readonly ProcessIdentity Bridge = new(900_001, Started);
    public static readonly ProcessIdentity WaveLab = new(900_002, Started.AddMinutes(1));

    public BridgeRun(SessionFolders folders, FaultyPlatform? platform = null)
    {
        Platform = platform ?? new FaultyPlatform();
        Ownership = new SessionOwnership(Platform, folders);
        Acquired = Ownership.Acquire();
        Journal = new SessionJournal(Ownership, folders, Platform, Clock, Bridge);
        Calls = new FakePlatform(Clock);
        Release = new SessionRelease(Journal, new CompletionCheck(Journal, Platform, Activations, CountWaveLabAsync), Reconciliation);
        Entry = NewEntry();
    }

    public ManualClock Clock { get; } = new();
    public FaultyPlatform Platform { get; }
    public SessionOwnership Ownership { get; }
    public ErrorCode? Acquired { get; }
    public SessionJournal Journal { get; }
    public Answers Activations { get; } = new();
    public FakeReconciliation Reconciliation { get; } = new();
    public SessionRelease Release { get; }

    // Three separate counters. Calls of the reconciliation double are no comparison with WaveLab.
    public int Dispatches { get; private set; }
    public FakePlatform Calls { get; }

    public JournalEntry Entry { get; private set; }

    /// <summary>What the two process lists show. Asked only for an order without an effect.</summary>
    public int? WaveLabCount { get; set; } = 0;
    public int Counts { get; private set; }

    public Task<int?> CountWaveLabAsync()
    {
        Counts++;
        return Task.FromResult(WaveLabCount);
    }

    public JournalEntry NewEntry(EffectClass effect = EffectClass.HelperDocument) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Journal.Generation, effect, Clock.GetUtcNow(), default, null);

    /// <summary>A normal dispatch: only after the durable intent is there a platform call.</summary>
    public ErrorCode? Dispatch(JournalEntry? entry = null)
    {
        Entry = entry ?? NewEntry();
        var refusal = Journal.RecordIntent(Entry);
        if (refusal is null)
        {
            Dispatches++;
            _ = Calls.ActivateAsync();
        }
        return refusal;
    }

    public ErrorCode? Identify(ProcessIdentity? process = null) => Journal.RecordProcess(Entry.RequestId, process ?? WaveLab);

    /// <summary>After the check and before the clean-up.</summary>
    public ErrorCode? Check(bool effect = true, ErrorCode? error = null) =>
        Journal.Publish(Entry with { Evidence = new OrderEvidence(false, effect), Error = error });

    /// <summary>After the clean-up.</summary>
    public ErrorCode? Close(bool effect = true, ErrorCode? error = null) =>
        Journal.Publish(Entry with { Evidence = new OrderEvidence(true, effect), Error = error });

    /// <summary>One order with known process that is never closed.</summary>
    public void LeaveUnclear()
    {
        Assert.Null(Dispatch());
        Assert.Null(Identify());
        Assert.Null(Check());
    }

    /// <summary>Everything the completion check asks for, from test doubles.</summary>
    public void EndOldProcesses()
    {
        Platform.AbsentProcesses.Add(WaveLab.Id);
        Platform.AbsentProcesses.Add(Bridge.Id);
    }

    /// <summary>Tries all ways to work and shows that none of them leads to a call.</summary>
    public async Task AssertNothingRunsAsync(ErrorCode block)
    {
        Reconciliation.IsAvailable = true;
        Reconciliation.EffectProven = true;

        Assert.Equal(block, Journal.FindBlock());
        Assert.Equal(block, Dispatch());
        Assert.Equal(ReleaseOutcome.NotAllowed, await Release.ReconcileAsync(requestedInBridgeApp: true));
        Assert.Equal((0, 0, 0), (Dispatches, Reconciliation.Calls, Calls.Calls));
    }

    public void Dispose()
    {
        Journal.Dispose();
        Ownership.Dispose();
    }
}
