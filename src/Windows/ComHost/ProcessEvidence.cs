using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.ComHost;

internal sealed record ProcessStamp(int Id, DateTime Started, string Path);

[SupportedOSPlatform("windows")]
internal sealed class ProcessEvidence(string expectedPath, Func<string, ProcessStamp?> sample, Func<nint, int?> proxyPid,
    int directPidLimit = ushort.MaxValue, Func<string, Version?>? readVersion = null, Func<int, SafeProcessHandle>? openProcess = null)
{
    public WindowsWaveLabProcess? Capture(nint proxy, Func<nint, int, bool> proveCallback)
    {
        WindowsWaveLabProcess? held = null;
        try
        {
            var stamp = SampleExpected();
            if (stamp is null)
                return null;

            // Pin before the first COM proof. Reopening by the proven PID afterwards cannot identify the same object.
            held = new((openProcess ?? ProcessNative.OpenForObservation)(stamp.Id), stamp.Id);
            if (!held.Matches(stamp) || !ProvePeer(proxy, stamp.Id, proveCallback))
                return null;

            var proven = held;
            held = null;
            return proven;
        }
        catch (Exception failure) when (!IsBusy(failure))
        {
            // Other proof failures cannot be retried as COM busy.
            return null;
        }
        finally
        {
            held?.Dispose();
        }
    }

    public ProcessImage? Confirm(nint proxy, WindowsWaveLabProcess before, Func<nint, int, bool> proveCallback)
    {
        try
        {
            var after = SampleExpected();
            if (after is null || !before.Matches(after) || !ProvePeer(proxy, after.Id, proveCallback))
                return null;
            if ((readVersion ?? ReadVersion)(after.Path) is not { } version || !before.IsRunning)
                return null;
            return new(after.Path, version) { Process = before };
        }
        catch (Exception failure) when (!IsBusy(failure))
        {
            // No evidence can be transferred to the session on failure.
            return null;
        }
    }

    internal static bool IsBusy(Exception failure) => failure is COMException com && IsBusy(com.HResult);

    internal static bool IsBusy(int hr) => hr is PlatformErrors.CallRejected or PlatformErrors.RetryLater;

    private ProcessStamp? SampleExpected()
    {
        var stamp = sample(expectedPath);
        return stamp is { Id: > 0 } && string.Equals(stamp.Path, expectedPath, StringComparison.OrdinalIgnoreCase) ? stamp : null;
    }

    internal bool ProvePeer(nint proxy, int processId, Func<nint, int, bool> proveCallback)
    {
        int? hint = proxyPid(proxy);
        if (processId <= directPidLimit)
            return hint == processId;
        return hint == ushort.MaxValue && proveCallback(proxy, processId);
    }

    internal static ProcessStamp? Sample(string expectedPath)
    {
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(expectedPath));
        try
        {
            if (candidates.Length != 1)
                return null;

            var candidate = candidates[0];
            return new(candidate.Id, candidate.StartTime.ToUniversalTime(), candidate.Modules[0].FileName);
        }
        finally
        {
            foreach (var candidate in candidates)
                candidate.Dispose();
        }
    }

    internal static Version? ReadVersion(string path)
    {
        var version = FileVersionInfo.GetVersionInfo(path);
        if (string.IsNullOrWhiteSpace(version.FileVersion))
            return null;
        return new(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart);
    }
}
