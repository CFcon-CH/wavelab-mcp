using System.Text;
using System.Text.Json;
using Acornima;
using Jint;
using WaveLab.Mcp.Carrier.Envelope;
using Xunit;

namespace WaveLab.Mcp.Carrier.Tests.Live;

internal sealed class ScriptHarness
{
    internal const string CarrierPath = "C:\\own\\carrier \"🎧\".wav";
    internal const string MontagePath = "C:\\own\\montage \"🎧\".mon";
    internal static ResponseContext Context(string operation) =>
        new(Guid.Parse("10dfbe01-e6ee-48da-a00d-aa57ba8dfaec"), long.MaxValue, operation, "read");

    private readonly Engine engine = new(options => options.MaxStatements(50_000));

    internal ScriptHarness(string fault = "", string wave = "carrier", string montage = "overview",
        string? clipName = null, string samples = "[0.25, -7, 0.125]", int firstClip = 5)
    {
        engine.Execute($$"""
            var fault = {{JsonSerializer.Serialize(fault)}};
            var clipName = {{JsonSerializer.Serialize(clipName ?? "Lead \"🎧\"")}};
            var calls = [], markers = [], foreignMarkers = [];
            var generic = 91;
            function invoke(name, args) {
                calls.push([name].concat([].slice.call(args)));
                if (fault === name) throw new Error(name);
            }
            function foreignMarker() { foreignMarkers.push(1); }
            var foreign = {
                readSamples: function () { invoke("readSamples", arguments); return [-1, 1, -1]; },
                addMarker: foreignMarker
            };
            var carrier = {
                readSamples: function () { invoke("readSamples", arguments); return {{samples}}; },
                addMarker: function (type, name, comment) {
                    invoke("addMarker", arguments);
                    markers.push({ type: type, name: name, comment: comment });
                }
            };
            var overview = {
                sampleRate: function () { invoke("sampleRate", arguments); return 48000; },
                size: function () { invoke("size", arguments); return 125000; },
                numTracks: function () { invoke("numTracks", arguments); return 9; },
                numChannels: function () { invoke("numChannels", arguments); return 2; },
                firstClip: function () { invoke("firstClip", arguments); return {{firstClip}}; },
                clipName: function () { invoke("clipName", arguments); return clipName; },
                clipPosition: function () { invoke("clipPosition", arguments); return 100; },
                clipSize: function () { invoke("clipSize", arguments); return 850; },
                addMarker: foreignMarker
            };
            var workspace = {
                openWave: function () { invoke("openWave", arguments); return {{wave}}; },
                openMontage: function () { invoke("openMontage", arguments); return {{montage}}; }
            };
            Object.defineProperty(this, "activeWave", { get: function () { invoke("activeWave", []); return foreign; } });
            Object.defineProperty(this, "activeMontage", { get: function () { invoke("activeMontage", []); return overview; } });
            """);
    }

    internal void Run(string script)
    {
        _ = new Parser(new ParserOptions { EcmaVersion = EcmaVersion.ES5 }).ParseScript(script);
        engine.Execute(script);
        Assert.Empty(Read("foreignMarkers").EnumerateArray());
        Assert.DoesNotContain("activeWave", Calls);
        Assert.DoesNotContain("activeMontage", Calls);
    }

    internal string[] Calls => Read("calls").EnumerateArray().Select(call => call[0].GetString()!).ToArray();
    internal JsonElement Call(int index) => Read("calls")[index];
    internal JsonElement Markers => Read("markers");

    internal byte[] ResponseBytes()
    {
        var marker = Assert.Single(Markers.EnumerateArray());
        Assert.Equal(91, marker.GetProperty("type").GetInt32());
        Assert.Equal("JSON_PROBE_COMMENT", marker.GetProperty("name").GetString());
        return Encoding.UTF8.GetBytes(marker.GetProperty("comment").GetString()!);
    }

    internal CarrierEnvelope Response(ResponseContext context)
    {
        Assert.Null(EnvelopeCodec.Read(ResponseBytes(), context, 1, 2, out var response));
        return Assert.IsType<CarrierEnvelope>(response);
    }

    private JsonElement Read(string name)
    {
        using var document = JsonDocument.Parse(engine.Evaluate($"JSON.stringify({name})").AsString());
        return document.RootElement.Clone();
    }
}
