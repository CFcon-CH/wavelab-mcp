using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Measuring is off and no file is reachable. The choice in the bridge app replaces both sides together.</summary>
public sealed class NoChosenFolder : IAudioFileAccess, IMeasurementSwitch
{
    CancellationToken IMeasurementSwitch.Selection => new(canceled: true);

    public AudioFileOpening Open(string path, CancellationToken cancellationToken) =>
        new(null, new MeasurementFailure(ErrorCode.MeasurementOff, null));
}
