using System.Text;
using System.Text.Json;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Tests.Messages;

public sealed class BridgeMessageCodecTests
{
    private const string Id = "55555555-5555-5555-5555-555555555555";
    private const string CompletedHead = "{\"type\":\"order_completed\",\"protocol_version\":2,\"correlation_id\":\"" + Id + "\",\"data\":\"";
    private const string Data = """{"name":"Grüße \ud83c\udfb5 | \u0001 \"","list":[1,null]}""";
    private static readonly Guid Correlation = Guid.Parse(Id);

    [Fact]
    public void MessagesWithoutFreeDataSurviveTheRoundTrip()
    {
        BridgeMessage[] messages =
        [
            new Hello(),
            new Refused(ErrorCode.ProtocolMismatch),
            new StatusRequest(Correlation),
            new DiagnosticsRequest(Correlation),
            new StatusReport(Correlation, new SessionStatus(SessionState.ConnectingBlocked, TimeSpan.FromSeconds(1), 3, 4,
                BlockScope.Capability, new BridgeBuildInfo("1.0.0.0", "windows-x64"))),
            new OrderFailed(Correlation, ErrorCode.QueueFull),
        ];

        Assert.All(messages, message => Assert.Equal(message, RoundTrip(message)));
    }

    [Fact]
    public void DiagnosticsNameEveryCapabilityAndKeepAMissingReasonApart()
    {
        CapabilityFinding[] findings = [.. Enum.GetValues<CapabilityName>().Select(name => new CapabilityFinding(name, name switch
        {
            CapabilityName.Connect => null,
            CapabilityName.MontageOverview => new BlockFinding(ErrorCode.ProfileMismatch),
            _ => new BlockFinding(null),
        }, name == CapabilityName.Connect))];
        var sent = new DiagnosticsReport(Correlation, new BlockFinding(ErrorCode.JournalMissing), findings);

        var received = Assert.IsType<DiagnosticsReport>(RoundTrip(sent));
        var free = Assert.IsType<DiagnosticsReport>(RoundTrip(new DiagnosticsReport(Correlation, null, [])));

        Assert.Equal((Correlation, sent.SessionBlock), (received.CorrelationId, received.SessionBlock));
        Assert.Equal(findings, received.Capabilities);
        Assert.Null(free.SessionBlock);
        Assert.Equal(["connect", "check_ready", "carrier_selftest", "montage_overview", "list_clips", "inspect_clip", "plan_clip_move",
            "apply_clip_move", "verify_change", "render_copy", "measure_loudness"], JsonElement.Parse(Encode(sent)).GetProperty("capabilities").EnumerateArray()
            .Select(entry => entry.GetProperty("name").GetString()));
    }

    [Theory]
    [InlineData("\"13.0.40\"")]
    [InlineData("null")]
    public void DiagnosticsRoundTripTheReadinessObservation(string version)
    {
        var payload = "{\"type\":\"diagnostics_report\",\"protocol_version\":2,\"correlation_id\":\"" + Id +
            "\",\"session_block\":null,\"capabilities\":[],\"readiness\":{\"state\":\"ready\",\"observed_at\":\"2026-12-31T12:00:00+00:00\",\"wave_lab_version\":" + version + "}}";

        var report = Assert.IsType<DiagnosticsReport>(BridgeMessageCodec.Decode(Encoding.UTF8.GetBytes(payload)).Message);
        var observed = JsonElement.Parse(Encode(report)).GetProperty("readiness");

        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(payload).GetProperty("readiness"), observed));
    }

    [Fact]
    public void DiagnosticsWithoutAnObservationOmitReadiness()
    {
        var payload = "{\"type\":\"diagnostics_report\",\"protocol_version\":2,\"correlation_id\":\"" + Id +
            "\",\"session_block\":null,\"capabilities\":[]}";

        var report = Assert.IsType<DiagnosticsReport>(BridgeMessageCodec.Decode(Encoding.UTF8.GetBytes(payload)).Message);

        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(payload), JsonElement.Parse(Encode(report))));
    }

    [Theory]
    [InlineData("activation", "null")]
    [InlineData("readiness", "-2147024891")]
    public void DiagnosticsRoundTripTheAdditionalStartSteps(string step, string hResult)
    {
        var payload = $$"""
            {"type":"diagnostics_report","protocol_version":2,"correlation_id":"{{Id}}","session_block":null,"capabilities":[],
             "readiness":{"state":"reconciliation_required","observed_at":"2026-12-31T12:00:00+00:00","wave_lab_version":null,
             "start_proof":{"failure":{"step":"{{step}}","status":"unavailable","h_result":{{hResult}}},"attempt":1,"elapsed_ms":10} } }
            """;
        var report = Assert.IsType<DiagnosticsReport>(BridgeMessageCodec.Decode(Encoding.UTF8.GetBytes(payload)).Message);
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(payload), JsonElement.Parse(Encode(report))));
    }

    [Theory]
    [InlineData("""{"reason":"Kundenprojekt.mon"}""", "[]")]
    [InlineData("""{"reason":null,"text":"Kundenprojekt.mon"}""", "[]")]
    [InlineData("{}", "[]")]
    [InlineData("null", """[{"name":"Kundenprojekt.mon","block":null,"released":false}]""")]
    [InlineData("null", """[{"name":"connect","block":{"reason":"Kundenprojekt.mon"},"released":false}]""")]
    [InlineData("null", """[{"name":"connect","released":false}]""")]
    [InlineData("null", """[{"name":"connect","block":null}]""")]
    [InlineData("null", """[{"name":"connect","block":null,"released":null}]""")]
    [InlineData("null", """[{"block":null,"released":false}]""")]
    [InlineData("null", "[null]")]
    [InlineData("null", "null")]
    public void DiagnosticsCarryNothingOutsideTheFixedLists(string sessionBlock, string capabilities) =>
        AssertRefused(DecodeFailure.Invalid, Encoding.UTF8.GetBytes("{\"type\":\"diagnostics_report\",\"protocol_version\":2,\"correlation_id\":\"" +
            Id + "\",\"session_block\":" + sessionBlock + ",\"capabilities\":" + capabilities + "}"));

    [Fact]
    public void OrderDataSurvivesTheRoundTrip()
    {
        Guid operation = Guid.NewGuid();
        JsonElement data = JsonElement.Parse(Data);

        var request = Assert.IsType<OrderRequest>(RoundTrip(new OrderRequest(Correlation, operation, "list_clips", data)));
        var completed = Assert.IsType<OrderCompleted>(RoundTrip(new OrderCompleted(Correlation, data)));

        Assert.Equal((Correlation, operation, "list_clips"), (request.CorrelationId, request.OperationId, request.Capability));
        Assert.True(JsonElement.DeepEquals(data, request.Arguments));
        Assert.True(JsonElement.DeepEquals(data, completed.Data));
    }

    [Fact]
    public void TheWireFormUsesTheCatalogNames()
    {
        JsonElement root = JsonElement.Parse(Encode(new OrderFailed(Correlation, ErrorCode.QueueFull)));

        Assert.Equal("order_failed", root.GetProperty("type").GetString());
        Assert.Equal(2, root.GetProperty("protocol_version").GetInt32());
        Assert.All(ErrorCatalog.All, entry => Assert.Equal(entry.WireName,
            JsonElement.Parse(Encode(new Refused(entry.Code))).GetProperty("code").GetString()));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("ä")]
    [InlineData("🎵")]
    public void TheLimitCountsUtf8BytesAndIsInclusive(string text)
    {
        byte[] atLimit = CompletedOfSize(BridgeProtocol.MaxMessageBytes, text);

        Assert.Equal(65_536, atLimit.Length);
        Assert.IsType<OrderCompleted>(BridgeMessageCodec.Decode(atLimit).Message);
        AssertRefused(DecodeFailure.TooLarge, CompletedOfSize(BridgeProtocol.MaxMessageBytes + 1, text));
    }

    [Fact]
    public void TheSenderObeysTheSameLimit()
    {
        int free = BridgeProtocol.MaxMessageBytes - Encode(Completed("")).Length;

        Assert.Equal(BridgeProtocol.MaxMessageBytes, Encode(Completed(new string('x', free))).Length);
        Assert.False(BridgeMessageCodec.TryEncode(Completed(new string('x', free + 1)), out byte[] refused));
        Assert.Empty(refused);
        Assert.False(BridgeMessageCodec.TryEncode(Completed(new string('ä', free / 2 + 1)), out _));
    }

    [Theory]
    [InlineData("""{"type":"from_the_future","protocol_version":3,"anything":true}""")]
    [InlineData("""{"type":"hello","protocol_version":1}""")]
    [InlineData("""{"protocol_version":0}""")]
    public void AnotherVersionIsRecognisedBeforeTheContent(string json) =>
        AssertRefused(DecodeFailure.VersionMismatch, Encoding.UTF8.GetBytes(json));

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"type":"hello"}""")]
    [InlineData("""{"type":"hello","protocol_version":"2"}""")]
    [InlineData("""{"protocol_version":2}""")]
    [InlineData("""{"type":"run_script","protocol_version":2}""")]
    [InlineData("""{"type":"hello","protocol_version":2,"extra":1}""")]
    [InlineData("""{"type":"hello","protocol_version":2,"protocol_version":2}""")]
    [InlineData("""{"type":"hello","protocol_version":2} {}""")]
    [InlineData("""{"type":"hello","protocol_version":2""")]
    [InlineData("""{"type":"refused","protocol_version":2}""")]
    [InlineData("""{"type":"refused","protocol_version":2,"code":"no_such_code"}""")]
    [InlineData("""{"type":"refused","protocol_version":2,"code":"queue_full, conflict"}""")]
    [InlineData("""{"type":"refused","protocol_version":2,"code":"QueueFull"}""")]
    [InlineData("""{"type":"refused","protocol_version":2,"code":" queue_full"}""")]
    [InlineData("""{"type":"refused","protocol_version":2,"code":3}""")]
    [InlineData("""{"type":"refused","protocol_version":2,"code":null}""")]
    [InlineData("""{"type":"status_request","protocol_version":2,"correlation_id":"no-guid"}""")]
    public void AnythingNotExactlySpecifiedIsInvalid(string json) =>
        AssertRefused(DecodeFailure.Invalid, Encoding.UTF8.GetBytes(json));

    [Fact]
    public void BrokenUtf8InsideFreeDataIsInvalid() =>
        AssertRefused(DecodeFailure.Invalid, [.. Encoding.UTF8.GetBytes(CompletedHead), 0xC3, 0x28, .. "\"}"u8]);

    private static OrderCompleted Completed(string text) => new(Correlation, JsonSerializer.SerializeToElement(text));

    private static byte[] CompletedOfSize(int size, string text)
    {
        int free = size - Encoding.UTF8.GetByteCount(CompletedHead) - 2;
        int width = Encoding.UTF8.GetByteCount(text);
        string filler = string.Concat(Enumerable.Repeat(text, free / width)) + new string('x', free % width);
        return Encoding.UTF8.GetBytes(CompletedHead + filler + "\"}");
    }

    private static byte[] Encode(BridgeMessage message)
    {
        Assert.True(BridgeMessageCodec.TryEncode(message, out byte[] payload));
        return payload;
    }

    private static BridgeMessage? RoundTrip(BridgeMessage message)
    {
        DecodeResult result = BridgeMessageCodec.Decode(Encode(message));
        Assert.Null(result.Failure);
        return result.Message;
    }

    private static void AssertRefused(DecodeFailure expected, byte[] payload)
    {
        DecodeResult result = BridgeMessageCodec.Decode(payload);
        Assert.Equal(expected, result.Failure);
        Assert.Null(result.Message);
    }
}
