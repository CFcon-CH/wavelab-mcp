using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Session.Release;

/// <summary>There is no implementation in the product. S3 may be able to provide one.</summary>
public interface IActivationEvidence
{
    /// <summary>True only if every possible activation of this order has demonstrably ended and no new one can follow.</summary>
    Task<bool> AllEndedAsync(JournalEntry entry);
}
