using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.ComHost;

// The session retains the original. An exported proof owns its own duplicate of that same kernel object.
internal sealed class WindowsWaveLabProcess(SafeProcessHandle handle, int id) : IWaveLabProcess
{
    private readonly Lock sync = new();

    internal int Id => id;

    public bool Matches(ProcessStamp stamp) => !handle.IsInvalid && ProcessNative.Matches(handle, stamp);

    public bool IsRunning => ProcessNative.Poll(handle) == ProcessWait.Running;

    public StartProofFailure? CheckIdentity(ProcessStamp stamp) =>
        CheckRunning() ?? ProcessNative.CheckIdentity(handle, stamp);

    public StartProofFailure? CheckRunning() => ProcessNative.CheckRunning(handle);

    public WindowsWaveLabProcess? Duplicate() => Duplicate(out _);

    public WindowsWaveLabProcess? Duplicate(out int? hr)
    {
        lock (sync)
        {
            hr = null;
            if (handle.IsClosed)
                return null;
            return ProcessNative.Copy(handle, out hr) is { } copy ? new(copy, id) : null;
        }
    }

    public WaveLabProcessState Read()
    {
        lock (sync)
        {
            if (handle.IsClosed)
                return WaveLabProcessState.Unknown;
            // The retained handle keeps the process object (and its ID) from being recycled.
            return ReadState(() => ProcessNative.Poll(handle), () => ProcessNative.ReadWindowState(id));
        }
    }

    internal static WaveLabProcessState ReadState(Func<ProcessWait> sample, Func<WaveLabProcessState> readWindows)
    {
        var before = sample();
        if (before == ProcessWait.Exited)
            return WaveLabProcessState.Exited;
        if (before != ProcessWait.Running)
            return WaveLabProcessState.Unknown;
        var windows = readWindows();
        return sample() switch
        {
            ProcessWait.Exited => WaveLabProcessState.Exited,
            ProcessWait.Running => windows,
            _ => WaveLabProcessState.Unknown,
        };
    }

    public void Dispose()
    {
        lock (sync)
            handle.Dispose();
    }
}
