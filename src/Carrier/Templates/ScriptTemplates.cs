using System.Text;
using System.Text.Json;

namespace WaveLab.Mcp.Carrier.Templates;

/// <summary>Offline templates; the caller must supply an independently bound montage in a later slice.</summary>
public static class ScriptTemplates
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static string SelfTest(string probe) =>
        "function carrierSelfTest() { var input = " + Literal(probe) + "; return { probe: input.probe }; }";

    public static string MontageOverview(string probe) =>
        "function montageOverview(montage) { var input = " + Literal(probe) +
        "; return { probe: input.probe, tracks: montage.numTracks(), channels: montage.numChannels() }; }";

    private static string Literal(string probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        // Reject invalid UTF-16 before the JSON encoder could replace it. Default JSON encoding emits ASCII only.
        _ = StrictUtf8.GetByteCount(probe);
        return JsonSerializer.Serialize(new { probe });
    }
}
