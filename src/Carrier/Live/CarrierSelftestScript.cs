using System.Text;
using System.Text.Json;
using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Live;

public static class CarrierSelftestScript
{
    public static string Build(ResponseContext context, string carrierPath, ReadOnlySpan<int> signs, string probe) =>
        BuildBound(context, carrierPath, signs, probe, "return { probe: value };");

    // Only the fixed templates in this assembly supply code; all call-time inputs are JSON data.
    internal static string BuildBound(ResponseContext context, string carrierPath, ReadOnlySpan<int> signs,
        string value, string readPayload)
    {
        if (signs.IsEmpty || signs.ContainsAnyExcept(-1, 1))
            throw new ArgumentException("Expected a nonempty sequence of +1 and -1.", nameof(signs));

        var empty = Encoding.UTF8.GetString(EnvelopeCodec.WritePayload(context, JsonElement.Parse("{}")));
        // Replace only the final `{}}` (empty payload and outer close); preserve the exact Int64 generation.
        var input = JsonSerializer.Serialize(new
        {
            carrierPath, signs = signs.ToArray(), value, prefix = empty[..^3],
            oversized = Encoding.UTF8.GetString(EnvelopeCodec.WriteError(context, ErrorCode.PayloadTooLarge)),
            maxBytes = EnvelopeCodec.MaxBytes,
        });

        return $$"""
            (function () {
                try {
                    var input = {{input}};
                    var payload = (function (value) {
                        {{readPayload}}
                    }(input.value));
                    if (payload === undefined) return;
                    var json = input.prefix + JSON.stringify(payload) + "}";
                    if (encodeURIComponent(json).replace(/%[0-9A-F]{2}/g, "x").length > input.maxBytes) {
                        json = input.oversized;
                    }

                    // WaveLab assumption: openWave returns a usable object without activating it.
                    var wave = workspace.openWave(input.carrierPath);
                    if (!wave) return;
                    // WaveLab assumption: channel 0 from index 0 preserves the sample signs.
                    var samples = wave.readSamples(0, 0, input.signs.length);
                    if (!Array.isArray(samples) || samples.length !== input.signs.length) return;
                    for (var i = 0; i < samples.length; i++) {
                        var sample = samples[i];
                        if (typeof sample !== "number" || !isFinite(sample) || sample * input.signs[i] <= 0) return;
                    }
                    wave.addMarker(generic, "JSON_PROBE_COMMENT", json);
                } catch (error) {
                    // No fallback or retry; the reader must not infer an outcome from a missing response.
                }
            }());
            """;
    }
}
