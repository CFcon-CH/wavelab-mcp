using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace WaveLab.Mcp.S3Probe;

[SupportedOSPlatform("windows")]
internal sealed class ProcessLease : IDisposable
{
    private readonly Process process;

    private ProcessLease(Process process, string expectedPath, int? fixturePid = null)
    {
        this.process = process;
        ExpectedPath = expectedPath;
        try
        {
            // Materialize and hold the kernel process handle, not just the numeric PID.
            _ = process.SafeHandle;
            var identity = Describe(process, expectedPath);
            Identity = fixturePid.HasValue ? identity with { Pid = fixturePid.Value } : identity;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    public Candidate Identity { get; }
    public string ExpectedPath { get; }
    public bool IsAlive => !process.HasExited;
    public bool Wait(TimeSpan limit) => process.WaitForExit((int)limit.TotalMilliseconds);
    public void Dispose() => process.Dispose();

    public static ProcessLease Pin(int id, string path, int? fixturePid = null) => new(Process.GetProcessById(id), path, fixturePid);

    public static ProcessLease Launch(string path) => new(Process.Start(new ProcessStartInfo(path)
    {
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(path)!,
    }) ?? throw new InvalidOperationException("The process handle is unavailable."), path);

    public static Candidate[] Census(string path)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try
        {
            return processes.Select(process => Describe(process, path)).OrderBy(candidate => candidate.Pid).ToArray();
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    public static bool UniquePidHint(int pid)
    {
        // A different executable can still share the 16-bit hint; check all process numbers.
        var processes = Process.GetProcesses();
        try
        {
            return !processes.Any(process => process.Id != pid && (process.Id & ushort.MaxValue) == pid);
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static Candidate Describe(Process process, string path)
    {
        DateTime? started = TryRead(() => (DateTime?)process.StartTime.ToUniversalTime());
        bool? matches = TryRead(() => process.MainModule?.FileName is { } image
            ? string.Equals(image, path, StringComparison.OrdinalIgnoreCase) : (bool?)null);
        return new(process.Id, started, matches);
    }

    private static T? TryRead<T>(Func<T?> read) where T : struct
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
