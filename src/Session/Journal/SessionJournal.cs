using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Journal;

/// <summary>What the check of an order found before its clean-up. Not an outcome.</summary>
public sealed record InterimFinding(bool EffectProven, ErrorCode? Error);

/// <summary>
/// The journal of one user and target version, held exclusively until it is disposed. It is read once at the start and never
/// created or repaired here. After any write failure this instance writes nothing more.
/// </summary>
public sealed class SessionJournal : IJournal, IDisposable
{
    private const long MinimumFreeBytes = 1024 * 1024;

    // Check, comparison of the generation and writing are one step. No order can slip past a release.
    private readonly Lock gate = new();
    private readonly JournalState state = new();
    private readonly ISessionOwnership ownership;
    private readonly SessionFolders folders;
    private readonly IHostPlatform platform;
    private readonly ProcessIdentity bridge;
    private readonly Publication publication;
    private FileStream? file;
    private ErrorCode? defect;

    // Only the instance that recorded the intent can report on the order. A restarted bridge cannot make up for it.
    private bool ownOrder;
    private bool mayStoreFinding;
    private bool mayClose;
    private bool comparing;

    public SessionJournal(ISessionOwnership ownership, SessionFolders folders, IHostPlatform platform, TimeProvider clock, ProcessIdentity bridge)
    {
        this.ownership = ownership;
        this.folders = folders;
        this.platform = platform;
        this.bridge = bridge;
        publication = new Publication(platform, clock);
        defect = Load();
    }

    /// <summary>Preconditions of any work, as they are now.</summary>
    public SessionProof Proof
    {
        get
        {
            lock (gate)
                return new SessionProof(defect is null, ownership.IsHeld);
        }
    }

    /// <summary>A new order must carry it. Zero without a valid setup.</summary>
    public long Generation
    {
        get
        {
            lock (gate)
                return state.Generation;
        }
    }

    public ErrorCode? FindBlock()
    {
        lock (gate)
            return Block();
    }

    public IReadOnlyList<JournalEntry> ReadOpen()
    {
        lock (gate)
            return state.Phase is OrderPhase.Open or OrderPhase.Reconcilable ? [state.LastOrder()!] : [];
    }

    /// <summary>The last order with its final outcome, open or not. For the diagnosis.</summary>
    public JournalEntry? ReadLast()
    {
        lock (gate)
            return state.LastOrder();
    }

    /// <summary>The finding of the last order, or null. It releases nothing, whatever it says.</summary>
    public InterimFinding? ReadFinding()
    {
        lock (gate)
            return state.Finding is { } finding ? new InterimFinding(finding.EffectProven, finding.Error) : null;
    }

    public ErrorCode? RecordIntent(JournalEntry intent)
    {
        lock (gate)
        {
            if (Block() is { } block)
                return block;
            // Refuses this order only. The session is not blocked by it.
            if (!state.Setup!.Allows(intent.Effect))
                return ErrorCode.InstallationUnproven;
            if (intent.Generation != state.Generation)
                return ErrorCode.NotDispatched;
            var entry = new IntentRecord(state.NextSeq, intent.RequestId, intent.OperationId, intent.Generation, intent.Effect,
                intent.IntentAt, bridge);
            // A known order is never accepted again. What the client is told is decided before this call.
            if (!state.Fits(entry))
                return ErrorCode.ResultNotAvailable;
            if (!HasSpace())
                return ErrorCode.JournalUnwritable;
            var failure = Append(entry);
            ownOrder = mayStoreFinding = failure is null;
            mayClose = false;
            return failure;
        }
    }

    public ErrorCode? RecordProcess(Guid requestId, ProcessIdentity process)
    {
        lock (gate)
        {
            if (Defect() is { } broken)
                return broken;
            if (ownOrder && requestId == state.Order!.RequestId && state.Processes.Contains(process))
                return null;
            var entry = new ProcessRecord(state.NextSeq, requestId, process);
            return ownOrder && state.Fits(entry) ? Append(entry) : ErrorCode.OutcomeUnknown;
        }
    }

    /// <summary>
    /// Without <see cref="OrderEvidence.ExecutionEnded"/> it stores the finding, with it the final outcome.
    /// Null: stored. <see cref="ErrorCode.OutcomeUnknown"/>: not stored, and no final outcome will follow.
    /// <see cref="ErrorCode.JournalUnwritable"/>: it cannot be established which of the two is valid. The caller then ends the
    /// connection without naming an outcome. This code must not reach the client.
    /// A caller that has already reported an unknown outcome, for example after a deadline, must publish exactly that.
    /// Any refused call makes the order stay unknown for good.
    /// </summary>
    public ErrorCode? Publish(JournalEntry outcome)
    {
        lock (gate)
        {
            bool final = outcome.Evidence.ExecutionEnded;
            bool earned = final ? mayClose : mayStoreFinding;
            OutcomeRecord entry = final
                ? ClosedRecord.Of(outcome.RequestId, outcome.Evidence.EffectProven, outcome.Error, state)
                : ResultRecord.Of(outcome.RequestId, outcome.Evidence.EffectProven, outcome.Error, state);
            mayStoreFinding = mayClose = false;
            if (Defect() is not null || !earned || !state.Fits(entry))
                return ErrorCode.OutcomeUnknown;
            var stored = Store(entry);
            if (final)
                return stored switch
                {
                    PublicationOutcome.Unknown => ErrorCode.JournalUnwritable,
                    PublicationOutcome.NotPublished => ErrorCode.OutcomeUnknown,
                    _ => null,
                };
            mayClose = stored == PublicationOutcome.Published;
            return mayClose ? null : ErrorCode.OutcomeUnknown;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            defect ??= ErrorCode.JournalUnwritable;
            file?.Dispose();
        }
    }

    /// <summary>The open order and its processes, or null if it cannot be examined.</summary>
    internal (IReadOnlyList<ProcessIdentity> Processes, ProcessIdentity Bridge)? FindUnproven(Guid requestId)
    {
        lock (gate)
            return Defect() is null && state.Phase == OrderPhase.Open && state.Order!.RequestId == requestId
                ? ([.. state.Processes], state.Order.Bridge) : null;
    }

    /// <summary>Null if the journal does not allow this entry now.</summary>
    internal PublicationOutcome? RecordProof(Guid requestId)
    {
        lock (gate)
            return StoreIfAllowed(ProofRecord.Of(requestId, state));
    }

    /// <summary>
    /// The order that may be compared now, or null. Check and entry are one step, and only one comparison runs at a time:
    /// a second one could free the session while the first is still working.
    /// </summary>
    internal JournalEntry? BeginComparison(bool requestedInBridgeApp)
    {
        lock (gate)
        {
            if (comparing || ReadOpen() is not [var entry] || !entry.Evidence.AllowsReconciliation(Proof, requestedInBridgeApp))
                return null;
            comparing = true;
            return entry;
        }
    }

    internal void EndComparison()
    {
        lock (gate)
            comparing = false;
    }

    /// <summary>Null if the journal does not allow this entry now.</summary>
    internal PublicationOutcome? RecordEffect(Guid requestId)
    {
        lock (gate)
            return StoreIfAllowed(EffectRecord.Of(requestId, state));
    }

    private PublicationOutcome? StoreIfAllowed(OutcomeRecord entry) => Defect() is null && state.Fits(entry) ? Store(entry) : null;

    private ErrorCode? Defect() => ownership.IsHeld ? defect : ErrorCode.SessionInUse;

    private ErrorCode? Block() => Defect() ?? (state.Phase == OrderPhase.Free ? null : ErrorCode.PredecessorUnresolved);

    private ErrorCode? Load()
    {
        if (!ownership.IsHeld)
            return ErrorCode.SessionInUse;
        if (JournalFiles.ReadProof(folders) is not { } proof)
            return ErrorCode.InstallationUnproven;
        try
        {
            file = platform.Open(folders.JournalFile, FileMode.Open);
            if (!SessionFolders.IsTrusted(platform, folders.Journal))
                return ErrorCode.JournalUnwritable;
        }
        catch (Exception failure)
        {
            return failure is FileNotFoundException or DirectoryNotFoundException ? ErrorCode.JournalMissing : ErrorCode.JournalUnwritable;
        }
        if (!TryReplay(file, out bool empty))
            return empty ? ErrorCode.JournalMissing : ErrorCode.JournalUnreadable;
        return state.Setup == proof ? null : ErrorCode.InstallationUnproven;
    }

    private bool TryReplay(FileStream journal, out bool empty)
    {
        empty = false;
        try
        {
            byte[] appended = new byte[journal.Length];
            journal.ReadExactly(appended);
            empty = appended.Length == 0;
            return !empty && JournalFiles.Replay(state, appended, folders);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Lowers the risk of an incomplete line. It does not exclude it.</summary>
    private bool HasSpace()
    {
        try
        {
            return platform.FreeBytes(folders.Journal) >= MinimumFreeBytes;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Counts only when both the write and the sync have returned without a failure.</summary>
    private ErrorCode? Append(JournalRecord entry)
    {
        byte[] line = state.Format(entry);
        try
        {
            file!.Write(line);
            platform.Flush(file);
        }
        catch (Exception)
        {
            defect = ErrorCode.JournalUnwritable;
            return defect;
        }
        state.Apply(entry, line);
        return null;
    }

    private PublicationOutcome Store(OutcomeRecord entry)
    {
        byte[] line = state.Format(entry);
        var outcome = publication.Prepare(folders.PublishTemp, line, FileMode.Create)
            ? publication.Commit(folders.PublishTemp, folders.PublicationFile(entry.Seq), line)
            : PublicationOutcome.NotPublished;
        if (outcome is PublicationOutcome.Published or PublicationOutcome.PublishedAfterFailure)
            state.Apply(entry, line);
        if (outcome != PublicationOutcome.Published)
            defect = ErrorCode.JournalUnwritable;
        return outcome;
    }
}
