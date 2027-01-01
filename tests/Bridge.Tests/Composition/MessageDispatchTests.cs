using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class MessageDispatchTests : IDisposable
{
    private readonly HostFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public async Task StatusIsAnsweredWithoutTheQueueAndShowsOnlyTheScopeOfTheBlock()
    {
        var host = fixture.Start();
        var request = new StatusRequest(Guid.NewGuid());

        var report = Assert.IsType<StatusReport>(await fixture.SendAsync(Guid.NewGuid(), request));

        Assert.Equal(request.CorrelationId, report.CorrelationId);
        Assert.Equal(BlockScope.Session, report.Status.Block);
        await host.StopAsync();
    }

    [Fact]
    public async Task SilentClientsCountFromTheirBeginToTheirEnd()
    {
        var host = fixture.Start();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        fixture.Reports.Began(first);
        fixture.Reports.Began(second);
        Assert.Equal(2, host.Read().Connections);
        fixture.Reports.Ended(first);
        Assert.Equal(1, host.Read().Connections);
        await host.StopAsync();
    }

    [Fact]
    public async Task LastFailureKeepsCodeAndTime()
    {
        await fixture.SetUpAsync();
        var host = fixture.Start();
        var client = await fixture.ConnectAsync(host);
        Assert.Null(host.Read().LastFailure);

        await fixture.OrderAsync(client, "unknown");

        Assert.Equal(new LastFailure(ErrorCode.InvalidArguments, fixture.Clock.GetUtcNow()), host.Read().LastFailure);
        await host.StopAsync();
    }

    [Fact]
    public async Task EndedClientLosesItsWaitingOrderAndItsResultAppearsOnlyInTheApp()
    {
        await fixture.SetUpAsync();
        var host = fixture.Start();
        var client = await fixture.ConnectAsync(host);
        var running = fixture.OrderAsync(client, "read");
        await HostFixture.UntilAsync(() => fixture.Handoffs == 1);
        var waiting = fixture.OrderAsync(client, "read");

        fixture.Reports.Ended(client);
        fixture.Release.SetResult();

        Assert.Equal(ErrorCode.NotDispatched, HostFixture.CodeOf(await waiting));
        Assert.Equal(ErrorCode.ResultNotAvailable, HostFixture.CodeOf(await running));
        var shown = host.Read();
        Assert.Contains(shown.Queue.Detached, done => done is { Capability: "read", Error: null });
        Assert.Null(shown.LastFailure);
        Assert.Equal(1, fixture.Handoffs);
        await host.StopAsync();
    }

    [Fact]
    public async Task DiagnosisNamesTheReasonOfTheBlockAndUsesTheCapabilitiesOfTheBridge()
    {
        var host = fixture.Start();
        var request = new DiagnosticsRequest(Guid.NewGuid());

        var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(Guid.NewGuid(), request));

        Assert.Equal(request.CorrelationId, report.CorrelationId);
        Assert.Equal(new BlockFinding(ErrorCode.InstallationUnproven), report.SessionBlock);
        Assert.Equal(Enum.GetValues<CapabilityName>(), report.Capabilities.Select(finding => finding.Name));
        await host.StopAsync();
    }

    [Fact]
    public async Task AMessageThatIsNoRequestIsRefused()
    {
        var host = fixture.Start();

        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.SendAsync(Guid.NewGuid(), new Hello()));
        await host.StopAsync();
    }
}
