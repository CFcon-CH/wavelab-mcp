namespace WaveLab.Mcp.Bridge.Loudness.Service;

/// <summary>Whether measuring is on. Only the bridge app changes it, and no answer ever tells which folder is chosen.</summary>
public interface IMeasurementSwitch
{
    /// <summary>
    /// Stands for the folder chosen now. It is cancelled at once when the user turns measuring off or chooses again, and it is
    /// already cancelled while no folder is chosen. A new one is handed out only after the file access knows the new folder.
    /// </summary>
    CancellationToken Selection { get; }
}
