using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Contracts.Messages;

public enum DecodeFailure
{
    TooLarge,
    VersionMismatch,
    Invalid,
}

/// <summary>Holds either a message or the reason why there is none.</summary>
public sealed record DecodeResult(BridgeMessage? Message, DecodeFailure? Failure);

/// <summary>JSON form of the messages. Strict in both directions, without any transport.</summary>
public static class BridgeMessageCodec
{
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerOptions.Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters =
        {
            new ExactNames<ErrorCode>(), new ExactNames<BlockScope>(), new ExactNames<SessionState>(), new ExactNames<CapabilityName>(),
            new ExactNames<ErrorReason>(), new ExactNames<SampleFormat>(), new ExactNames<MissingReason>(),
            new ExactNames<StartProofStep>(), new ExactNames<StartProofStatus>(),
        },
    };

    // Reads the version of a message whose remaining content may be unknown.
    private static readonly JsonSerializerOptions VersionOnly = new(Strict) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };

    /// <summary>False if the message is larger than allowed. It must not be sent then.</summary>
    public static bool TryEncode(BridgeMessage message, out byte[] payload)
    {
        payload = JsonSerializer.SerializeToUtf8Bytes(message, Strict);
        if (payload.Length <= BridgeProtocol.MaxMessageBytes)
            return true;
        payload = [];
        return false;
    }

    public static DecodeResult Decode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > BridgeProtocol.MaxMessageBytes)
            return Refuse(DecodeFailure.TooLarge);
        // The serializer does not look into free data, so broken text would surface only later.
        if (!Utf8.IsValid(payload))
            return Refuse(DecodeFailure.Invalid);
        try
        {
            if (JsonSerializer.Deserialize<VersionHeader>(payload, VersionOnly).ProtocolVersion != BridgeProtocol.Version)
                return Refuse(DecodeFailure.VersionMismatch);
            return new DecodeResult(JsonSerializer.Deserialize<BridgeMessage>(payload, Strict), null);
        }
        catch (JsonException)
        {
            return Refuse(DecodeFailure.Invalid);
        }
        catch (Exception error) when (error is NotSupportedException or ArgumentException)
        {
            // The serializer's answer to a missing message type, and a message's own answer to contradicting content.
            return Refuse(DecodeFailure.Invalid);
        }
    }

    private static DecodeResult Refuse(DecodeFailure failure) => new(null, failure);

    /// <summary>The built-in converter also accepts lists such as "queue_full, conflict" and C# names.</summary>
    private sealed class ExactNames<T> : JsonConverter<T> where T : struct, Enum
    {
        private readonly Dictionary<string, T> values = Enum.GetValues<T>().ToDictionary(NameOf, StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            values.TryGetValue(reader.GetString() ?? "", out T value) ? value : throw new JsonException();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(NameOf(value));

        private static string NameOf(T value) => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
    }

    private readonly record struct VersionHeader
    {
        [JsonRequired]
        public int ProtocolVersion { get; init; }
    }
}
