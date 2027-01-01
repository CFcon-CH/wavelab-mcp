using System.Diagnostics;
using System.Runtime.Versioning;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.ComHost;

internal sealed record ProcessStamp(int Id, DateTime Started, string Path);

[SupportedOSPlatform("windows")]
internal sealed class ProcessEvidence(string expectedPath, Func<string, ProcessStamp?> sample, Func<nint, int?> proxyPid)
{
    public ProcessStamp? Capture(nint proxy)
    {
        try
        {
            var process = sample(expectedPath);
            if (process is null || process.Id is <= 0 or > ushort.MaxValue)
                return null;
            if (!string.Equals(process.Path, expectedPath, StringComparison.OrdinalIgnoreCase))
                return null;
            return proxyPid(proxy) == process.Id ? process : null;
        }
        catch (Exception)
        {
            // Failure to obtain evidence is not a failure of activation or invocation.
            return null;
        }
    }

    public ProcessImage? Confirm(nint proxy, ProcessStamp? before)
    {
        if (before is null)
            return null;
        var after = Capture(proxy);
        if (after is null || after.Id != before.Id || after.Started != before.Started)
            return null;
        try
        {
            return ReadVersion(after.Path) is { } version ? new(after.Path, version) : null;
        }
        catch (Exception)
        {
            // Version lookup is also evidence collection, never a COM call failure.
            return null;
        }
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
