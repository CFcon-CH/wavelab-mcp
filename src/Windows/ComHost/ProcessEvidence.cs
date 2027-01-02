using System.Diagnostics;
using System.Runtime.Versioning;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.ComHost;

internal sealed record ProcessStamp(int Id, DateTime Started, string Path);

[SupportedOSPlatform("windows")]
internal sealed class ProcessEvidence(string expectedPath, Func<string, ProcessStamp?> sample, Func<nint, int?> proxyPid,
    int directPidLimit = ushort.MaxValue, Func<string, Version?>? readVersion = null)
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
            held = new(ProcessNative.OpenForObservation(stamp.Id), stamp.Id);
            if (!held.Matches(stamp) || !ProvePeer(proxy, stamp.Id, proveCallback))
                return null;

            var proven = held;
            held = null;
            return proven;
        }
        catch (Exception)
        {
            // Failure to obtain evidence is not a failure of activation or invocation.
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
        catch (Exception)
        {
            // Confirmation is evidence collection, never a COM call failure.
            return null;
        }
    }

    private ProcessStamp? SampleExpected()
    {
        var stamp = sample(expectedPath);
        return stamp is { Id: > 0 } && string.Equals(stamp.Path, expectedPath, StringComparison.OrdinalIgnoreCase) ? stamp : null;
    }

    private bool ProvePeer(nint proxy, int processId, Func<nint, int, bool> proveCallback)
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
            return new(candidate.Id, candidate.StartTime.ToUniversalTime(), candidate.MainModule!.FileName);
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
