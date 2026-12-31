using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Session.Journal;

internal enum OrderPhase
{
    NotSetUp,
    Free,

    /// <summary>Blocked. No proof that the execution has ended, whatever the check found.</summary>
    Open,

    /// <summary>Blocked. Reached only by a recorded proof. Allows the comparison, never normal work.</summary>
    Reconcilable,
}

/// <summary>What the entries read or written so far add up to.</summary>
internal sealed class JournalState
{
    private byte[] hash = JournalLine.InitialHash;

    public long NextSeq { get; private set; } = 1;
    public SetupRecord? Setup { get; set; }
    public long Generation { get; set; }
    public OrderPhase Phase { get; set; }

    /// <summary>The last order. The properties below belong to it.</summary>
    public IntentRecord? Order { get; set; }
    public List<ProcessIdentity> Processes { get; } = [];
    public ResultRecord? Finding { get; set; }
    public OutcomeRecord? Settlement { get; set; }

    public HashSet<Guid> Requests { get; } = [];
    public HashSet<Guid> Operations { get; } = [];

    public byte[] Format(JournalRecord entry) => JournalLine.Format(entry, hash);

    public bool Fits(JournalRecord entry) =>
        entry.V == JournalRecord.FormatVersion && entry.Seq == NextSeq && entry.Fits(this);

    /// <summary>Only for an entry that fits and whose line is stored.</summary>
    public void Apply(JournalRecord entry, ReadOnlySpan<byte> line)
    {
        entry.ApplyTo(this);
        hash = JournalLine.HashOf(line);
        NextSeq++;
    }

    /// <summary>What blocks is appended, results and releases are published. An entry in the wrong place is damage.</summary>
    public bool TryRead(ReadOnlySpan<byte> line, bool published)
    {
        if (JournalLine.Parse(line, hash) is not { } entry || entry is OutcomeRecord != published || !Fits(entry))
            return false;
        Apply(entry, line);
        return true;
    }

    public void Settle(OutcomeRecord settlement, OrderPhase next)
    {
        Settlement = settlement;
        Generation = settlement.Generation;
        Phase = next;
    }

    /// <summary>An order without a settlement is unknown. Its finding is no outcome and is read separately.</summary>
    public JournalEntry? LastOrder()
    {
        if (Order is null)
            return null;
        var (evidence, error) = Settlement is null
            ? (default, ErrorCode.OutcomeUnknown)
            : (new OrderEvidence(Settlement.ExecutionEnded, Settlement.EffectProven), Settlement.Error);
        return new JournalEntry(Order.RequestId, Order.OperationId, Order.Generation, Order.Effect, Order.At, evidence, error)
        {
            Process = Processes.FirstOrDefault(),
        };
    }
}
