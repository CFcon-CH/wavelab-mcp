using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.TestDoubles.Fakes;
using WaveLab.Mcp.Transport.Client;

namespace WaveLab.Mcp.Transport.Tests.Client;

public sealed class ConnectionAttemptsTests
{
    private static readonly ConnectionFailure NotRunning = ConnectionErrors.BeforeFirstOrder(ConnectionFinding.NoListener);

    [Fact]
    public async Task OnlyAnExpressRequestStartsAnotherBoundedSeries()
    {
        var delays = new List<TimeSpan>();
        var runner = new Runner(new ManualClock(), (delay, _) => { delays.Add(delay); return Task.CompletedTask; });
        int attempts = 0;
        Task<(string?, ConnectionFailure?)> Fail(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            attempts++;
            return Task.FromResult<(string?, ConnectionFailure?)>((null, NotRunning));
        }
        Assert.Equal(0, attempts);
        Assert.Equal((null, NotRunning), (await runner.RunAsync(Fail))!.Value);
        Assert.Equal(5, attempts);
        Assert.Equal(new double[] { 0.5, 1, 2, 4 }, delays.Select(delay => delay.TotalSeconds));
        Assert.Equal((null, NotRunning), (await runner.RunAsync(Fail))!.Value);
        Assert.Equal(10, attempts);
        Assert.Equal(8, delays.Count);
    }

    [Fact]
    public async Task ConcurrentRequestsDoNotStartOrEnqueueAnotherSeries()
    {
        var runner = new Runner(new ManualClock(), NeverDelay);
        var finish = new TaskCompletionSource<(string?, ConnectionFailure?)>();
        int calls = 0;
        Task<(string?, ConnectionFailure?)> Connect(CancellationToken _)
        {
            calls++;
            return finish.Task;
        }
        var pending = runner.RunAsync(Connect);
        Assert.Null(await runner.RunAsync(Connect));
        Assert.Null(await runner.RunAsync(Connect));
        finish.SetResult(("bridge", null));
        Assert.Equal(("bridge", null), (await pending)!.Value);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(ConnectionFinding.ForeignListener)]
    [InlineData(ConnectionFinding.CredentialRejected)]
    [InlineData(ConnectionFinding.VersionMismatch)]
    public async Task TerminalFailureDoesNotScheduleADelay(ConnectionFinding finding)
    {
        var runner = new Runner(new ManualClock(), NeverDelay);
        var failure = ConnectionErrors.BeforeFirstOrder(finding);
        Assert.Equal((null, failure), (await runner.RunAsync(_ => Task.FromResult<(string?, ConnectionFailure?)>((null, failure))))!.Value);
    }

    [Fact]
    public async Task AttemptDeadlineIsThreeSecondsAndReportsAnIncompleteCheck()
    {
        var clock = new ManualClock();
        var runner = new Runner(clock, (_, _) => Task.CompletedTask);
        int calls = 0;
        CancellationToken first = default;
        var pending = runner.RunAsync(async token =>
        {
            if (++calls == 2)
                return ("bridge", null);
            first = token;
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("Attempt was not cancelled");
        });
        clock.Advance(TimeSpan.FromMilliseconds(2999));
        Assert.True(first.CanBeCanceled);
        Assert.False(first.IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(first.IsCancellationRequested);
        Assert.Equal(("bridge", null), (await pending.WaitAsync(TimeSpan.FromSeconds(5)))!.Value);
        Assert.Equal(2, calls);
    }

    private static Task NeverDelay(TimeSpan _, CancellationToken __) =>
        throw new InvalidOperationException("Unexpected reconnect delay");

    private sealed class Runner(TimeProvider clock, Func<TimeSpan, CancellationToken, Task> delay)
    {
        private readonly ConnectionAttempts instance = new(clock, delay);

        public Task<(string?, ConnectionFailure?)?> RunAsync(Func<CancellationToken, Task<(string?, ConnectionFailure?)>> connect) =>
            instance.RunAsync(connect, CancellationToken.None);
    }
}
