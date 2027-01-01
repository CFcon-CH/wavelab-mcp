using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>The only way to an audio file. It opens for reading and only inside the folder chosen in the bridge app.</summary>
public interface IAudioFileAccess
{
    /// <summary>
    /// Can hang in a file access, so it must not run on the caller's message loop. A refusal is an answer, not an exception.
    /// Outside the chosen folder the answer is the same whether or not the file exists.
    /// </summary>
    /// <exception cref="OperationCanceledException">Cancelled between two file accesses. A running one is not aborted.</exception>
    AudioFileOpening Open(string path, CancellationToken cancellationToken);
}

/// <summary>Holds either the open file, which the caller disposes, or the reason why there is none.</summary>
public sealed record AudioFileOpening(AudioFileStream? File, MeasurementFailure? Failure);
