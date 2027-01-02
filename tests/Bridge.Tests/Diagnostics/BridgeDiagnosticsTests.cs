using System.Text.Json;
using WaveLab.Mcp.Bridge.Diagnostics;
using WaveLab.Mcp.Bridge.Tests.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Diagnostics;

public sealed class BridgeDiagnosticsTests
{
    [Fact]
    public void TheStatusIsTheLastKnownOneAndActivatesNothing()
    {
        var fixture = new DispatchFixture { Generation = 5 };
        var queue = fixture.Create(SessionState.Disconnected);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        var request = new StatusRequest(Guid.NewGuid());

        var report = new BridgeDiagnostics(queue, fixture, fixture).Answer(request);

        Assert.Equal(new StatusReport(request.CorrelationId, queue.Read()), report);
        Assert.Equal(TimeSpan.FromSeconds(3), report.Status.Age);
        Assert.Equal(5, report.Status.Generation);
        Assert.Empty(fixture.Started);
        Assert.Equal(0, fixture.Intents);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ErrorCode.JournalMissing)]
    public void ASessionBlockCarriesTheReasonOfTheJournal(ErrorCode? reason)
    {
        var fixture = new DispatchFixture { Block = reason };
        var request = new DiagnosticsRequest(Guid.NewGuid());

        var report = new BridgeDiagnostics(fixture.Create(SessionState.Disconnected), fixture, fixture).Answer(request);

        Assert.Equal(request.CorrelationId, report.CorrelationId);
        Assert.Equal(reason is null ? null : new BlockFinding(reason), report.SessionBlock);
        Assert.Null(report.Readiness);
        Assert.Empty(fixture.Started);
        Assert.Equal(0, fixture.Intents);
    }

    [Fact]
    public async Task TheOpenEntryOfARunningOrderIsNoBlock()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create();
        var observation = new ReadinessFinding(SessionState.Ready, fixture.Clock.GetUtcNow(), null);
        var running = queue.SubmitAsync(new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "read", JsonSerializer.SerializeToElement(1)), Guid.NewGuid());
        await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        fixture.Block = ErrorCode.PredecessorUnresolved;

        var report = new BridgeDiagnostics(queue, fixture, fixture, readReadiness: () => observation).Answer(new DiagnosticsRequest(Guid.NewGuid()));

        Assert.Null(report.SessionBlock);
        Assert.Equal(SessionState.Ready, report.Readiness?.State);
        Assert.Equal(observation.ObservedAt, report.Readiness?.ObservedAt);
        Assert.Null(report.Readiness?.WaveLabVersion);
        fixture.Release.SetResult();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ErrorCode.ProfileMismatch)]
    public void EveryCapabilityIsListedAndAMissingOneIsBlockedWithoutACode(ErrorCode? reason)
    {
        // The fixture registers "connect" only, besides a name that the diagnosis does not know.
        var fixture = new DispatchFixture { CapabilityBlock = reason };

        var report = new BridgeDiagnostics(fixture.Create(), fixture, fixture).Answer(new DiagnosticsRequest(Guid.NewGuid()));

        Assert.Equal(Enum.GetValues<CapabilityName>(), report.Capabilities.Select(finding => finding.Name));
        Assert.Equal(reason is null ? null : new BlockFinding(reason), report.Capabilities[0].Block);
        Assert.All(report.Capabilities.Skip(1), finding => Assert.Equal(new BlockFinding(null), finding.Block));
        Assert.DoesNotContain(report.Capabilities, finding => finding.Released);
    }

    [Fact]
    public void ANewTerminalReadinessObservationIncludesItsCapabilityRefusal()
    {
        var fixture = new DispatchFixture();
        var queue = fixture.Create(SessionState.Connecting);
        ReadinessFinding Observe()
        {
            // The start settles between the status and the readiness read.
            fixture.CapabilityBlock = ErrorCode.VerificationFailed;
            return new(SessionState.ReconciliationRequired, fixture.Clock.GetUtcNow(), null);
        }
        var diagnostics = new BridgeDiagnostics(queue, fixture, fixture, name => name == CapabilityName.CheckReady, Observe);
        var report = diagnostics.Answer(new DiagnosticsRequest(Guid.NewGuid()));
        Assert.Equal(SessionState.ReconciliationRequired, report.Readiness?.State);
        Assert.Equal(ErrorCode.VerificationFailed, report.Capabilities.Single(item => item.Name == CapabilityName.Connect).Block?.Reason);
    }

    [Theory]
    [InlineData(CapabilityName.Connect, null, null, true)]
    [InlineData(CapabilityName.Connect, ErrorCode.JournalMissing, null, false)]
    [InlineData(CapabilityName.Connect, null, ErrorCode.ProfileMismatch, false)]
    [InlineData(CapabilityName.RenderCopy, null, null, false)]
    public void OnlyAPermittedCapabilityWithoutAnyBlockIsReleased(CapabilityName permitted, ErrorCode? session, ErrorCode? own, bool released)
    {
        // "connect" is registered, "render_copy" is not.
        var fixture = new DispatchFixture { Block = session, CapabilityBlock = own };
        var diagnostics = new BridgeDiagnostics(fixture.Create(SessionState.Disconnected), fixture, fixture, name => name == permitted);

        var report = diagnostics.Answer(new DiagnosticsRequest(Guid.NewGuid()));

        CapabilityName[] expected = released ? [permitted] : [];
        Assert.Equal(expected, report.Capabilities.Where(finding => finding.Released).Select(finding => finding.Name));
    }
}
