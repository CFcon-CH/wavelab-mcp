using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>Every method that returns a code returns null on success. The bridge never creates a journal.</summary>
public interface IJournal
{
    /// <summary>Why no work is allowed at the moment, or null.</summary>
    ErrorCode? FindBlock();

    IReadOnlyList<JournalEntry> ReadOpen();

    /// <summary>Durable when it returns. Must succeed before activation, readiness check or execution.</summary>
    ErrorCode? RecordIntent(JournalEntry intent);

    ErrorCode? RecordProcess(Guid requestId, ProcessIdentity process);

    /// <summary>Publishes result and journal state together. A failure after execution means an unknown outcome.</summary>
    ErrorCode? Publish(JournalEntry outcome);
}
