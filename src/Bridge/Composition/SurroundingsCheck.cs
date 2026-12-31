using System.Diagnostics;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Looks at the process names of all login sessions and remembers what it found. The adapter of a client does not count.</summary>
public sealed class SurroundingsCheck(Func<IReadOnlyDictionary<int, string>> readProcesses) : ISurroundingsCheck
{
    /// <summary>Name of the bridge program. It begins like WaveLab, so it is compared first.</summary>
    public const string BridgeProcess = "WaveLabMcpBridge";
    private const string WaveLabPrefix = "WaveLab";

    public SurroundingsFinding Finding { get; private set; }

    public Task<bool> AreClearAsync()
    {
        Finding = Look();
        return Task.FromResult(Finding == SurroundingsFinding.Clear);
    }

    public static IReadOnlyDictionary<int, string> ReadProcesses()
    {
        var found = new Dictionary<int, string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
                found[process.Id] = process.ProcessName;
        }
        return found;
    }

    private SurroundingsFinding Look()
    {
        IReadOnlyDictionary<int, string> found;
        try
        {
            found = readProcesses();
        }
        catch (Exception)
        {
            return SurroundingsFinding.Unclear;
        }
        // A complete list contains the process that reads it.
        if (!found.ContainsKey(Environment.ProcessId))
            return SurroundingsFinding.Unclear;
        var others = found.Where(process => process.Key != Environment.ProcessId).Select(process => process.Value)
            .ToLookup(name => name.Equals(BridgeProcess, StringComparison.OrdinalIgnoreCase));
        bool bridge = others[true].Any();
        bool waveLab = others[false].Any(name => name.StartsWith(WaveLabPrefix, StringComparison.OrdinalIgnoreCase));
        return (waveLab, bridge) switch
        {
            (true, true) => SurroundingsFinding.WaveLabAndBridge,
            (true, false) => SurroundingsFinding.WaveLab,
            (false, true) => SurroundingsFinding.OtherBridge,
            _ => SurroundingsFinding.Clear,
        };
    }
}
