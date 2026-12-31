namespace WaveLab.Mcp.Contracts.Errors;

public enum CallStage
{
    Invocation,
    Activation,
}

/// <summary>Position of a platform call within its order.</summary>
public enum CallPosition
{
    Unknown,
    First,
    Later,
}

/// <summary>What is proven about one platform call. The default value proves nothing.</summary>
/// <param name="Stage">Only an activation may use the activation diagnoses.</param>
/// <param name="Position">Only a refused first call can mean that the order was not dispatched.</param>
/// <param name="CallNotExecuted">This call was demonstrably not executed. Being the first call is no proof.</param>
/// <param name="NoEarlierEffect">No earlier call of the same order can have had an effect.</param>
public readonly record struct PlatformCallEvidence(CallStage Stage, CallPosition Position, bool CallNotExecuted, bool NoEarlierEffect);

/// <summary>What is proven when the total start deadline expires. The default value proves nothing.</summary>
/// <param name="CallsReturned">Every platform call of the start has returned.</param>
/// <param name="NoLaterActivation">No process start can follow any more.</param>
/// <param name="NoOpenEffect">No unsettled effect and no journal block remains.</param>
public readonly record struct StartEvidence(bool CallsReturned, bool NoLaterActivation, bool NoOpenEffect);

/// <summary>Maps platform results to codes. Whatever is not proven harmless is an unknown outcome.</summary>
public static class PlatformErrors
{
    public const int Success = 0;
    public const int CallRejected = unchecked((int)0x80010001);
    public const int RetryLater = unchecked((int)0x8001010A);
    public const int ServerUnavailable = unchecked((int)0x800706BA);
    public const int Disconnected = unchecked((int)0x80010108);
    public const int ServerFault = unchecked((int)0x80010105);
    public const int AccessDenied = unchecked((int)0x80070005);
    public const int ClassNotRegistered = unchecked((int)0x80040154);

    public static ErrorCode Map(int result, PlatformCallEvidence evidence) => result switch
    {
        CallRejected or RetryLater when evidence is { Position: CallPosition.First, CallNotExecuted: true, NoEarlierEffect: true } =>
            ErrorCode.NotDispatched,
        AccessDenied when evidence.Stage == CallStage.Activation => ErrorCode.AccessDenied,
        ClassNotRegistered when evidence.Stage == CallStage.Activation && evidence.NoEarlierEffect => ErrorCode.ClassNotRegistered,
        _ => ErrorCode.OutcomeUnknown,
    };

    /// <summary>The start deadline passed without readiness.</summary>
    public static ErrorCode StartExpired(StartEvidence evidence) =>
        evidence is { CallsReturned: true, NoLaterActivation: true, NoOpenEffect: true } ? ErrorCode.StartFailed : ErrorCode.OutcomeUnknown;

    /// <summary>An order returned no usable response.</summary>
    /// <param name="executionEnded">The end of the execution is proven.</param>
    /// <param name="completionRecorded">The journal holds that end durably.</param>
    public static ErrorCode InvalidResponse(bool executionEnded, bool completionRecorded) =>
        executionEnded && completionRecorded ? ErrorCode.ResponseInvalid : ErrorCode.OutcomeUnknown;
}
