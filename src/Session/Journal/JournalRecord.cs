using System.Text.Json.Serialization;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Session.Journal;

/// <summary>
/// One entry of the journal, metadata only. Each kind states itself when it may follow and what it changes.
/// Writing and reading use the same rules, so a journal that breaks them is unreadable.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SetupRecord), "setup")]
[JsonDerivedType(typeof(IntentRecord), "intent")]
[JsonDerivedType(typeof(ProcessRecord), "process")]
[JsonDerivedType(typeof(ResultRecord), "result")]
[JsonDerivedType(typeof(ClosedRecord), "closed")]
[JsonDerivedType(typeof(ProofRecord), "proof")]
[JsonDerivedType(typeof(EffectRecord), "effect")]
internal abstract record JournalRecord(
    [property: JsonPropertyOrder(-1)] long Seq)
{
    public const int FormatVersion = 1;

    [JsonPropertyOrder(-2)]
    public int V { get; init; } = FormatVersion;

    public abstract bool Fits(JournalState state);

    public abstract void ApplyTo(JournalState state);
}

/// <summary>First entry. The same line is the proof of the setup.</summary>
internal sealed record SetupRecord(long Seq, Guid Installation, string Target, SetupBasis Basis, long Generation) : JournalRecord(Seq)
{
    public const long FirstGeneration = 1;

    public bool Allows(EffectClass effect) => Basis == SetupBasis.Proven
        ? Enum.IsDefined(effect)
        : effect is EffectClass.None or EffectClass.HelperDocument;

    public override bool Fits(JournalState state) => state.Phase == OrderPhase.NotSetUp && Generation == FirstGeneration;

    public override void ApplyTo(JournalState state)
    {
        state.Setup = this;
        state.Generation = Generation;
        state.Phase = OrderPhase.Free;
    }
}

/// <summary>Durable before the first platform call of the order.</summary>
internal sealed record IntentRecord(long Seq, Guid RequestId, Guid OperationId, long Generation, EffectClass Effect, DateTimeOffset At,
    ProcessIdentity Bridge) : JournalRecord(Seq)
{
    public override bool Fits(JournalState state) => state.Phase == OrderPhase.Free
        && Generation == state.Generation
        && state.Setup!.Allows(Effect)
        && Bridge is { Id: > 0 }
        && !state.Requests.Contains(RequestId)
        && !state.Operations.Contains(OperationId);

    public override void ApplyTo(JournalState state)
    {
        state.Requests.Add(RequestId);
        state.Operations.Add(OperationId);
        state.Order = this;
        state.Processes.Clear();
        state.Finding = null;
        state.Settlement = null;
        state.Phase = OrderPhase.Open;
    }
}

/// <summary>Which WaveLab process it was. It says nothing about activations that are still pending.</summary>
internal sealed record ProcessRecord(long Seq, Guid RequestId, ProcessIdentity Process) : JournalRecord(Seq)
{
    public override bool Fits(JournalState state) => state.Phase == OrderPhase.Open
        && RequestId == state.Order!.RequestId
        && Process is { Id: > 0 }
        && !state.Processes.Contains(Process);

    public override void ApplyTo(JournalState state) => state.Processes.Add(Process);
}

/// <summary>Published as a complete file. <paramref name="Generation"/> is the one valid from this entry on.</summary>
internal abstract record OutcomeRecord(long Seq, Guid RequestId, bool ExecutionEnded, bool EffectProven, ErrorCode? Error, long Generation)
    : JournalRecord(Seq);

/// <summary>What the check found before the clean-up. Never a success and never a release.</summary>
internal sealed record ResultRecord(long Seq, Guid RequestId, bool ExecutionEnded, bool EffectProven, ErrorCode? Error, long Generation)
    : OutcomeRecord(Seq, RequestId, ExecutionEnded, EffectProven, Error, Generation)
{
    public static ResultRecord Of(Guid requestId, bool effectProven, ErrorCode? error, JournalState state) =>
        new(state.NextSeq, requestId, false, effectProven, error, state.Generation);

    public override bool Fits(JournalState state) => state.Phase == OrderPhase.Open
        && state.Finding is null
        && this == Of(state.Order!.RequestId, EffectProven, Error, state)
        && ErrorMatchesEffect();

    public override void ApplyTo(JournalState state) => state.Finding = this;

    /// <summary>Without an error the effect is proven. A code with a possible effect excludes that proof.</summary>
    private bool ErrorMatchesEffect() => Error is { } code
        ? !EffectProven || ErrorCatalog.Get(code).Effect is OrderEffect.None or OrderEffect.Settled
        : EffectProven;
}

/// <summary>Final outcome of an order that ended in good order, clean-up included. The effect is always proven.</summary>
internal sealed record ClosedRecord(long Seq, Guid RequestId, bool ExecutionEnded, bool EffectProven, ErrorCode? Error, long Generation)
    : OutcomeRecord(Seq, RequestId, ExecutionEnded, EffectProven, Error, Generation)
{
    public static ClosedRecord Of(Guid requestId, bool effectProven, ErrorCode? error, JournalState state) =>
        new(state.NextSeq, requestId, true, effectProven, error, state.Generation);

    public override bool Fits(JournalState state) => state.Phase == OrderPhase.Open
        && state.Finding is { EffectProven: true } finding
        && this == Of(state.Order!.RequestId, true, finding.Error, state);

    public override void ApplyTo(JournalState state) => state.Settle(this, OrderPhase.Free);
}

/// <summary>
/// After an unknown outcome nothing can act any more. The session stays blocked, only the comparison is allowed. A start can
/// fail before its process is known, so an order without an effect needs no recorded process.
/// </summary>
internal sealed record ProofRecord(long Seq, Guid RequestId, bool ExecutionEnded, bool EffectProven, ErrorCode? Error, long Generation)
    : OutcomeRecord(Seq, RequestId, ExecutionEnded, EffectProven, Error, Generation)
{
    public static ProofRecord Of(Guid requestId, JournalState state) =>
        new(state.NextSeq, requestId, true, false, ErrorCode.OutcomeUnknown, state.Generation + 1);

    public override bool Fits(JournalState state) => state.Phase == OrderPhase.Open
        && (state.Processes.Count == 1 || state.Order!.Effect == EffectClass.None)
        && this == Of(state.Order!.RequestId, state);

    public override void ApplyTo(JournalState state) => state.Settle(this, OrderPhase.Reconcilable);
}

/// <summary>The comparison has settled the effect. The session is free, the order itself stays unknown.</summary>
internal sealed record EffectRecord(long Seq, Guid RequestId, bool ExecutionEnded, bool EffectProven, ErrorCode? Error, long Generation)
    : OutcomeRecord(Seq, RequestId, ExecutionEnded, EffectProven, Error, Generation)
{
    public static EffectRecord Of(Guid requestId, JournalState state) =>
        new(state.NextSeq, requestId, true, true, ErrorCode.OutcomeUnknown, state.Generation + 1);

    public override bool Fits(JournalState state) => state.Phase == OrderPhase.Reconcilable && this == Of(state.Order!.RequestId, state);

    public override void ApplyTo(JournalState state) => state.Settle(this, OrderPhase.Free);
}
