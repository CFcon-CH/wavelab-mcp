using System.Text.Json;
using WaveLab.Mcp.Carrier.Templates;

namespace WaveLab.Mcp.Carrier.Tests.Templates;

public sealed class ScriptTemplatesTests
{
    [Theory]
    [InlineData("\"); throw 1; // \u2028\u2029\n🌊\0|`\\</script>")]
    [InlineData("}; montage.moveClip(0,0); /*")]
    public void InjectionLikeTextChangesOnlyOneAsciiJsonLiteral(string value)
    {
        Check(ScriptTemplates.SelfTest, "function carrierSelfTest() { var input = ",
            "; return { probe: input.probe }; }", "probe", value);
        Check(ScriptTemplates.MontageOverview, "function montageOverview(montage) { var input = ",
            "; return { probe: input.probe, tracks: montage.numTracks(), channels: montage.numChannels() }; }", "probe", value);
    }

    [Theory]
    [InlineData(0xd800)]
    [InlineData(0xdc00)]
    public void NeverSerializesAnIsolatedSurrogateAsReplacementText(int codeUnit)
    {
        var text = new string((char)codeUnit, 1);
        Assert.ThrowsAny<ArgumentException>(() => ScriptTemplates.SelfTest(text));
        Assert.ThrowsAny<ArgumentException>(() => ScriptTemplates.MontageOverview(text));
    }

    private static void Check(Func<string, string> render, string before, string after, string key, string value)
    {
        var rendered = render(value);
        Assert.StartsWith(before, rendered, StringComparison.Ordinal);
        Assert.EndsWith(after, rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("activeMontage", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("activeWave", rendered, StringComparison.Ordinal);
        var literal = rendered[before.Length..^after.Length];
        Assert.All(literal, character => Assert.InRange(character, ' ', '~'));
        using var data = JsonDocument.Parse(literal);
        Assert.Single(data.RootElement.EnumerateObject());
        Assert.Equal(value, data.RootElement.GetProperty(key).GetString());
    }
}
