using System.Text;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Tests.Release;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Session.Tests.Journal;

/// <summary>The abort tests accept an unreadable journal only through this check, so it must refuse all other damage.</summary>
public sealed class TornLineTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly SetupRecord Setup = new(1, A, "13", SetupBasis.Proven, 1);
    private static readonly ProcessRecord Process = new(3, A, BridgeRun.WaveLab);
    private static readonly ResultRecord Result = new(4, A, false, true, null, 1);
    private static readonly ClosedRecord Closed = new(5, A, true, true, null, 1);

    private static IntentRecord Intent(long seq, Guid id) =>
        new(seq, id, id, 1, EffectClass.None, new ManualClock().GetUtcNow(), BridgeRun.Bridge);

    private static JournalState After(params JournalRecord[] entries)
    {
        var state = new JournalState();
        foreach (var entry in entries)
        {
            Assert.True(state.Fits(entry));
            state.Apply(entry, state.Format(entry));
        }
        return state;
    }

    [Fact]
    public void EveryStartOfTheNextLineIsPossible()
    {
        AssertEveryStart(After(Setup), Intent(2, A));
        AssertEveryStart(After(Setup, Intent(2, A)), Process);
        AssertEveryStart(After(Setup, Intent(2, A), Process, Result, Closed), Intent(6, B));
    }

    [Theory]
    [InlineData("")]
    [InlineData("n")]
    [InlineData("A")]
    [InlineData("not a journal record")]
    public void OtherBytesAreNoStart(string rest)
    {
        Assert.False(TornLine.IsPossible(After(Setup), Encoding.UTF8.GetBytes(rest)));
        Assert.False(TornLine.IsPossible(After(Setup, Intent(2, A)), Encoding.UTF8.GetBytes(rest)));
    }

    [Fact]
    public void AnEntryThatCannotFollowIsNoStart()
    {
        var free = After(Setup);
        AssertNoStart(free, Process with { Seq = 2 });
        AssertNoStart(free, Intent(3, A));
        AssertNoStart(free, Intent(2, A) with { Generation = 2 });
        AssertNoStart(free, Intent(2, A) with { Bridge = BridgeRun.WaveLab });

        var open = After(Setup, Intent(2, A));
        AssertNoStart(open, Intent(3, B));
        AssertNoStart(open, Process with { RequestId = B });
        AssertNoStart(open, Process with { Process = new ProcessIdentity(7, BridgeRun.WaveLab.StartedAt) });
        AssertNoStart(open, Result with { Seq = 3 });

        AssertNoStart(After(Setup, Intent(2, A), Process), Process with { Seq = 4 });
        AssertNoStart(After(Setup, Intent(2, A), Process, Result, Closed), Intent(6, A));
    }

    /// <summary>Each single byte of a torn line counts. Only inside the random numbers can another one be right as well.</summary>
    [Fact]
    public void AChangedByteIsNoStart()
    {
        AssertEveryByteCounts(After(Setup), Intent(2, A));
        AssertEveryByteCounts(After(Setup, Intent(2, A)), Process);

        byte[] half = After(Setup).Format(Intent(2, A))[..100];
        for (int i = 0; i < half.Length; i++)
            Assert.False(TornLine.IsPossible(After(Setup), Changed(half, i)), $"Byte {i}");
    }

    private static void AssertEveryStart(JournalState state, JournalRecord next)
    {
        byte[] line = state.Format(next);
        for (int length = 1; length < line.Length; length++)
            Assert.True(TornLine.IsPossible(state, line.AsSpan(0, length)), $"Length {length}");
        Assert.False(TornLine.IsPossible(state, line));
    }

    private static void AssertNoStart(JournalState state, JournalRecord entry) =>
        Assert.False(TornLine.IsPossible(state, state.Format(entry).AsSpan()[..^1]));

    /// <summary>With complete numbers the hash covers them too.</summary>
    private static void AssertEveryByteCounts(JournalState state, JournalRecord next)
    {
        byte[] line = state.Format(next)[..^1];
        for (int i = 0; i < line.Length; i++)
            Assert.False(TornLine.IsPossible(state, Changed(line, i)), $"Byte {i}");
    }

    private static byte[] Changed(byte[] line, int position)
    {
        byte[] changed = [.. line];
        changed[position] = (byte)'x';
        return changed;
    }
}
