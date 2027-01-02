using System.Text;
using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Carrier.Live;
using WaveLab.Mcp.Contracts.Errors;
using static WaveLab.Mcp.Carrier.Tests.Fixtures.CarrierFixtures;

namespace WaveLab.Mcp.Carrier.Tests.Live;

public sealed class ResponseFileTests : IDisposable
{
    private const int Limit = 5;
    private static readonly ResponseContext Expected = new(Guid.Parse(RequestId), 2, "carrier_selftest", "execution");
    private static readonly byte[] Good = Wave(Note(Encoding.UTF8.GetBytes(Accepted)));
    private static readonly byte[] WithoutMarker = BuildRiff(Chunk("fmt ", Format()), Chunk("data", new byte[4]));
    private readonly LiveFolders folders = new();
    private readonly CarrierWorkspace workspace;
    private int reads;

    public ResponseFileTests() => workspace = folders.Create();

    [Fact]
    public async Task ReadsAgainUntilTheFileIsFinished()
    {
        var clock = new WaitingClock(wait => Write(wait switch { 1 => Good[..20], 2 => Good[..^1], 3 => WithoutMarker, _ => Good }));
        var reading = await ReadAsync(clock);
        Assert.Null(reading.Failure);
        Assert.Equal(Expected, reading.Response!.Context);
        Assert.Equal(4, clock.Waits);
        Assert.Equal(5, reads);
    }

    [Fact]
    public async Task ReturnsAnErrorOfTheScriptAsItsAnswer()
    {
        var clock = new WaitingClock(_ => Write(Wave(Note(EnvelopeCodec.WriteError(Expected, ErrorCode.PayloadTooLarge)))));
        var reading = await ReadAsync(clock);
        Assert.Null(reading.Failure);
        Assert.Equal(ErrorCode.PayloadTooLarge, reading.Response!.Error);
    }

    public static TheoryData<byte[]?, ErrorCode> Unusable => new()
    {
        { null, ErrorCode.OutcomeUnknown },
        { [], ErrorCode.OutcomeUnknown },
        { Good[..^1], ErrorCode.OutcomeUnknown },
        { [.. Good, 0], ErrorCode.OutcomeUnknown },
        { BuildRiff(Chunk("JUNK", new byte[ResponseFile.MaxBytes])), ErrorCode.OutcomeUnknown },
        { WithoutMarker, ErrorCode.ResponseInvalid },
        { Wave(Note(Encoding.UTF8.GetBytes(Accepted.Replace("00112233", "99112233", StringComparison.Ordinal)))), ErrorCode.ResponseInvalid },
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task HalfForeignOrOldContentIsNoSuccessAtTheDeadline(byte[]? content, ErrorCode expected)
    {
        var clock = new WaitingClock(_ => Write(content));
        var reading = await ReadAsync(clock);
        Assert.Equal(new ResponseReading(null, expected), reading);
        Assert.Equal(Limit, clock.Waits);
    }

    [Fact]
    public async Task AnAnswerAtTheDeadlineIsLate()
    {
        var late = await ReadAsync(new WaitingClock(wait => Write(wait == Limit ? Good : null)));
        Assert.Equal(new ResponseReading(null, ErrorCode.ResponseInvalid), late);
    }

    [Fact]
    public async Task AnAnswerJustBeforeTheDeadlineCounts()
    {
        var inTime = await ReadAsync(new WaitingClock(wait => Write(wait == Limit - 1 ? Good : null)));
        Assert.Null(inTime.Failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefusesWhatIsAlreadyThereBeforeTheExecution(bool isFile)
    {
        if (isFile)
            Write(Good);
        else
            Directory.CreateDirectory(workspace.ResponseFile);
        Assert.Equal(ErrorCode.Conflict,
            ResponseFile.Expect(workspace, TimeProvider.System, ResponseFile.ReadIfAssumedFinished, out var file));
        Assert.Null(file);
        Assert.False(workspace.CleanUp());
    }

    [Fact]
    public async Task AFileThatSomebodyHasOpenIsNotFinished()
    {
        FileStream? writer = null;
        var clock = new WaitingClock(wait =>
        {
            if (wait == 1)
            {
                Write(Good);
                writer = new FileStream(workspace.ResponseFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            }
            if (wait == 3)
                writer!.Dispose();
        });
        Assert.Null((await ReadAsync(clock)).Failure);
        Assert.Equal(3, clock.Waits);
    }

    [Fact]
    public async Task ALinkIsNeverFollowed()
    {
        string outside = Path.Combine(folders.Base, "outside.wav");
        await File.WriteAllBytesAsync(outside, Good);
        var clock = new WaitingClock(wait =>
        {
            if (wait == 1)
                File.CreateSymbolicLink(workspace.ResponseFile, outside);
        });
        Assert.Equal(ErrorCode.OutcomeUnknown, (await ReadAsync(clock)).Failure);
    }

    [Fact]
    public async Task AnAnswerInAnotherFolderAtTheSamePathIsNeverAccepted()
    {
        var clock = new WaitingClock(wait =>
        {
            if (wait != 1)
                return;
            folders.ReplaceTarget(byLink: false);
            Write(Good);
        });
        Assert.Equal(new ResponseReading(null, ErrorCode.OutcomeUnknown), await ReadAsync(clock));
        Assert.Equal(Limit, clock.Waits);
        Assert.Equal(Good, await File.ReadAllBytesAsync(workspace.ResponseFile));
    }

    [Fact]
    public async Task TheRuleForFinishedFilesCanBeReplaced()
    {
        var clock = new WaitingClock(_ => { });
        Assert.Null(ResponseFile.Expect(workspace, clock, _ => Good, out var file));
        Assert.Null((await file!.ReadAsync(Expected, clock.In(Limit), CancellationToken.None)).Failure);
        Assert.Equal(0, clock.Waits);
    }

    [Fact]
    public async Task StopsWaitingWhenCancelled()
    {
        Assert.Null(ResponseFile.Expect(workspace, TimeProvider.System, ResponseFile.ReadIfAssumedFinished, out var file));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => file!.ReadAsync(Expected, long.MaxValue, new CancellationToken(canceled: true)));
    }

    public void Dispose() => folders.Dispose();

    private async Task<ResponseReading> ReadAsync(WaitingClock clock)
    {
        Assert.Null(ResponseFile.Expect(workspace, clock, CountedRule, out var file));
        return await file!.ReadAsync(Expected, clock.In(Limit), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
    }

    private byte[]? CountedRule(Func<FileShare, Stream?> open)
    {
        reads++;
        return ResponseFile.ReadIfAssumedFinished(open);
    }

    private void Write(byte[]? content)
    {
        if (content is not null)
            File.WriteAllBytes(workspace.ResponseFile, content);
    }
}
