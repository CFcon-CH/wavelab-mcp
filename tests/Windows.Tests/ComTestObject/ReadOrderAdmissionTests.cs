using System.Diagnostics;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Tests.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class ReadOrderTests
{
    [Fact]
    public async Task ASessionWithoutProcessEvidenceCannotUseTheFactory()
    {
        int creates = 0;
        using var host = new StaComHost(() => new PlainSession(), new ManualTimeProvider(), Limit, _ =>
        {
            creates++;
            throw new InvalidOperationException("Factory must not be called.");
        });
        Assert.True((await host.ActivateAsync().WaitAsync(Watchdog)).Value);
        host.BindCarrierRead(Request, Input);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Equal(0, creates);
    }

    private sealed class PlainSession : IComSession
    {
        public bool CheckReady() => true;
        public void Dispose() { }
    }

    [Fact]
    public async Task AbsoluteDeadlineFencesTheNextStepEvenIfTheTimerHasNotRun()
    {
        using var process = Process.GetCurrentProcess();
        var fixture = new ReadFixture(process, "ok");
        using StaComHost host = fixture.Host;
        await fixture.ReadyAsync();
        fixture.BeforeCreate = _ => fixture.Clock.Advance(Limit, fire: false);
        host.BindCarrierRead(Request, Input);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        fixture.AssertCounts(1, 0);
    }

    [Theory]
    [InlineData("no-factory", 0, 1)]
    [InlineData("no-held-process", 0, 1)]
    [InlineData("not-ready-first", 0, 2)]
    [InlineData("not-ready-second", 1, 3)]
    public async Task RefusesBeforeDispatchWhenCreationIsNotAuthorized(string scenario, int creates, int readyCalls)
    {
        using var process = Process.GetCurrentProcess();
        var fixture = new ReadFixture(process, scenario, supplyFactory: scenario != "no-factory");
        using StaComHost host = fixture.Host;
        await fixture.ReadyAsync();
        host.BindCarrierRead(Request, Input);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        fixture.AssertCounts(creates, 0);
        Assert.Equal(readyCalls, fixture.ReadinessCalls);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
    }

    [Theory]
    [InlineData("before-first", ErrorCode.NotDispatched, 0, 0)]
    [InlineData("after-first-create", ErrorCode.NotDispatched, 1, 0)]
    [InlineData("after-script", ErrorCode.OutcomeUnknown, 2, 1)]
    [InlineData("after-open", ErrorCode.OutcomeUnknown, 2, 2)]
    public async Task ASignalledHeldProcessStopsTheSequence(string boundary, ErrorCode expected, int creates, int calls)
    {
        using var process = ChildRoles.StartIdle();
        bool ended = false;
        void EndOnce()
        {
            if (ended)
                return;
            ended = true;
            process.StandardInput.Close();
            if (process.WaitForExit((int)Watchdog.TotalMilliseconds))
                return;
            process.Kill();
            process.WaitForExit((int)Watchdog.TotalMilliseconds);
            throw new TimeoutException("Registration-free probe child did not exit.");
        }

        try
        {
            // Process.Start may return before the fixture image's main module is observable.
            Assert.Equal("idle-ready", await process.StandardOutput.ReadLineAsync().WaitAsync(Watchdog));
            var fixture = new ReadFixture(process, "ok");
            using StaComHost host = fixture.Host;
            await fixture.ReadyAsync();
            if (boundary == "before-first")
                EndOnce();
            if (boundary == "after-first-create")
                fixture.BeforeCreate = _ => EndOnce();
            if (boundary == "after-script")
                fixture.OnExecute = EndOnce;
            if (boundary == "after-open")
                fixture.OnCall = call =>
                {
                    if (call.StartsWith("open:", StringComparison.Ordinal))
                        EndOnce();
                };
            host.BindCarrierRead(Request, Input);
            Assert.Equal(expected, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
            host.Dispose();
            await host.Completion.WaitAsync(Watchdog);
            fixture.AssertCounts(creates, calls);
            Assert.True(process.HasExited);
        }
        finally { EndOnce(); }
    }
}
