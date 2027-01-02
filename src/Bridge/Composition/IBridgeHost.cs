using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>What the window may do with the running bridge. No MCP tool leads here.</summary>
public interface IBridgeHost
{
    /// <summary>Reads retained process evidence, never calls COM. May wait briefly for journal admission.</summary>
    BridgeSnapshot Read();

    /// <summary>Submits an explicit local start through the same queue as connect.</summary>
    Task OpenWaveLabAsync();

    /// <summary>Checks local quit policy and closes admission atomically if allowed.</summary>
    WaveLabQuit RequestQuit(bool force);

    /// <summary>First the completion check, then the comparison. The order itself is never repeated.</summary>
    Task<BlockCheck> CheckBlockAsync();

    /// <summary>Changes nothing unless <see cref="BridgeSnapshot.OffersReading"/> is true. Valid after a restart of the bridge.</summary>
    Task<ReadSetup> AllowReadingAsync(IReadConfirmation confirmation);

    /// <summary>Returns in limited time even if a platform call never does. Its intent then stays open in the journal.</summary>
    Task StopAsync();
}
