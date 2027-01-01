using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>What the window may do with the running bridge. No MCP tool leads here.</summary>
public interface IBridgeHost
{
    /// <summary>Never calls the platform. It can wait briefly for a journal write, so not on the UI thread.</summary>
    BridgeSnapshot Read();

    /// <summary>First the completion check, then the comparison. The order itself is never repeated.</summary>
    Task<BlockCheck> CheckBlockAsync();

    /// <summary>Changes nothing unless <see cref="BridgeSnapshot.OffersReading"/> is true. Valid after a restart of the bridge.</summary>
    Task<ReadSetup> AllowReadingAsync(IReadConfirmation confirmation);

    /// <summary>Returns in limited time even if a platform call never does. Its intent then stays open in the journal.</summary>
    Task StopAsync();
}
