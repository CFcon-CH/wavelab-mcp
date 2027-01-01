using System.Text.Json;

namespace WaveLab.Mcp.Contracts.Errors;

/// <summary>Where a failure is established. The catalog names the usual phase, a <see cref="FailureEvent"/> its own.</summary>
public enum ErrorPhase
{
    /// <summary>Bridge start or connection set-up, before the first order.</summary>
    Connection,
    Acceptance,
    Queue,

    /// <summary>Checks after acceptance and before anything can change.</summary>
    Preflight,
    Activation,
    Execution,
    Verification,

    /// <summary>Asking for the result of an earlier order.</summary>
    Retrieval,
}

/// <summary>What the code says about the effect of this order.</summary>
public enum OrderEffect
{
    /// <summary>An effect is possible and not settled.</summary>
    Possible,

    /// <summary>This order had no effect.</summary>
    None,

    /// <summary>The order ran, its end and its effect are proven.</summary>
    Settled,

    /// <summary>The code makes no statement. The journal decides.</summary>
    NotStated,
}

/// <summary>What stays blocked because of the failure.</summary>
public enum BlockScope
{
    None,
    Capability,
    Session,
}

/// <summary>What a person or client may do next. Nothing is ever repeated automatically.</summary>
public enum NextStep
{
    /// <summary>The order is never repeated. Its state is shown in the bridge app only.</summary>
    NoRepeat,

    /// <summary>A new, deliberate request.</summary>
    NewRequest,

    /// <summary>A new request with different content.</summary>
    CorrectedRequest,

    /// <summary>Another attempt to connect, never another attempt at an order.</summary>
    NewConnectionAttempt,

    /// <summary>A new request after the user has removed the cause.</summary>
    AfterUserAction,

    /// <summary>A new request after the block has been lifted by evidence.</summary>
    AfterRelease,
}

/// <summary>Closed list of the details a code can have. <see cref="ErrorEntry.Reasons"/> tells which code has which.</summary>
public enum ErrorReason
{
    NotFound,
    InUse,
    NotLocal,
    ReadFailed,
    Container,
    Encoding,
    SampleRate,
    Channels,
    Level,
}

/// <summary>One complete row of the catalog. <paramref name="Answer"/> is the text for the user.</summary>
public sealed record ErrorEntry(ErrorCode Code, ErrorPhase Phase, OrderEffect Effect, BlockScope Block, NextStep Next, string Answer)
{
    /// <summary>Empty: the code has no reason. Otherwise exactly one of them is always stated.</summary>
    public IReadOnlyList<ErrorReason> Reasons { get; init; } = [];

    public string WireName => JsonNamingPolicy.SnakeCaseLower.ConvertName(Code.ToString());
}
