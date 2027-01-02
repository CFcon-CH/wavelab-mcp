using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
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
            CaptureAttempt(proxy, ref held, LegacyCallback(proveCallback));
            var proven = held;
            held = null;
            return proven;
        }
        catch (StartProofException failure) { return LegacyFailure<WindowsWaveLabProcess>(failure); }
        finally
        {
            held?.Dispose();
        }
    }

    public ProcessImage? Confirm(nint proxy, WindowsWaveLabProcess before, Func<nint, int, bool> proveCallback)
    {
        try { return ConfirmAttempt(proxy, before, LegacyCallback(proveCallback)); }
        catch (StartProofException failure) { return LegacyFailure<ProcessImage>(failure); }
    }

    internal static Func<nint, int, StartProofFailure?> LegacyCallback(Func<nint, int, bool> callback) =>
        (proxy, pid) => callback(proxy, pid) ? null : new(StartProofStep.Callback, StartProofStatus.Unavailable);

    private static T? LegacyFailure<T>(StartProofException failure) where T : class
    {
        if (failure.Failure.HResult is { } hr && IsBusy(hr))
            throw new COMException("The process proof call was busy.", hr);
        return null;
    }

    internal void CaptureAttempt(nint proxy, ref WindowsWaveLabProcess? held, Func<nint, int, StartProofFailure?> callback)
    {
        var step = StartProofStep.Sample;
        try
        {
            var stamp = SampleExpected(step);
            // Pin before the first peer proof. All later attempts use this same object.
            step = StartProofStep.ProcessHandle;
            held ??= new((openProcess ?? ProcessNative.OpenForProof)(stamp.Id), stamp.Id);
            Require(held.CheckIdentity(stamp));
            ProvePeer(proxy, stamp.Id, callback);
        }
        catch (Exception error) { throw Classify(error, step, held); }
    }

    internal ProcessImage ConfirmAttempt(nint proxy, WindowsWaveLabProcess held, Func<nint, int, StartProofFailure?> callback)
    {
        var step = StartProofStep.SecondSample;
        try
        {
            var stamp = SampleExpected(step);
            step = StartProofStep.ProcessHandle;
            Require(held.CheckIdentity(stamp));
            ProvePeer(proxy, stamp.Id, callback);
            step = StartProofStep.Version;
            var version = (readVersion ?? ReadVersion)(stamp.Path) ?? throw Failed(step, StartProofStatus.Unavailable);
            Require(held.CheckRunning());
            return new(stamp.Path, version) { Process = held };
        }
        catch (Exception error) { throw Classify(error, step, held); }
    }

    private static StartProofException Classify(Exception error, StartProofStep step, WindowsWaveLabProcess? held)
    {
        var failure = error as StartProofException ?? new StartProofException(new(step, StartProofStatus.Unavailable,
            error is Win32Exception win32 ? unchecked((int)0x80070000) | (win32.NativeErrorCode & 0xffff) : error.HResult));
        // A failed read can be caused by process exit. Never replace the pinned object in that case.
        if (failure.Failure.Status == StartProofStatus.Unavailable && held?.CheckRunning() is { Status: StartProofStatus.Exited } exited)
            return new(exited with { HResult = failure.Failure.HResult });
        return failure;
    }

    private static void Require(StartProofFailure? failure)
    {
        if (failure is not null)
            throw new StartProofException(failure);
    }

    private static StartProofException Failed(StartProofStep step, StartProofStatus status) => new(new(step, status));

    internal static bool IsBusy(Exception failure) => failure is COMException com && IsBusy(com.HResult);

    internal static bool IsBusy(int hr) => hr is PlatformErrors.CallRejected or PlatformErrors.RetryLater;

    private ProcessStamp SampleExpected(StartProofStep step)
    {
        var stamp = sample(expectedPath);
        if (stamp is not { Id: > 0 })
            throw Failed(step, StartProofStatus.Unavailable);
        if (!string.Equals(stamp.Path, expectedPath, StringComparison.OrdinalIgnoreCase))
            throw Failed(step, StartProofStatus.Conflict);
        return stamp;
    }

    private void ProvePeer(nint proxy, int processId, Func<nint, int, StartProofFailure?> proveCallback)
    {
        var step = StartProofStep.Ipid;
        try
        {
            int? hint = proxyPid(proxy);
            if (hint is null or <= 0)
                throw Failed(step, StartProofStatus.Unavailable);
            bool direct = processId <= directPidLimit;
            if (hint != (direct ? processId : ushort.MaxValue))
                throw Failed(step, StartProofStatus.Conflict);
            if (!direct)
            {
                step = StartProofStep.Callback;
                Require(proveCallback(proxy, processId));
            }
        }
        catch (Exception error) when (error is not StartProofException)
        {
            throw new StartProofException(new(step, StartProofStatus.Unavailable, error.HResult));
        }
    }

    internal static ProcessStamp? Sample(string expectedPath)
    {
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(expectedPath));
        try
        {
            if (candidates.Length > 1)
                throw Failed(StartProofStep.Census, StartProofStatus.Conflict);
            if (candidates.Length == 0)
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
