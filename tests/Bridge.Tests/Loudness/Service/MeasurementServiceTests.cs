using System.Text;
using WaveLab.Mcp.Bridge.Loudness.Meter;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Loudness.Service;

public sealed class MeasurementServiceTests : IDisposable
{
    private static readonly TimeSpan RealLimit = TimeSpan.FromSeconds(10);
    private static readonly byte[] Tone = TestSignals.Tones(TestSignals.StandardRate, 2, (1, -20)).ToArray();
    private readonly MeasurementRequest request = new(Guid.NewGuid(), @"C:\Kunde\geheim.wav");
    private readonly FakeAudioFiles files = new(Tone);
    private readonly Switch control = new();
    private readonly ManualClock clock = new();
    private readonly MeasurementService service;

    public MeasurementServiceTests() => service = new MeasurementService(files, control, clock);

    public void Dispose()
    {
        files.Release();
        control.Dispose();
    }

    [Fact]
    public async Task AFileIsMeasuredAndClosed()
    {
        var recorded = new Recorded(() => files.Open("x", CancellationToken.None));

        MeasurementAnswer answer = await MeasureAsync(new MeasurementService(recorded, control, clock));

        LoudnessMeasurement expected = MeasurementResults.Describe(LoudnessMeter.Measure(new MemoryStream(Tone)));
        Assert.Equal(new MeasurementCompleted(request.CorrelationId, expected), answer);
        Assert.NotNull(expected.Integrated.Value);
        Assert.Equal(request.Path, recorded.Path);
        Assert.False(recorded.Opening!.File!.CanRead);
    }

    [Fact]
    public async Task WithoutAFolderNothingIsOpened()
    {
        control.TurnOff();

        Assert.Equal(Failed(ErrorCode.MeasurementOff), await MeasureAsync());
        Assert.Equal(0, files.Opens);
    }

    [Fact]
    public async Task ARefusedFileKeepsItsReasonAndThePlaceIsFreeAgain()
    {
        files.Refusal = new MeasurementFailure(ErrorCode.FileUnavailable, ErrorReason.InUse);
        Assert.Equal(new MeasurementFailed(request.CorrelationId, files.Refusal), await MeasureAsync());

        files.Refusal = null;
        files.Behaviour = ReadBehaviour.Fail;
        Assert.Equal(Failed(ErrorCode.FileUnavailable, ErrorReason.ReadFailed), await MeasureAsync());

        files.Behaviour = ReadBehaviour.Answer;
        Assert.IsType<MeasurementCompleted>(await MeasureAsync());
    }

    [Theory]
    [InlineData("RIFF", ErrorCode.FileInvalid, null)]
    [InlineData("FORM....AIFF", ErrorCode.FileUnsupported, ErrorReason.Container)]
    public async Task AFileThatIsNoUsableWavIsRefused(string content, ErrorCode code, ErrorReason? reason)
    {
        using var other = new FakeAudioFiles(Encoding.ASCII.GetBytes(content));

        Assert.Equal(Failed(code, reason), await MeasureAsync(new MeasurementService(other, control, clock)));
    }

    [Fact]
    public async Task AHangingReadIsAnsweredInTimeAndKeepsOnlyThisPlace()
    {
        Task<MeasurementAnswer> hanging = await StartBlockedAsync();
        clock.Advance(TimeSpan.FromSeconds(45) - TimeSpan.FromTicks(1));
        Assert.Equal(Failed(ErrorCode.MeasurementBusy), await MeasureAsync());
        Assert.False(hanging.IsCompleted);

        clock.Advance(TimeSpan.FromTicks(1));

        Assert.Equal(Failed(ErrorCode.MeasurementTimeout), await InTimeAsync(hanging));
        Assert.Equal(Failed(ErrorCode.MeasurementBusy), await MeasureAsync());
        Assert.Equal((1, 1), (files.Opens, files.Reads));
        await AssertFreeAfterReleaseAsync();
    }

    [Fact]
    public async Task TurningOffDropsARunningMeasurementAtOnce()
    {
        Task<MeasurementAnswer> running = await StartBlockedAsync();

        control.TurnOff();

        Assert.Equal(Failed(ErrorCode.MeasurementOff), await InTimeAsync(running));
        // Off comes before busy: nothing tells that a measurement is still on its way out.
        Assert.Equal(Failed(ErrorCode.MeasurementOff), await MeasureAsync());
    }

    [Fact]
    public async Task AnotherFolderDropsARunningMeasurementAtOnce()
    {
        Task<MeasurementAnswer> running = await StartBlockedAsync();

        control.ChooseAgain();

        Assert.Equal(Failed(ErrorCode.MeasurementOff), await InTimeAsync(running));
        Assert.Equal(Failed(ErrorCode.MeasurementBusy), await MeasureAsync());
        await AssertFreeAfterReleaseAsync();
    }

    [Fact]
    public async Task AResultThatArrivesWithTheSwitchOffIsDropped()
    {
        var late = new Recorded(() =>
        {
            control.TurnOff();
            return new AudioFileOpening(null, new MeasurementFailure(ErrorCode.FileUnavailable, ErrorReason.NotFound));
        });

        Assert.Equal(Failed(ErrorCode.MeasurementOff), await MeasureAsync(new MeasurementService(late, control, clock)));
    }

    [Fact]
    public async Task AStoppingBridgeGivesNoAnswer()
    {
        using var stopping = new CancellationTokenSource();
        Task<MeasurementAnswer> running = await StartBlockedAsync(stopping.Token);

        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InTimeAsync(running));
    }

    [Fact]
    public async Task AnUnexpectedErrorIsNoAnswerAndFreesThePlace()
    {
        bool broken = true;
        var access = new Recorded(() => broken ? throw new InvalidOperationException() : files.Open("x", CancellationToken.None));
        var measuring = new MeasurementService(access, control, clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => MeasureAsync(measuring));
        broken = false;

        Assert.IsType<MeasurementCompleted>(await MeasureAsync(measuring));
    }

    [Fact]
    public async Task NoAnswerContainsThePath()
    {
        var answers = new List<MeasurementAnswer> { await MeasureAsync() };
        files.Behaviour = ReadBehaviour.Fail;
        answers.Add(await MeasureAsync());
        files.Refusal = new MeasurementFailure(ErrorCode.PathNotAllowed, null);
        answers.Add(await MeasureAsync());
        control.TurnOff();
        answers.Add(await MeasureAsync());

        Assert.All(answers, answer =>
        {
            Assert.True(BridgeMessageCodec.TryEncode(answer, out byte[] payload));
            Assert.DoesNotContain("geheim", Encoding.UTF8.GetString(payload), StringComparison.OrdinalIgnoreCase);
        });
    }

    private MeasurementFailed Failed(ErrorCode code, ErrorReason? reason = null) => new(request.CorrelationId, new MeasurementFailure(code, reason));

    private Task<MeasurementAnswer> MeasureAsync(MeasurementService? other = null) =>
        InTimeAsync((other ?? service).MeasureAsync(request, CancellationToken.None));

    /// <summary>A broken deadline fails the test instead of hanging it.</summary>
    private static Task<MeasurementAnswer> InTimeAsync(Task<MeasurementAnswer> answer) => answer.WaitAsync(RealLimit);

    private async Task<Task<MeasurementAnswer>> StartBlockedAsync(CancellationToken stopping = default)
    {
        files.Behaviour = ReadBehaviour.Block;
        Task<MeasurementAnswer> running = service.MeasureAsync(request, stopping);
        await WaitUntilAsync(() => Task.FromResult(files.Reads == 1));
        return running;
    }

    private async Task AssertFreeAfterReleaseAsync()
    {
        files.Release();
        await WaitUntilAsync(async () => await MeasureAsync() is MeasurementCompleted);
    }

    /// <summary>Real time on purpose: the reading thread is a real one.</summary>
    private static async Task WaitUntilAsync(Func<Task<bool>> reached)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (!await reached())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < RealLimit, "Not reached in time.");
            await Task.Delay(10);
        }
    }

    private sealed class Switch : IMeasurementSwitch, IDisposable
    {
        private CancellationTokenSource source = new();

        CancellationToken IMeasurementSwitch.Selection => source.Token;

        public void TurnOff() => source.Cancel();

        public void ChooseAgain()
        {
            CancellationTokenSource old = source;
            source = new CancellationTokenSource();
            old.Cancel();
            old.Dispose();
        }

        public void Dispose() => source.Dispose();
    }

    private sealed class Recorded(Func<AudioFileOpening> open) : IAudioFileAccess
    {
        public string? Path { get; private set; }

        public AudioFileOpening? Opening { get; private set; }

        public AudioFileOpening Open(string path, CancellationToken cancellationToken)
        {
            Path = path;
            return Opening = open();
        }
    }
}
