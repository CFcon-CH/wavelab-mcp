namespace WaveLab.Mcp.Adapter.Host;

/// <summary>
/// The error channel. Callers pass fixed texts, codes and type names only, never a message, a path or anything a client
/// or the bridge has sent.
/// </summary>
internal sealed class ErrorLog(TextWriter writer)
{
    internal const int MaxLines = 100;
    private int written;

    public void Write(string text)
    {
        if (Interlocked.Increment(ref written) <= MaxLines)
            writer.WriteLine($"wavelab-mcp: {text}");
    }
}
