namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>Compares an unsettled order with WaveLab. Allowed only by OrderEvidence.AllowsReconciliation.</summary>
public interface IReconciliation
{
    /// <summary>False as long as no comparison is implemented. The block stays in place then.</summary>
    bool IsAvailable { get; }

    /// <summary>True only if the effect of the order is proven. The order itself is never repeated.</summary>
    Task<bool> ProveEffectAsync(JournalEntry entry);
}
