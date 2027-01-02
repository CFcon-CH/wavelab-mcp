using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.ComHost;

// The session retains the original. An exported proof owns its own duplicate of that same kernel object.
internal sealed class WindowsWaveLabProcess(SafeProcessHandle handle, int id) : IWaveLabProcess, IDisposable
{
    private readonly object sync = new();

    public bool Matches(ProcessStamp stamp) => !handle.IsInvalid && ProcessNative.Matches(handle, stamp);

    public bool IsRunning => ProcessNative.Poll(handle) == ProcessWait.Running;

    public WindowsWaveLabProcess? Duplicate()
    {
        lock (sync)
        {
            if (handle.IsClosed)
                return null;
            return ProcessNative.Copy(handle) is { } copy ? new(copy, id) : null;
        }
    }

    public WaveLabProcessState Read()
    {
        lock (sync)
        {
            if (handle.IsClosed)
                return WaveLabProcessState.Unknown;
            var before = ProcessNative.Poll(handle);
            if (before == ProcessWait.Exited)
                return WaveLabProcessState.Exited;
            if (before != ProcessWait.Running)
                return WaveLabProcessState.Unknown;

            // The retained handle keeps the process object (and its ID) from being recycled.
            var windows = ProcessNative.ReadWindowState(id);
            return ProcessNative.Poll(handle) switch
            {
                ProcessWait.Exited => WaveLabProcessState.Exited,
                ProcessWait.Running => windows,
                _ => WaveLabProcessState.Unknown,
            };
        }
    }

    public void Dispose()
    {
        lock (sync)
            handle.Dispose();
    }
}
