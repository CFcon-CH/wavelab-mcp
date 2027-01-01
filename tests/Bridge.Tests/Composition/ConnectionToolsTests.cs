using System.Text.Json;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Bridge.Tests.Composition;

public sealed class ConnectionToolsTests
{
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
    public async Task ActivationFailureDoesNotCloseTheIntentAsHarmless(int result, ErrorCode reason)
    {
        using var fixture = new HostFixture();
        await fixture.SetUpAsync();
        var platform = new Platform(new(result, false, new(CallStage.Activation, CallPosition.Unknown, false, false)));
        var parts = ConnectionTools.Register(fixture.Parts() with { Capabilities = new CapabilityRegistry() }, null,
            platform, () => throw new InvalidOperationException("No reached process"));
        var host = new BridgeHost(parts);
        var connection = Guid.NewGuid();
        fixture.Reports.Began(connection);
        try
        {
            Assert.Equal("connecting", State(await fixture.SendAsync(connection, Request(true))));
            await HostFixture.UntilAsync(() => host.Read() is { Status.State: SessionState.ReconciliationRequired, Queue.Running: null });
            Assert.Equal(reason, Assert.Single(host.Read().Open).Error);
            var report = Assert.IsType<DiagnosticsReport>(await fixture.SendAsync(connection, new DiagnosticsRequest(Guid.NewGuid())));
            Assert.True(Assert.Single(report.Capabilities, item => item.Name == CapabilityName.CheckReady).Released);
            Assert.False(Assert.Single(report.Capabilities, item => item.Name == CapabilityName.Connect).Released);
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

    private static string? State(BridgeMessage message) => Assert.IsType<OrderCompleted>(message).Data.GetProperty("state").GetString();

    private static OrderRequest Request(bool allowed) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "connect", JsonSerializer.SerializeToElement(new { allow_start = allowed }));

    private sealed class Platform(PlatformReply activation) : IPlatformAccess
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
            return Task.FromResult(new PlatformReply(PlatformErrors.Success, true, default));
        }

        public Task<PlatformReply> ExecuteAsync(Order order) => throw new NotSupportedException();
    }
}