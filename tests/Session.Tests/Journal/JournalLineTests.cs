using System.Security.Cryptography;
using System.Text;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Journal;

public sealed class JournalLineTests
{
    private const string SetupJson =
        """{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only","generation":1}""";

    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly SetupRecord Setup = new(1, Id, "13", SetupBasis.ReadOnly, 1);

    [Fact]
    public void ALineHasExactlyOneSpelling()
    {
        byte[] line = JournalLine.Format(Setup, JournalLine.InitialHash);

        Assert.Equal(Line(SetupJson), line);
        Assert.Equal(Setup, JournalLine.Parse(line, JournalLine.InitialHash));
        Assert.Equal(SHA256.HashData([.. new byte[32], .. Encoding.UTF8.GetBytes(SetupJson)]), JournalLine.HashOf(line));
    }

    [Fact]
    public void AnIntentHoldsMetadataOnly()
    {
        var intent = new IntentRecord(2, Id, Id, 1, EffectClass.HelperDocument, BridgeRun.Bridge.StartedAt, BridgeRun.Bridge);

        string line = Encoding.UTF8.GetString(JournalLine.Format(intent, JournalLine.InitialHash));

        Assert.EndsWith("""
             {"type":"intent","v":1,"seq":2,"request_id":"11111111-1111-1111-1111-111111111111","operation_id":"11111111-1111-1111-1111-111111111111","generation":1,"effect":"helper_document","at":"2026-12-31T08:00:00+00:00","bridge":{"id":900001,"started_at":"2026-12-31T08:00:00+00:00"}}
            """ + "\n", line, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryKindIsReadBack()
    {
        JournalRecord[] entries =
        [
            new ProcessRecord(3, Id, BridgeRun.WaveLab),
            new ResultRecord(4, Id, false, true, null, 1),
            new ClosedRecord(5, Id, true, true, ErrorCode.PayloadTooLarge, 1),
            new ProofRecord(6, Id, true, false, ErrorCode.OutcomeUnknown, 2),
            new EffectRecord(7, Id, true, true, ErrorCode.OutcomeUnknown, 3),
        ];

        Assert.All(entries, entry => Assert.Equal(entry,
            JournalLine.Parse(JournalLine.Format(entry, JournalLine.InitialHash), JournalLine.InitialHash)));
    }

    [Theory]
    [InlineData("""{"v":1,"type":"setup","seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only","generation":1}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only","generation":1,"script":"x"}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only"}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","generation":1}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only","generation":1}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"READ_ONLY","generation":1}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only, proven","generation":1}""")]
    [InlineData("""{"type":"setup","v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":0,"generation":1}""")]
    [InlineData("""{"type":"setup", "v":1,"seq":1,"installation":"11111111-1111-1111-1111-111111111111","target":"13","basis":"read_only","generation":1}""")]
    [InlineData("""{"type":"other","v":1,"seq":1}""")]
    [InlineData("""{"v":1,"seq":1}""")]
    [InlineData("null")]
    [InlineData("""{"type":"setup","v":1""")]
    [InlineData("")]
    public void AnyOtherContentIsNoEntry(string json) =>
        Assert.Null(JournalLine.Parse(Line(json), JournalLine.InitialHash));

    [Fact]
    public void HashSeparatorAndLineEndMustMatch()
    {
        byte[] line = JournalLine.Format(Setup, JournalLine.InitialHash);
        byte[] upper = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(line[..64]).ToUpperInvariant());

        Assert.Null(JournalLine.Parse(line, JournalLine.HashOf(line)));
        Assert.Null(JournalLine.Parse([.. upper, .. line[64..]], JournalLine.InitialHash));
        Assert.Null(JournalLine.Parse([.. line[..64], (byte)'\t', .. line[65..]], JournalLine.InitialHash));
        Assert.Null(JournalLine.Parse([.. line[..^1], (byte)'\r', (byte)'\n'], JournalLine.InitialHash));
        Assert.Null(JournalLine.Parse(line.AsSpan()[..^1], JournalLine.InitialHash));
        Assert.Null(JournalLine.Parse([.. line, .. line], JournalLine.InitialHash));
    }

    [Fact]
    public void ALineIsAtMost4096BytesLong()
    {
        int rest = JournalLine.Format(Setup with { Target = "" }, JournalLine.InitialHash).Length;
        byte[] longest = JournalLine.Format(Setup with { Target = new string('1', 4096 - rest) }, JournalLine.InitialHash);
        byte[] tooLong = JournalLine.Format(Setup with { Target = new string('1', 4097 - rest) }, JournalLine.InitialHash);

        Assert.Equal(4096, longest.Length);
        Assert.NotNull(JournalLine.Parse(longest, JournalLine.InitialHash));
        Assert.Null(JournalLine.Parse(tooLong, JournalLine.InitialHash));
    }

    /// <summary>With a correct hash, so that only the content decides.</summary>
    private static byte[] Line(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        string hash = Convert.ToHexStringLower(SHA256.HashData([.. new byte[32], .. bytes]));
        return [.. Encoding.ASCII.GetBytes(hash + " "), .. bytes, (byte)'\n'];
    }
}
