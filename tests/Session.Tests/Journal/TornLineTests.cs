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

    private static JournalState AfterOrder(Guid id) => After(Setup, Intent(2, id), Process with { RequestId = id },
        Result with { RequestId = id }, Closed with { RequestId = id });

    [Fact]
    public void EveryStartOfTheNextLineIsPossible()
    {
        AssertEveryStart(After(Setup), Intent(2, A));
        AssertEveryStart(After(Setup, Intent(2, A)), Process);
        AssertEveryStart(AfterOrder(A), Intent(6, B));
    }

    /// <summary>A number that is still incomplete is no repetition, whatever its missing digits would have to be.</summary>
    [Theory]
    [InlineData("12345678-1234-4234-8234-123456789ab0", "12345678-1234-4234-8234-123456789ab1")]
    [InlineData("12345678-1234-4000-8000-000000000000", "12345678-1234-4000-8000-000000000001")]
    [InlineData("00000000-0000-4000-8000-000000000000", "12345678-1234-4234-8234-123456789ab1")]
    public void ANewNumberMayStartLikeAnOldOne(string old, string next) =>
        AssertEveryStart(AfterOrder(Guid.Parse(old)), Intent(6, Guid.Parse(next)));

    [Fact]
    public void ACompleteRepeatedNumberIsNoStart()
    {
        AssertPossibleBefore(35, A, AfterOrder(A), Intent(6, B) with { RequestId = A });
        AssertPossibleBefore(35, A, AfterOrder(A), Intent(6, B) with { OperationId = A });
    }

    /// <summary>The bridge takes both numbers from <see cref="Guid.NewGuid"/>, so version and variant are fixed.</summary>
    [Theory]
    [InlineData("12345678-1234-5234-8234-123456789ab1", 14)]
    [InlineData("12345678-1234-0234-8234-123456789ab1", 14)]
    [InlineData("12345678-1234-4234-7234-123456789ab1", 19)]
    [InlineData("12345678-1234-4234-c234-123456789ab1", 19)]
    public void ANumberOfAnotherKindIsNoStart(string number, int digit)
    {
        var id = Guid.Parse(number);
        AssertPossibleBefore(digit, id, After(Setup), Intent(2, B) with { RequestId = id });
        AssertPossibleBefore(digit, id, After(Setup), Intent(2, B) with { OperationId = id });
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

    /// <summary>The line is possible until this digit of the number is there, and never again after it.</summary>
    private static void AssertPossibleBefore(int digit, Guid id, JournalState state, JournalRecord next)
    {
        byte[] line = state.Format(next);
        int end = Encoding.Latin1.GetString(line).IndexOf(id.ToString(), StringComparison.Ordinal) + digit;
        for (int length = 1; length < line.Length; length++)
            Assert.True(TornLine.IsPossible(state, line.AsSpan(0, length)) == (length <= end), $"Length {length}, digit at {end}");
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
