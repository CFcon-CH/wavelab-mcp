using System.Text;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Tests.Release;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Session.Tests.Journal;

/// <summary>
/// Tells the start of a line that a <see cref="BridgeRun"/> was appending from any other damage. Only its two random numbers
/// are unknown, everything else in the line follows from the entries before it.
/// </summary>
internal static class TornLine
{
    private const int HashLength = 64;
    private static readonly string NoId = Guid.Empty.ToString();
    private static readonly DateTimeOffset At = new ManualClock().GetUtcNow();

    /// <summary>Appended are only an intent in a free session and the process of an open order.</summary>
    public static bool IsPossible(JournalState state, ReadOnlySpan<byte> rest)
    {
        // One character per byte, whatever the bytes are.
        string text = Encoding.Latin1.GetString(rest);
        return state.Phase == OrderPhase.Free ? IsIntent(state, text) : IsProcess(state, text);
    }

    private static bool IsProcess(JournalState state, string text)
    {
        var entry = new ProcessRecord(state.NextSeq, state.Order!.RequestId, BridgeRun.WaveLab);
        return state.Fits(entry) && IsStart(text, Line(state, entry));
    }

    private static bool IsIntent(JournalState state, string text)
    {
        var entry = new IntentRecord(state.NextSeq, Guid.Empty, Guid.Empty, state.Generation, EffectClass.None, At, BridgeRun.Bridge);
        string line = Line(state, entry);
        int request = line.IndexOf(NoId, StringComparison.Ordinal);
        int operation = line.LastIndexOf(NoId, StringComparison.Ordinal);
        if (ReadId(text, request) is not { } requestId || ReadId(text, operation) is not { } operationId)
            return false;

        entry = entry with { RequestId = requestId, OperationId = operationId };
        line = Line(state, entry);
        // The hash covers both numbers. Before they are complete only its spelling can be checked.
        if (text.Length < operation + NoId.Length)
        {
            string hash = text[..Math.Min(text.Length, HashLength)];
            if (!hash.All(char.IsAsciiHexDigitLower))
                return false;
            line = hash + line[hash.Length..];
        }
        return state.Fits(entry) && IsStart(text, line);
    }

    private static string Line(JournalState state, JournalRecord entry) => Encoding.Latin1.GetString(state.Format(entry));

    private static bool IsStart(string text, string line) =>
        text.Length > 0 && text.Length < line.Length && line.StartsWith(text, StringComparison.Ordinal);

    /// <summary>The number at this place, missing digits as zeros. Null if it is none.</summary>
    private static Guid? ReadId(string text, int start)
    {
        string found = text[Math.Min(text.Length, start)..Math.Min(text.Length, start + NoId.Length)];
        return Guid.TryParseExact(found + NoId[found.Length..], "D", out var id) ? id : null;
    }
}
