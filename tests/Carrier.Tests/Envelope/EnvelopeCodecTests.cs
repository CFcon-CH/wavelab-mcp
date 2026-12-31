using System.Text;
using System.Text.Json;
using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Carrier.Riff;
using WaveLab.Mcp.Contracts.Errors;
using static WaveLab.Mcp.Carrier.Tests.Fixtures.CarrierFixtures;

namespace WaveLab.Mcp.Carrier.Tests.Envelope;

public sealed class EnvelopeCodecTests
{
    private static readonly ResponseContext Context = new(Guid.Parse(RequestId), 2, "carrier_selftest", "execution");

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void CountsAllUtf8BytesIncludingOutsideWhitespace(int length)
    {
        var bytes = Encoding.UTF8.GetBytes(WithPayload("{\"x\":\"𐐷é\"}"));
        var sized = new byte[length];
        bytes.CopyTo(sized, 0);
        sized.AsSpan(bytes.Length).Fill((byte)' ');
        Assert.Equal(length, sized.Length);
        var failure = EnvelopeCodec.Read(sized, Context, 9, 10, out var response);
        if (length == 1025)
        {
            Assert.Equal(ErrorCode.PayloadTooLarge, failure);
            Assert.Null(response);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(response);
            Assert.Equal("𐐷é", response.Payload.GetProperty("x").GetString());
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"a\":[{\"b\":\"\\ud801\\udc37\"}]}")]
    [InlineData("[[[]]]")]
    public void AcceptsCompletePayloadsUpToFourLevels(string payload)
    {
        Assert.Null(Read(WithPayload(payload), out var response));
        Assert.NotNull(response);
        Assert.Equal(payload, response.Payload.GetRawText());
        Assert.Null(response.Error);
    }

    [Theory]
    [InlineData("{\"x\":[[{}]]}")]
    [InlineData("{\"x\":1,\"\\u0078\":2}")]
    [InlineData("{\"\\uD800\":1}")]
    [InlineData("{\"x\":\"\\uDC00\"}")]
    [InlineData("{\"x\":\"\\uD800\\u0041\"}")]
    [InlineData("[\"\\uD800\"]")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{")]
    public void RefusesInvalidPayload(string payload) => Invalid(WithPayload(payload));

    [Fact]
    public void RefusesInvalidEnvelopeFieldsAndLateResults()
    {
        Invalid("[]");
        Invalid("{}");
        Invalid(Accepted + "{}");
        Invalid(Accepted.Replace("\"schema_version\":1", "\"schema_version\":2", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"schema_version\":1", "\"schema_version\":\"1\"", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"schema_version\":1", "\"schema_version\":1.5", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"schema_version\":1", "\"schema_version\":1,\"schema_version\":1", StringComparison.Ordinal));
        Invalid(Accepted.Replace(RequestId, "11112233-4455-6677-8899-aabbccddeeff", StringComparison.Ordinal));
        Invalid(Accepted.Replace(RequestId, "", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"" + RequestId + "\"", "false", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"session_generation\":2", "\"session_generation\":1", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"session_generation\":2", "\"session_generation\":0", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"session_generation\":2", "\"session_generation\":2.5", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"session_generation\":2", "\"session_generation\":true", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"session_generation\":2", "\"session_generation\":9223372036854775808", StringComparison.Ordinal));
        Invalid(Accepted.Replace("carrier_selftest", "montage_overview", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"carrier_selftest\"", "9", StringComparison.Ordinal));
        Invalid(Accepted.Replace("execution", "verification", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"execution\"", "9", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"ok\":true", "\"ok\":0", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"ok\":true", "\"ok\":false", StringComparison.Ordinal));
        Invalid(Accepted.Replace(",\"payload\":{}", "", StringComparison.Ordinal));
        Invalid(Accepted.Replace("\"payload\":{}", "\"new\":{}", StringComparison.Ordinal));
        Invalid(Accepted[..^1] + ",\"error\":{\"code\":\"outcome_unknown\"}}");
        Assert.Equal(ErrorCode.ResponseInvalid, EnvelopeCodec.Read(Encoding.UTF8.GetBytes(Accepted), Context, 10, 10, out var reply));
        Assert.Null(reply);
        Assert.Equal(ErrorCode.ResponseInvalid, EnvelopeCodec.Read(Encoding.UTF8.GetBytes(Accepted), Context, 11, 10, out _));
    }

    [Theory]
    [InlineData("schema_version")]
    [InlineData("request_id")]
    [InlineData("session_generation")]
    [InlineData("operation")]
    [InlineData("phase")]
    [InlineData("ok")]
    public void RefusesMissingRequiredFieldAtTheCorrectPropertyCount(string field) =>
        Invalid(Accepted.Replace($"\"{field}\":", "\"unexpected\":", StringComparison.Ordinal));

    [Theory]
    [InlineData("")]
    [InlineData("a/phase")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void RefusesInvalidTokensEvenWhenTheExpectedContextMatches(string token)
    {
        var operation = Accepted.Replace("carrier_selftest", token, StringComparison.Ordinal);
        var phase = Accepted.Replace("execution", token, StringComparison.Ordinal);
        Assert.Equal(ErrorCode.ResponseInvalid, EnvelopeCodec.Read(Encoding.UTF8.GetBytes(operation), Context with { Operation = token }, 9, 10, out _));
        Assert.Equal(ErrorCode.ResponseInvalid, EnvelopeCodec.Read(Encoding.UTF8.GetBytes(phase), Context with { Phase = token }, 9, 10, out _));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"code\":true}")]
    [InlineData("{\"code\":\"unknown\"}")]
    [InlineData("{\"code\":\"OutcomeUnknown\"}")]
    [InlineData("{\"code\":\"queue_full, conflict\"}")]
    [InlineData("{\"code\":\"outcome_unknown\",\"extra\":0}")]
    [InlineData("null")]
    public void RefusesInvalidErrorBlocks(string error) => Invalid(WithError(error));

    [Fact]
    public void ReadsContractErrorWithNoPayload()
    {
        Assert.Null(Read(WithError("{\"code\":\"outcome_unknown\"}"), out var response));
        Assert.NotNull(response);
        Assert.Equal(ErrorCode.OutcomeUnknown, response.Error);
        Assert.Equal(JsonValueKind.Undefined, response.Payload.ValueKind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsAWaveThroughToTheCorrelatedEnvelope(bool ok)
    {
        var bytes = ok ? Encoding.UTF8.GetBytes(WithPayload("{\"text\":\"🌊|Id=9\"}"))
            : EnvelopeCodec.WriteError(Context, ErrorCode.OutcomeUnknown);
        var file = Wave(Note(bytes));
        Assert.Null(RiffReader.ReadResponse(file, Context, 9, 10, out var response));
        Assert.NotNull(response);
        Assert.Equal(Context, response.Context);
        if (ok)
            Assert.Equal("🌊|Id=9", response.Payload.GetProperty("text").GetString());
        else
            Assert.Equal(ErrorCode.OutcomeUnknown, response.Error);
        Assert.Equal(ErrorCode.ResponseInvalid, RiffReader.ReadResponse(file, Context, 10, 10, out _));
        Assert.Equal(ErrorCode.ResponseInvalid, RiffReader.ReadResponse(file.AsSpan(0, file.Length - 1), Context, 9, 10, out _));
    }

    [Fact]
    public void RefusesMalformedUtf8EvenInsideAnUnusedString()
    {
        var prefix = Encoding.UTF8.GetBytes(WithPayload("[\"x\"]"));
        prefix[^4] = 0xff;
        Assert.Equal(ErrorCode.ResponseInvalid, EnvelopeCodec.Read(prefix, Context, 9, 10, out var response));
        Assert.Null(response);
    }

    [Fact]
    public void PreservesUnicodeControlsAndLiteralBackslashThroughTheProducer()
    {
        const string text = "a🌊\n\u0000|Id=9\"\\uD800ü";
        var payload = JsonSerializer.SerializeToElement(new { text });
        var produced = EnvelopeCodec.WritePayload(Context, payload);
        Assert.Null(EnvelopeCodec.Read(produced, Context, 9, 10, out var response));
        Assert.NotNull(response);
        Assert.Equal(text, response.Payload.GetProperty("text").GetString());
    }

    [Theory]
    [InlineData(950)]
    [InlineData(1024)]
    public void OversizedProducerOutputIsSmallAndCorrelatedNotTruncated(int length)
    {
        // Exercise both the payload-only and total-size boundaries with the widest permitted correlation.
        var context = Context with { SessionGeneration = long.MaxValue, Operation = new string('o', 32), Phase = new string('p', 32) };
        var produced = EnvelopeCodec.WritePayload(context, JsonSerializer.SerializeToElement(new { text = new string('a', length) }));
        Assert.InRange(produced.Length, 1, 256);
        Assert.Null(EnvelopeCodec.Read(produced, context, 9, 10, out var response));
        Assert.NotNull(response);
        Assert.Equal(ErrorCode.PayloadTooLarge, response.Error);
        Assert.Equal(JsonValueKind.Undefined, response.Payload.ValueKind);
        Assert.Equal(ErrorCode.ResponseInvalid, EnvelopeCodec.Read(produced, context with { SessionGeneration = 3 }, 9, 10, out _));
    }

    [Theory]
    [InlineData("{\"x\":\"\\uD800\"}")]
    [InlineData("{\"x\":1,\"x\":2}")]
    [InlineData("true")]
    [InlineData("[[[[]]]]")]
    public void ProducerRejectsInvalidPayloads(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        Assert.Throws<ArgumentException>(() => EnvelopeCodec.WritePayload(Context, json.RootElement));
    }

    [Fact]
    public void ProducerRefusesInvalidCorrelation()
    {
        Assert.Throws<ArgumentException>(() => EnvelopeCodec.WriteError(Context with { RequestId = Guid.Empty }, ErrorCode.PayloadTooLarge));
        Assert.Throws<ArgumentException>(() => EnvelopeCodec.WriteError(Context with { SessionGeneration = 0 }, ErrorCode.PayloadTooLarge));
        Assert.Throws<ArgumentException>(() => EnvelopeCodec.WriteError(Context with { Operation = "" }, ErrorCode.PayloadTooLarge));
        Assert.Throws<ArgumentException>(() => EnvelopeCodec.WriteError(Context with { Phase = "a/phase" }, ErrorCode.PayloadTooLarge));
        Invalid(Accepted.Replace(RequestId, Guid.Empty.ToString(), StringComparison.Ordinal));
        Invalid(WithError("false"));
    }

    private static ErrorCode? Read(string json, out CarrierEnvelope? reply) =>
        EnvelopeCodec.Read(Encoding.UTF8.GetBytes(json), Context, 9, 10, out reply);

    private static void Invalid(string json)
    {
        Assert.Equal(ErrorCode.ResponseInvalid, Read(json, out var reply));
        Assert.Null(reply);
    }

    private static string WithPayload(string payload) => Accepted[..^3] + payload + "}";

    private static string WithError(string error) => Accepted.Replace("\"ok\":true,\"payload\":{}",
        "\"ok\":false,\"error\":" + error, StringComparison.Ordinal);
}
