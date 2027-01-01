using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Bridge.Tests.Loudness.Signals;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class MessageDispatchTests : IDisposable
{
    private static readonly byte[] Tone = TestSignals.Tones(TestSignals.StandardRate, 2, (1, -20)).ToArray();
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
    public async Task WithoutAChosenFolderMeasuringIsOffAndNotReleased()
    {
        var host = fixture.Start();
        var client = Begin();
        var request = new MeasurementRequest(Guid.NewGuid(), "x");

        Assert.Equal(new MeasurementFailed(request.CorrelationId, new MeasurementFailure(ErrorCode.MeasurementOff, null)),
            await fixture.SendAsync(client, request));
        Assert.Equal(new CapabilityFinding(CapabilityName.MeasureLoudness, new BlockFinding(ErrorCode.MeasurementOff), false), await FindMeasuringAsync());
        await host.StopAsync();
    }

    [Fact]
    public async Task ABlockedSessionMeasuresWithoutQueueAndJournal()
    {
        using var files = new FakeAudioFiles(Tone);
        var host = StartWith(files);

        var answer = await fixture.SendAsync(Begin(), new MeasurementRequest(Guid.NewGuid(), "x"));

        Assert.NotNull(Assert.IsType<MeasurementCompleted>(answer).Result.Integrated.Value);
        Assert.Equal(new CapabilityFinding(CapabilityName.MeasureLoudness, null, true), await FindMeasuringAsync());
        Assert.Equal(1, files.Opens);
        Assert.Equal(0, fixture.Handoffs);
        Assert.Equal(BlockScope.Session, host.Read().Status.Block);
        Assert.Null(host.Read().LastFailure);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
        await host.StopAsync();
    }

    [Fact]
    public async Task AnEndedClientTakesItsMeasurementWithIt()
    {
        using var files = new FakeAudioFiles(Tone) { Behaviour = ReadBehaviour.Block };
        var host = StartWith(files);
        var (leaving, staying) = (Begin(), Begin());
        var running = fixture.SendAsync(leaving, new MeasurementRequest(Guid.NewGuid(), "x"));
        await HostFixture.UntilAsync(() => files.Reads == 1);

        // Another client neither waits for it nor ends it.
        Assert.IsType<StatusReport>(await fixture.SendAsync(staying, new StatusRequest(Guid.NewGuid())));
        Assert.Equal(ErrorCode.MeasurementBusy, await MeasureAndFailAsync(staying));
        Assert.False(running.IsCompleted);

        fixture.Reports.Ended(leaving);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        files.Behaviour = ReadBehaviour.Answer;
        files.Release();
        using var limit = new CancellationTokenSource(HostFixture.Limit);
        while (await fixture.SendAsync(staying, new MeasurementRequest(Guid.NewGuid(), "x")) is not MeasurementCompleted)
            await Task.Delay(10, limit.Token);
        await host.StopAsync();
    }

    [Fact]
    public async Task AMessageThatIsNoRequestIsRefused()
    {
        var host = fixture.Start();

        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.SendAsync(Guid.NewGuid(), new Hello()));
        await host.StopAsync();
    }

    private BridgeHost StartWith(FakeAudioFiles files) => new(fixture.Parts() with { AudioFiles = files, Measuring = new Chosen() });

    private Guid Begin()
    {
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        return connection;
    }

    private async Task<ErrorCode> MeasureAndFailAsync(Guid connection) =>
        Assert.IsType<MeasurementFailed>(await fixture.SendAsync(connection, new MeasurementRequest(Guid.NewGuid(), "x"))).Failure.Code;

    private async Task<CapabilityFinding> FindMeasuringAsync() =>
        Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(Guid.NewGuid(), new DiagnosticsRequest(Guid.NewGuid())))
            .Capabilities.Single(finding => finding.Name == CapabilityName.MeasureLoudness);

    private sealed class Chosen : IMeasurementSwitch
    {
        CancellationToken IMeasurementSwitch.Selection => CancellationToken.None;
    }
}
