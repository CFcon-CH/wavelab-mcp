using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class ConnectionToolsTests
{
    [Theory]
    [InlineData("connect", "[]", ErrorCode.InvalidArguments)]
    [InlineData("connect", "{\"other\":true}", ErrorCode.InvalidArguments)]
    [InlineData("connect", "{\"allow_start\":\"true\"}", ErrorCode.InvalidArguments)]
    [InlineData("connect", "{\"allow_start\":true}", ErrorCode.ProfileMismatch)]
    [InlineData("check_ready", "{}", ErrorCode.NotDispatched)]
    public void AdmissionOnlyInspectsCachedPolicyAndTheShapeOfTheRequest(string capability, string json, ErrorCode expected)
    {
        using var fixture = new HostFixture();
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            null, () => throw new InvalidOperationException("Not an admission operation"));
        using var arguments = JsonDocument.Parse(json);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, capability, EffectClass.None, arguments.RootElement);
        Assert.Equal(expected, parts.Permission.Check(order));
        Assert.False(parts.Permits!(CapabilityName.Connect));
    }

    [Fact]
    public async Task StartPermissionAlsoAppliesToTheCachedReadyAnswer()
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default));
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            platform, () => new Version(1, 2));
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(false))));
            Assert.Equal(ErrorCode.InvalidArguments, HostFixture.CodeOf(await fixture.OrderAsync(connection, "connect")));
            Assert.Equal(0, platform.Activations);
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read().Status.State == SessionState.Ready);
            Assert.Equal(ErrorCode.StartForbidden, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(false))));
            Assert.Equal("ready", State(await fixture.SendAsync(connection, Request(true))));
            Assert.Equal(1, platform.Activations);
            Assert.Equal(1, platform.Checks);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData(PlatformErrors.ClassNotRegistered, ErrorCode.OutcomeUnknown)]
    [InlineData(PlatformErrors.AccessDenied, ErrorCode.AccessDenied)]
    [InlineData(PlatformErrors.Success, ErrorCode.OutcomeUnknown)]
    public async Task ActivationFailureDoesNotCloseTheIntentAsHarmless(int result, ErrorCode reason)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        // Even without an earlier effect, the failed activation itself could have started a process.
        var platform = new Platform(new(result, false, new(CallStage.Activation, CallPosition.First, false, true)));
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            platform, () => throw new InvalidOperationException("No reached process"));
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read() is { Status.State: SessionState.ReconciliationRequired, Queue.Running: null });
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            Assert.True(Assert.Single(report.Capabilities, item => item.Name == CapabilityName.CheckReady).Released);
            var connect = Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect);
            Assert.False(connect.Released);
            Assert.Equal(reason, Assert.IsType<BlockFinding>(connect.Block).Reason);
            Assert.Null(report.Readiness!.WaveLabVersion);
            Assert.Equal(ErrorCode.PredecessorUnresolved, HostFixture.CodeOf(await fixture.SendAsync(connection, Request(true))));
            Assert.Equal(1, platform.Activations);
            Assert.Equal(0, platform.Checks);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoReadinessOrAReadyReplyAtTheDeadlineCannotCloseTheIntent(bool lateReady)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(PlatformErrors.Success, true, default), () =>
        {
            if (lateReady)
                fixture.Clock.Advance(DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
            return new PlatformReply(PlatformErrors.Success, lateReady, default);
        });
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            platform, () => new Version(1, 2));
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.False(parts.Permits!(CapabilityName.MontageOverview));
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read() is { Status.State: SessionState.ReconciliationRequired, Queue.Running: null });
            Assert.Equal(ErrorCode.OutcomeUnknown, Assert.Single(host.Read().Open).Error);
            Assert.Equal(1, platform.Checks);
            Assert.Null(parts.ReadReadiness!()!.WaveLabVersion);
        }
        finally
        {
            fixture.Reports.Ended(connection);
            await host.StopAsync();
        }
    }

    private static string? State(BridgeMessage message) => Assert.IsType<OrderCompleted>(message).Data.GetProperty("state").GetString();

    private static OrderRequest Request(bool allowed) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "connect", JsonSerializer.SerializeToElement(new { allow_start = allowed }));

    private sealed class Platform(PlatformReply activation, Func<PlatformReply>? ready = null) : IPlatformAccess
    {
        public int Activations { get; private set; }
        public int Checks { get; private set; }

        public Task<PlatformReply> ActivateAsync()
        {
            Activations++;
            return Task.FromResult(activation);
        }

        public Task<PlatformReply> CheckReadyAsync()
        {
            Checks++;
            return Task.FromResult(ready?.Invoke() ?? new PlatformReply(PlatformErrors.Success, true, default));
        }

        public Task<PlatformReply> ExecuteAsync(Order order) => throw new NotSupportedException();
    }
}