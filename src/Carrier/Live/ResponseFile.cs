using System.Buffers.Binary;
using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Carrier.Riff;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Live;

/// <summary>Returns the content if the rule takes the file as finished, otherwise null. It may throw like any file access.</summary>
/// <param name="open">
/// Opens the response in the folder of this order. The rule only chooses what others may do meanwhile. Null if the folder was
/// replaced or the name does not belong to a file.
/// </param>
public delegate byte[]? FinishedFileRule(Func<FileShare, Stream?> open);

/// <summary>Exactly one of both is set. A response can itself carry an error of the script.</summary>
public sealed record ResponseReading(CarrierEnvelope? Response, ErrorCode? Failure);

/// <summary>Waits for the answer of one order by reading again. It has no way to execute anything.</summary>
public sealed class ResponseFile
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    /// <summary>More than ten times the size of a carrier with its answer.</summary>
    public const int MaxBytes = 1024 * 1024;
    private const int RiffHeaderSize = 8;
    private readonly CarrierWorkspace workspace;
    private readonly TimeProvider clock;
    private readonly FinishedFileRule finished;

    private ResponseFile(CarrierWorkspace workspace, TimeProvider clock, FinishedFileRule finished)
    {
        this.workspace = workspace;
        this.clock = clock;
        this.finished = finished;
    }

    /// <summary>
    /// Call it before the execution. Conflict: there is already a file, so a later answer could not be told apart, or the path no
    /// longer leads to the folder of this order.
    /// </summary>
    public static ErrorCode? Expect(CarrierWorkspace workspace, TimeProvider clock, FinishedFileRule finished, out ResponseFile? file)
    {
        ErrorCode? failure = workspace.ExpectResponse();
        file = failure is null ? new ResponseFile(workspace, clock, finished) : null;
        return failure;
    }

    /// <summary>
    /// ASSUMPTION, not proven with WaveLab: a file is finished if it opens exclusively and its RIFF size matches its length.
    /// Only a candidate. Its content is checked separately, and an unusable one is read again until the deadline.
    /// </summary>
    public static byte[]? ReadIfAssumedFinished(Func<FileShare, Stream?> open)
    {
        using var file = open(FileShare.None);
        if (file is null || file.Length is < RiffHeaderSize or > MaxBytes)
            return null;
        byte[] content = new byte[file.Length];
        file.ReadExactly(content);
        uint declared = BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(4));
        return declared == content.Length - RiffHeaderSize ? content : null;
    }

    /// <param name="deadline">A timestamp of the same clock. A response at the deadline is already late.</param>
    /// <returns>OutcomeUnknown: no finished file in time. ResponseInvalid: a finished file, but late or not this answer.</returns>
    public async Task<ResponseReading> ReadAsync(ResponseContext expected, long deadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            ErrorCode? failure = ReadOnce(expected, deadline, out CarrierEnvelope? response);
            if (failure is null || clock.GetTimestamp() >= deadline)
                return new ResponseReading(response, failure);
            await Task.Delay(Interval, clock, cancellationToken).ConfigureAwait(false);
        }
    }

    private ErrorCode? ReadOnce(ResponseContext expected, long deadline, out CarrierEnvelope? response)
    {
        response = null;
        byte[]? content = null;
        CarrierWorkspace.Attempt(() =>
        {
            content = finished(workspace.OpenResponse);
            return null;
        });
        return content is null
            ? ErrorCode.OutcomeUnknown
            : RiffReader.ReadResponse(content, expected, clock.GetTimestamp(), deadline, out response);
    }
}
