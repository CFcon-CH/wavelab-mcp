using System.Buffers;
using System.Text;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Envelope;

public static class EnvelopeCodec
{
    public const int MaxBytes = 1024;
    private const int SchemaVersion = 1;
    private const int MaxDepth = 4;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly SearchValues<char> TokenCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789_");
    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = MaxDepth, AllowDuplicateProperties = false };
    private static readonly Dictionary<string, ErrorCode> Codes =
        ErrorCatalog.All.ToDictionary(entry => entry.WireName, entry => entry.Code, StringComparer.Ordinal);

    /// <summary>Times are from the same monotonic clock. A response at the deadline is already late.</summary>
    public static ErrorCode? Read(ReadOnlySpan<byte> json, ResponseContext expected, long received, long deadline,
        out CarrierEnvelope? response)
    {
        response = null;
        if (received >= deadline)
            return ErrorCode.ResponseInvalid;
        if (json.Length > MaxBytes)
            return ErrorCode.ResponseInvalid;

        try
        {
            _ = StrictUtf8.GetCharCount(json);
            using var document = JsonDocument.Parse(json.ToArray(), ParseOptions);
            var root = document.RootElement;
            ReadStringTokens(root);
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 7 || !Matches(root, expected))
                return ErrorCode.ResponseInvalid;
            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
                && root.TryGetProperty("payload", out var payload) && IsContainer(payload))
            {
                response = new(expected, payload.Clone(), null);
                return null;
            }
            if (ok.ValueKind != JsonValueKind.False || !root.TryGetProperty("error", out var error)
                || error.ValueKind != JsonValueKind.Object || error.GetPropertyCount() != 1
                || !ReadString(error, "code", out var name) || !Codes.TryGetValue(name, out var code))
                return ErrorCode.ResponseInvalid;
            response = new(expected, default, code);
            return null;
        }
        catch (JsonException)
        {
            return ErrorCode.ResponseInvalid;
        }
        catch (DecoderFallbackException)
        {
            return ErrorCode.ResponseInvalid;
        }
        catch (InvalidOperationException)
        {
            // System.Text.Json rejects invalid surrogate escapes when a string token is read.
            return ErrorCode.ResponseInvalid;
        }
    }

    public static byte[] WritePayload(ResponseContext context, JsonElement payload)
    {
        RequireContext(context);
        if (!IsContainer(payload))
            throw new ArgumentException("Expected an object or array payload.", nameof(payload));

        var raw = payload.GetRawText();
        try
        {
            // The outer envelope consumes one level. Validate even a payload that won't fit the byte budget.
            using var checkedPayload = JsonDocument.Parse(raw, new JsonDocumentOptions
            {
                MaxDepth = MaxDepth - 1,
                AllowDuplicateProperties = false,
            });
            ReadStringTokens(checkedPayload.RootElement);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new ArgumentException("Invalid response payload.", nameof(payload), error);
        }

        if (StrictUtf8.GetByteCount(raw) <= MaxBytes)
        {
            var encoded = Write(context, raw, null);
            if (encoded.Length <= MaxBytes)
                return encoded;
        }
        return Write(context, null, ErrorCatalog.Get(ErrorCode.PayloadTooLarge).WireName);
    }

    public static byte[] WriteError(ResponseContext context, ErrorCode code)
    {
        RequireContext(context);
        return Write(context, null, ErrorCatalog.Get(code).WireName);
    }

    private static bool Matches(JsonElement root, ResponseContext expected) =>
        root.TryGetProperty("schema_version", out var schema) && schema.ValueKind == JsonValueKind.Number
        && schema.TryGetInt32(out var number) && number == SchemaVersion
        && ReadString(root, "request_id", out var id) && Guid.TryParseExact(id, "D", out var requestId)
        && requestId != Guid.Empty && requestId == expected.RequestId
        && root.TryGetProperty("session_generation", out var generation) && generation.ValueKind == JsonValueKind.Number
        && generation.TryGetInt64(out var native) && native > 0 && native == expected.SessionGeneration
        && ReadString(root, "operation", out var operation) && ValidToken(operation) && operation == expected.Operation
        && ReadString(root, "phase", out var phase) && ValidToken(phase) && phase == expected.Phase;

    private static void RequireContext(ResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.RequestId == Guid.Empty || context.SessionGeneration <= 0
            || !ValidToken(context.Operation) || !ValidToken(context.Phase))
            throw new ArgumentException("Invalid response correlation context.", nameof(context));
    }

    private static bool ValidToken(string value) => value is { Length: > 0 and <= 32 }
        && !value.AsSpan().ContainsAnyExcept(TokenCharacters);

    private static bool ReadString(JsonElement node, string field, out string value)
    {
        value = string.Empty;
        if (!node.TryGetProperty(field, out var entry) || entry.ValueKind != JsonValueKind.String)
            return false;
        value = entry.GetString()!;
        return true;
    }

    private static bool IsContainer(JsonElement element) => element.ValueKind is JsonValueKind.Object or JsonValueKind.Array;

    private static void ReadStringTokens(JsonElement node)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var entry in node.EnumerateObject())
                {
                    _ = entry.Name;
                    ReadStringTokens(entry.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in node.EnumerateArray())
                    ReadStringTokens(item);
                break;
            case JsonValueKind.String:
                _ = node.GetString();
                break;
        }
    }

    private static byte[] Write(ResponseContext context, string? payload, string? code)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteNumber("schema_version", SchemaVersion);
        writer.WriteString("request_id", context.RequestId);
        writer.WriteNumber("session_generation", context.SessionGeneration);
        writer.WriteString("operation", context.Operation);
        writer.WriteString("phase", context.Phase);
        writer.WriteBoolean("ok", payload is not null);
        if (payload is not null)
        {
            writer.WritePropertyName("payload");
            writer.WriteRawValue(payload);
        }
        else
        {
            writer.WriteStartObject("error");
            writer.WriteString("code", code);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }
}
