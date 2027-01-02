using System.Text;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Contracts.Tests.Messages;

public sealed class MeasurementTests
{
    private const string Id = "66666666-6666-6666-6666-666666666666";
    private const string Info = "\"duration\":\"00:00:01.5000000\",\"sample_rate\":48000,\"channels\":2,\"sample_format\":\"pcm24\",\"method\":\"m\"";
    private static readonly string[] Readings = ["integrated", "max_short_term", "max_momentary", "range", "max_true_peak"];
    private static readonly Guid Correlation = Guid.Parse(Id);
    private static readonly LoudnessReading Level = new(-23.000123456789, null);

    private static LoudnessMeasurement Result { get; } = new(Level, new LoudnessReading(null, MissingReason.TooShort),
        new LoudnessReading(null, MissingReason.Silent), new LoudnessReading(null, MissingReason.BelowGate), new LoudnessReading(0, null),
        TimeSpan.FromSeconds(1.5), 48_000, 2, SampleFormat.Pcm24, "ITU-R BS.1770-5");

    [Fact]
    public void RequestAndBothAnswersSurviveTheRoundTrip()
    {
        BridgeMessage[] messages =
        [
            new MeasurementRequest(Correlation, @"C:\Musik\Grüsse 🎵.wav"),
            new MeasurementCompleted(Correlation, Result),
            new MeasurementFailed(Correlation, new MeasurementFailure(ErrorCode.FileUnavailable, ErrorReason.ReadFailed)),
            new MeasurementFailed(Correlation, new MeasurementFailure(ErrorCode.MeasurementOff, null)),
        ];

        Assert.All(messages, message => Assert.Equal(message, BridgeMessageCodec.Decode(Encode(message)).Message));
    }

    [Fact]
    public void TheWireFormUsesTheAgreedNames()
    {
        Assert.Equal("measurement_request", Name(new MeasurementRequest(Correlation, "x"), "type"));
        Assert.Equal("measurement_completed", Name(new MeasurementCompleted(Correlation, Result), "type"));
        Assert.Equal("measurement_failed", Name(new MeasurementFailed(Correlation, new MeasurementFailure(ErrorCode.FileInvalid, null)), "type"));
        Assert.Equal(["not_found", "in_use", "not_local", "read_failed"], ReasonNames(ErrorCode.FileUnavailable));
        Assert.Equal(["container", "encoding", "sample_rate", "channels", "level"], ReasonNames(ErrorCode.FileUnsupported));
        Assert.Equal(["pcm16", "pcm24", "pcm32", "float32", "float64"], Enum.GetValues<SampleFormat>().Select(format =>
            Name(new MeasurementCompleted(Correlation, Result with { SampleFormat = format }), "result", "sample_format")));
        Assert.Equal(["too_short", "silent", "below_gate"], Enum.GetValues<MissingReason>().Select(missing =>
            Name(new MeasurementCompleted(Correlation, Result with { Range = new LoudnessReading(null, missing) }), "result", "range", "missing")));
    }

    [Theory]
    [InlineData("measurement_request", """{"path":"x"}""", true)]
    [InlineData("measurement_request", """{"path":null}""", false)]
    [InlineData("measurement_request", """{"path":"x","target":-14}""", false)]
    [InlineData("measurement_request", """{"target":-14}""", false)]
    [InlineData("measurement_failed", """{"failure":{"code":"file_unavailable","reason":"in_use"}}""", true)]
    [InlineData("measurement_failed", """{"failure":{"code":"file_invalid","reason":null}}""", true)]
    [InlineData("measurement_failed", """{"failure":null}""", false)]
    [InlineData("measurement_failed", """{"failure":{"code":"file_invalid"}}""", false)]
    [InlineData("measurement_failed", """{"failure":{"code":"file_invalid","reason":"level"}}""", false)]
    [InlineData("measurement_failed", """{"failure":{"code":"file_unavailable","reason":null}}""", false)]
    [InlineData("measurement_failed", """{"failure":{"code":"file_unavailable","reason":"Kundenprojekt.wav"}}""", false)]
    [InlineData("measurement_failed", """{"failure":{"code":"outcome_unknown","reason":null}}""", false)]
    [InlineData("measurement_completed", """{"result":null}""", false)]
    public void OnlyWhatIsExactlySpecifiedIsAccepted(string type, string content, bool valid) => AssertDecoded(valid, type, content);

    [Theory]
    [InlineData("""{"value":-23.5,"missing":null}""", true)]
    [InlineData("""{"value":null,"missing":"silent"}""", true)]
    [InlineData("""{"value":-23.5,"missing":"silent"}""", false)]
    [InlineData("""{"value":null,"missing":null}""", false)]
    [InlineData("""{"value":-23.5}""", false)]
    [InlineData("""{"value":1e999,"missing":null}""", false)]
    [InlineData("""{"value":"NaN","missing":null}""", false)]
    [InlineData("""null""", false)]
    public void EachReadingIsAValueOrOneReason(string reading, bool valid) => AssertDecoded(valid, "measurement_completed",
        "{\"result\":{" + string.Concat(Readings.Select(name => "\"" + name + "\":" + reading + ",")) + Info + "}}");

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void AValueIsAlwaysFinite(double value) => Assert.Throws<ArgumentException>(nameof(value), () => new LoudnessReading(value, null));

    [Fact]
    public void ATooLongPathIsNotSent()
    {
        int free = BridgeProtocol.MaxMessageBytes - Encode(new MeasurementRequest(Correlation, "")).Length;

        Assert.Equal(BridgeProtocol.MaxMessageBytes, Encode(new MeasurementRequest(Correlation, new string('x', free))).Length);
        Assert.False(BridgeMessageCodec.TryEncode(new MeasurementRequest(Correlation, new string('x', free + 1)), out byte[] refused));
        Assert.Empty(refused);
    }

    private static IEnumerable<string?> ReasonNames(ErrorCode code) => ErrorCatalog.Get(code).Reasons.Select(reason =>
        Name(new MeasurementFailed(Correlation, new MeasurementFailure(code, reason)), "failure", "reason"));

    private static string? Name(BridgeMessage message, params string[] path) =>
        path.Aggregate(JsonElement.Parse(Encode(message)), (element, name) => element.GetProperty(name)).GetString();

    private static byte[] Encode(BridgeMessage message)
    {
        Assert.True(BridgeMessageCodec.TryEncode(message, out byte[] payload));
        return payload;
    }

    /// <param name="content">A JSON object. The envelope is put in front of its first property, because the type has to come first.</param>
    private static void AssertDecoded(bool valid, string type, string content)
    {
        string json = "{\"type\":\"" + type + "\",\"protocol_version\":2,\"correlation_id\":\"" + Id + "\"," + content[1..];

        DecodeResult result = BridgeMessageCodec.Decode(Encoding.UTF8.GetBytes(json));

        Assert.Equal(valid, result.Message is not null);
        Assert.Equal<DecodeFailure?>(valid ? null : DecodeFailure.Invalid, result.Failure);
    }
}
