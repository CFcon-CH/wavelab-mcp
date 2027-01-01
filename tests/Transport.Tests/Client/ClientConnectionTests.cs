using System.Reflection;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Transport.Client;
using WaveLab.Mcp.Transport.Wire;

namespace WaveLab.Mcp.Transport.Tests.Client;

public sealed class ClientConnectionTests
{
    [Fact]
    public async Task CancellationBeforeSendingStatusDoesNotCloseOrWriteToIdleConnection()
    {
        var request = new StatusRequest(Guid.NewGuid());
        using var stream = new Transcript(await FramesAsync(Report(request)));
        using var connection = Connect(stream);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.RequestStatusAsync(request, canceled.Token));
        Assert.Empty(stream.Written);
        Assert.Equal((Report(request), null), await connection.RequestStatusAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task ConcurrentStatusCallsUseSeparateCorrelationsAndOrdersNeverEnterTheirExchange()
    {
        var first = new StatusRequest(Guid.NewGuid());
        var canceled = new StatusRequest(Guid.NewGuid());
        var next = new StatusRequest(Guid.NewGuid());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stream = new Transcript(await FramesAsync(Report(first), Report(next)),
            beforeFirstPayload: token => release.Task.WaitAsync(token));
        using var connection = Connect(stream);
        using var queued = new CancellationTokenSource();
        Task<(StatusReport?, ConnectionFailure?)> started = connection.RequestStatusAsync(first, CancellationToken.None);
        var waiting = connection.RequestStatusAsync(canceled, queued.Token);
        var second = connection.RequestStatusAsync(next, CancellationToken.None);
        try
        {
            Assert.False(waiting.IsCompleted);
            Assert.False(second.IsCompleted);
            var order = Request(0);
            Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.NotDispatched),
                await connection.SendOrderAsync(order, CancellationToken.None));
            await queued.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            Assert.Equal(sizeof(uint), stream.Written.Length);
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.Equal((Report(first), null), await started);
        Assert.Equal((Report(next), null), await second);
        using var writes = new MemoryStream(stream.Written);
        Assert.Equal(first, BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(writes, CancellationToken.None)).Message);
        Assert.Equal(next, BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(writes, CancellationToken.None)).Message);
        Assert.Equal(writes.Length, writes.Position);
    }

    [Theory]
    [InlineData("wrong correlation", ConnectionFinding.InvalidReply)]
    [InlineData("wrong type", ConnectionFinding.InvalidReply)]
    [InlineData("bad frame", ConnectionFinding.InvalidReply)]
    [InlineData("eof", ConnectionFinding.ClosedEarly)]
    [InlineData("deadline", ConnectionFinding.SilentUntilDeadline)]
    public async Task FailedStatusNeverReportsUnknownOrderOutcomeAndRetiresTheStream(string fixture, ConnectionFinding expected)
    {
        var request = new StatusRequest(Guid.NewGuid());
        byte[] reply = fixture switch
        {
            "wrong correlation" => await FramesAsync(Report(new StatusRequest(Guid.NewGuid()))),
            "wrong type" => await FramesAsync(new Hello()),
            "bad frame" => new byte[sizeof(uint)],
            _ => [],
        };
        using var deadline = new CancellationTokenSource();
        using var stream = new Transcript(reply, fixture == "deadline" ? deadline.Cancel : null);
        using var connection = Connect(stream);
        Assert.Equal((null, ConnectionErrors.BeforeFirstOrder(expected)), await connection.RequestStatusAsync(request, deadline.Token));
        Assert.Equal((null, ConnectionErrors.BeforeFirstOrder(ConnectionFinding.ClosedEarly)),
            await connection.RequestStatusAsync(request, CancellationToken.None));
        using var writes = new MemoryStream(stream.Written);
        Assert.Equal(request, BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(writes, CancellationToken.None)).Message);
        Assert.Equal(writes.Length, writes.Position);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyACorrelatedDiagnosisIsReported(bool matching)
    {
        var request = new DiagnosticsRequest(Guid.NewGuid());
        var answer = new DiagnosticsReport(matching ? request.CorrelationId : Guid.NewGuid(), new BlockFinding(ErrorCode.JournalMissing), []);
        using var stream = new Transcript(await FramesAsync(answer));
        using var connection = Connect(stream);
        var (report, failure) = await connection.RequestDiagnosticsAsync(request, CancellationToken.None);
        Assert.Equal(matching ? ErrorCode.JournalMissing : null, report?.SessionBlock?.Reason);
        Assert.Equal(matching ? null : ConnectionErrors.BeforeFirstOrder(ConnectionFinding.InvalidReply), failure);
        using var writes = new MemoryStream(stream.Written);
        Assert.Equal(request, BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(writes, CancellationToken.None)).Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MeasurementReturnsTheCorrelatedCompletionOrFailure(bool completed)
    {
        var request = new MeasurementRequest(Guid.NewGuid(), "fixture.wav");
        var level = new LoudnessReading(-23, null);
        MeasurementAnswer reply = completed
            ? new MeasurementCompleted(request.CorrelationId,
                new(level, level, level, level, level, TimeSpan.FromSeconds(3), 48000, 2, SampleFormat.Pcm24, "test"))
            : new MeasurementFailed(request.CorrelationId, new(ErrorCode.MeasurementOff, null));
        using var stream = new Transcript(await FramesAsync(reply));
        using var connection = Connect(stream);
        Assert.Equal(reply, await connection.SendMeasurementAsync(request, CancellationToken.None));
        await AssertSingleRequestAsync(stream, request);
    }

    [Theory]
    [InlineData("eof")]
    [InlineData("wrong correlation")]
    [InlineData("wrong type")]
    [InlineData("deadline")]
    public async Task LostMeasurementAnswerRetiresTheStreamWithoutResending(string fixture)
    {
        var request = new MeasurementRequest(Guid.NewGuid(), "fixture.wav");
        byte[] reply = fixture switch
        {
            "wrong correlation" => await FramesAsync(new MeasurementFailed(Guid.NewGuid(), new(ErrorCode.MeasurementOff, null))),
            "wrong type" => await FramesAsync(Report(new StatusRequest(request.CorrelationId))),
            _ => [],
        };
        using var deadline = new CancellationTokenSource();
        using var stream = new Transcript(reply, fixture == "deadline" ? deadline.Cancel : null);
        using var connection = Connect(stream);
        var disconnected = new MeasurementFailed(request.CorrelationId, new(ErrorCode.Disconnected, null));
        Assert.Equal(disconnected, await connection.SendMeasurementAsync(request, deadline.Token));
        Assert.Equal(disconnected, await connection.SendMeasurementAsync(request, CancellationToken.None));
        await AssertSingleRequestAsync(stream, request);
    }

    [Fact]
    public async Task OversizedMeasurementIsRefusedLocallyWithoutWriting()
    {
        using var stream = new Transcript([]);
        using var connection = Connect(stream);
        var request = new MeasurementRequest(Guid.NewGuid(), new string('p', BridgeProtocol.MaxMessageBytes));
        Assert.Equal(new MeasurementFailed(request.CorrelationId, new(ErrorCode.InvalidArguments, null)),
            await connection.SendMeasurementAsync(request, CancellationToken.None));
        Assert.Empty(stream.Written);
    }

    [Fact]
    public async Task MeasurementCanceledWhileWaitingForTheStreamDoesNotWrite()
    {
        var first = new StatusRequest(Guid.NewGuid());
        var request = new MeasurementRequest(Guid.NewGuid(), "fixture.wav");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stream = new Transcript(await FramesAsync(Report(first)), beforeFirstPayload: token => release.Task.WaitAsync(token));
        using var connection = Connect(stream);
        using var canceled = new CancellationTokenSource();
        var status = connection.RequestStatusAsync(first, CancellationToken.None);
        try
        {
            var waiting = connection.SendMeasurementAsync(request, canceled.Token);
            Assert.False(waiting.IsCompleted);
            await canceled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.Equal((Report(first), null), await status);
        await AssertSingleRequestAsync(stream, first);
    }

    private static async Task AssertSingleRequestAsync(Transcript stream, BridgeMessage request)
    {
        using var writes = new MemoryStream(stream.Written);
        Assert.Equal(request, BridgeMessageCodec.Decode(await TransportFrame.ReadAsync(writes, CancellationToken.None)).Message);
        Assert.Equal(writes.Length, writes.Position);
    }

    private static StatusReport Report(StatusRequest request) => new(request.CorrelationId,
        new SessionStatus(SessionState.Disconnected, TimeSpan.Zero, 0, 0, BlockScope.None, new("test", "synthetic")));

    private static async Task<byte[]> FramesAsync(params BridgeMessage[] replies)
    {
        using var wire = new MemoryStream();
        foreach (BridgeMessage reply in replies)
        {
            Assert.True(BridgeMessageCodec.TryEncode(reply, out byte[] payload));
            await TransportFrame.WriteAsync(wire, payload, CancellationToken.None);
        }
        return wire.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyACorrelatedReplyConfirmsTheOrder(bool matching)
    {
        var id = Guid.NewGuid();
        JsonElement document = JsonSerializer.SerializeToElement(new { count = 1 });
        var request = new OrderRequest(id, Guid.NewGuid(), "synthetic", document);
        using var incoming = new MemoryStream();
        Assert.True(BridgeMessageCodec.TryEncode(new OrderCompleted(matching ? id : Guid.NewGuid(), document), out byte[] answer));
        await TransportFrame.WriteAsync(incoming, answer, CancellationToken.None);
        using var stream = new Transcript(incoming.ToArray());

        using var connection = Connect(stream);
        var result = await connection.SendOrderAsync(request, CancellationToken.None);
        if (matching)
            Assert.Equal(id, Assert.IsType<OrderCompleted>(result).CorrelationId);
        else
            Assert.Equal(new OrderFailed(id, ErrorCode.OutcomeUnknown), result);
        using var outbound = new MemoryStream(stream.Written);
        var sent = Assert.IsType<OrderRequest>(BridgeMessageCodec.Decode(
            await TransportFrame.ReadAsync(outbound, CancellationToken.None)).Message);
        Assert.Equal(id, sent.CorrelationId);
        Assert.Equal(outbound.Length, outbound.Position);
    }

    [Fact]
    public async Task LostReplyClosesTheStreamAndDoesNotResendTheOrder()
    {
        using var stream = new Transcript([]);
        using var connection = Connect(stream);
        var order = Request(0);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.OutcomeUnknown), await connection.SendOrderAsync(order, CancellationToken.None));
        int firstWrite = stream.Written.Length;
        Assert.True(firstWrite > 0);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.NotDispatched), await connection.SendOrderAsync(order, CancellationToken.None));
        Assert.Equal(firstWrite, stream.Written.Length);
    }

    [Fact]
    public async Task OversizedOrderIsLocallyRefusedWithoutWritingItsHeader()
    {
        using var stream = new Transcript([]);
        using var connection = Connect(stream);
        var order = Request(BridgeProtocol.MaxMessageBytes);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.PayloadTooLarge), await connection.SendOrderAsync(order, CancellationToken.None));
        Assert.Empty(stream.Written);
    }

    [Fact]
    public async Task CancellationAfterWriteDoesNotReleaseAnUnknownOrderForRetry()
    {
        using var sent = new CancellationTokenSource();
        using var stream = new Transcript([], sent.Cancel);
        using var connection = Connect(stream);
        var order = Request(0);
        Assert.Equal(new OrderFailed(order.CorrelationId, ErrorCode.OutcomeUnknown), await connection.SendOrderAsync(order, sent.Token));
        Assert.True(sent.IsCancellationRequested);
        Assert.True(stream.Written.Length > sizeof(uint));
    }

    [Fact]
    public async Task ASecondOrderCannotWriteIntoAnUnfinishedExchange()
    {
        using var stream = new GatedStream();
        using var connection = Connect(stream);
        var first = Request(0);
        var other = Request(0);
        var pending = connection.SendOrderAsync(first, CancellationToken.None);
        Assert.Equal(1, stream.Writes);
        try
        {
            Assert.Equal(new OrderFailed(other.CorrelationId, ErrorCode.NotDispatched),
                await connection.SendOrderAsync(other, CancellationToken.None));
            Assert.Equal(1, stream.Writes);
        }
        finally
        {
            stream.Resume.TrySetResult();
        }
        Assert.Equal(new OrderFailed(first.CorrelationId, ErrorCode.OutcomeUnknown), await pending);
        Assert.Equal(2, stream.Writes);
    }

    private sealed class GatedStream : MemoryStream
    {
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Writes { get; private set; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes++;
            await Resume.Task.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    private static OrderRequest Request(int length) => new(Guid.NewGuid(), Guid.NewGuid(), "synthetic",
        JsonSerializer.SerializeToElement(new string('s', length)));

    private static ClientConnection Connect(Stream stream)
    {
        var constructor = typeof(ClientConnection).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(Stream), typeof(Guid)], null);
        return Assert.IsType<ClientConnection>(constructor!.Invoke([stream, Guid.NewGuid()]));
    }

    private sealed class Transcript(byte[] bytes, Action? afterPayload = null, Func<CancellationToken, Task>? beforeFirstPayload = null) : MemoryStream(bytes)
    {
        private readonly MemoryStream output = new();
        public byte[] Written => output.ToArray();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await output.WriteAsync(buffer, cancellationToken);
            if (output.Length == sizeof(uint) && beforeFirstPayload is not null)
                await beforeFirstPayload(cancellationToken);
            if (output.Length > sizeof(uint))
                afterPayload?.Invoke();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                output.Dispose();
            base.Dispose(disposing);
        }
    }
}
