namespace WaveLab.Mcp.Contracts.Errors;

/// <summary>Why there is no measurement. Never contains a path, a file name or a folder.</summary>
public sealed record MeasurementFailure
{
    /// <exception cref="ArgumentException">
    /// The code states an effect or a block, which a measurement cannot have, or the reason does not belong to the code.
    /// </exception>
    public MeasurementFailure(ErrorCode code, ErrorReason? reason)
    {
        ErrorEntry entry = ErrorCatalog.Get(code);
        if (entry.Effect != OrderEffect.None || entry.Block != BlockScope.None)
            throw new ArgumentException("A measurement has no effect and blocks nothing.", nameof(code));
        if (reason is { } stated ? !entry.Reasons.Contains(stated) : entry.Reasons.Count > 0)
            throw new ArgumentException("The reason does not belong to the code.", nameof(reason));
        Code = code;
        Reason = reason;
    }

    public ErrorCode Code { get; }

    public ErrorReason? Reason { get; }
}
