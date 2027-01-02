using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.S3Probe;

internal sealed record ClassCensus(Candidate[] Targets, int WaveLabCount, int StartupCount);
internal sealed record ClassMeasurement(string ClassName, int ActivationHResult, bool? SameProcess, StartProofFailure? ProofFailure,
    long ElapsedMs, int Before, int ImmediatelyAfter, int AfterRelease, int PeakAfterRelease, long ObservedMs);
internal sealed record ClassProbeSystem(Func<ClassCensus> Census, Func<Guid, (int HResult, nint Proxy)> Activate, Func<nint, int?> ProxyPid,
    Func<nint, int, StartProofFailure?> Callback, Func<int, bool> UniquePidHint, int DirectPidLimit = ushort.MaxValue);

[SupportedOSPlatform("windows")]
internal sealed class ClassProbe(string expectedPath, ClassProbeSystem system, ProbeDeadline deadline,
    Action<ProbeReport> progress, TimeSpan watch)
{
    internal const string StartupProcessName = "WaveLab Startup";
    // Same fixed class IDs as CarrierReadSequence. This probe must never run that sequence.
    private static readonly (string Name, Guid Id)[] Classes =
    [
        ("InnerScript", new("1bf7e784-2fc1-4ef6-bbfa-b8ca9cac5c48")),
        ("AudioFile", new("3c47a6a9-52b1-450f-8ca4-3fa8e4d48a6b")),
    ];
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan OutputMargin = TimeSpan.FromMilliseconds(50);
    private const uint LocalServer = 4;
    private static readonly Guid DispatchId = new("00020400-0000-0000-C000-000000000046");
    private static readonly nint Ole = NativeLibrary.Load("ole32.dll", typeof(ClassProbe).Assembly, DllImportSearchPath.System32);
    private static readonly CreateInstance CoCreate = Marshal.GetDelegateForFunctionPointer<CreateInstance>(NativeLibrary.GetExport(Ole, "CoCreateInstance"));

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateInstance(in Guid id, nint outer, uint context, in Guid iid, out nint proxy);

    internal static (int HResult, nint Proxy) ActivateDispatch(Guid id)
    {
        int hr = CoCreate(id, 0, LocalServer, DispatchId, out nint proxy);
        return (hr, proxy);
    }

    internal static ClassProbe ForWindows(string path, ProbeDeadline deadline, Action<ProbeReport> progress) =>
        new(path, new(() => ProcessLease.CensusClasses(path), ActivateDispatch, DispatchNative.ProxyPid,
            DispatchNative.CheckCallbackPid, ProcessLease.UniquePidHint), deadline, progress, TimeSpan.FromSeconds(10));

    internal ProbeReport Run()
    {
        var before = system.Census();
        int helperPeak = before.StartupCount;
        if (before is not { WaveLabCount: 1, Targets: [{ PathMatches: true, StartedUtc: not null } target] })
            return Report("classes_refused", [], helperPeak) with { WaveLabCount = before.WaveLabCount };
        using var original = ProcessLease.Pin(target.Pid, expectedPath);
        var results = new List<ClassMeasurement>();
        foreach (var (name, id) in Classes)
        {
            before = system.Census();
            helperPeak = Math.Max(helperPeak, before.StartupCount);
            if (!OnlyOriginal(before, original))
                return Report("classes_changed", [.. results], helperPeak);
            var (measurement, observedHelpers, changed, complete) = Measure(name, id, before, original);
            results.Add(measurement);
            helperPeak = Math.Max(helperPeak, observedHelpers);
            progress(Report("class_observed", [measurement], helperPeak));
            if (changed)
                return Report("classes_changed", [.. results], helperPeak);
            if (!complete)
                return Report("deadline_outcome_unknown", [.. results], helperPeak);
        }
        return Report("classes_observed", [.. results], helperPeak);
    }

    private (ClassMeasurement Measurement, int HelperPeak, bool Changed, bool Complete) Measure(string name, Guid id,
        ClassCensus before, ProcessLease original)
    {
        var elapsed = Stopwatch.StartNew();
        nint proxy = 0;
        StartProofFailure? failure = null;
        bool? same = null;
        int hr;
        ClassCensus after;
        try
        {
            deadline.RequireTime();
            (hr, proxy) = system.Activate(id);
            after = system.Census();
            if (hr >= 0 && proxy != 0)
                (same, failure) = Prove(proxy, after.Targets, original);
            else if (hr >= 0)
                failure = new(StartProofStep.Activation, StartProofStatus.Unavailable);
        }
        finally
        {
            if (proxy != 0)
                Marshal.Release(proxy);
        }
        long elapsedMs = elapsed.ElapsedMilliseconds;
        var (last, peak, helpers, changed, observedMs, complete) = ObserveAfterRelease(original);
        return (new(name, hr, same, failure, elapsedMs, before.WaveLabCount, after.WaveLabCount, last, peak, observedMs),
            Math.Max(after.StartupCount, helpers), changed || !OnlyOriginal(after, original), complete);
    }

    private (bool? SameProcess, StartProofFailure? Failure) Prove(nint proxy, Candidate[] candidates, ProcessLease original)
    {
        StartProofFailure failure = new(StartProofStep.Ipid, StartProofStatus.Unavailable);
        int? hint;
        try { hint = system.ProxyPid(proxy); }
        catch (ExternalException error) { return (null, failure with { HResult = error.HResult }); }
        if (hint is null or <= 0)
            return (null, failure);
        foreach (var candidate in candidates)
        {
            deadline.RequireTime();
            if (candidate is not { PathMatches: true, StartedUtc: { } started } || !MatchesHint(candidate.Pid, hint.Value))
                continue;
            var stamp = new ProcessStamp(candidate.Pid, started, expectedPath);
            var evidence = new ProcessEvidence(expectedPath, _ => stamp, _ => hint, system.DirectPidLimit);
            WindowsWaveLabProcess? held = null;
            try
            {
                evidence.CaptureAttempt(proxy, ref held, system.Callback);
                var check = held!.CheckIdentity(stamp) ?? held.CheckRunning();
                if (check is null)
                    return (candidate == original.Identity, null);
                failure = check;
            }
            catch (StartProofException error) { failure = error.Failure; }
            finally { held?.Dispose(); }
        }
        return (null, failure);
    }

    private (int Last, int Peak, int HelperPeak, bool Changed, long ObservedMs, bool Complete) ObserveAfterRelease(ProcessLease original)
    {
        var elapsed = Stopwatch.StartNew();
        int peak = 0, helpers = 0;
        bool changed = false;
        while (true)
        {
            var current = system.Census();
            peak = Math.Max(peak, current.WaveLabCount);
            helpers = Math.Max(helpers, current.StartupCount);
            changed |= !OnlyOriginal(current, original);
            var left = watch - elapsed.Elapsed;
            var budget = deadline.Remaining - OutputMargin;
            if (left <= TimeSpan.Zero || budget <= TimeSpan.Zero)
                return (current.WaveLabCount, peak, helpers, changed, elapsed.ElapsedMilliseconds, left <= TimeSpan.Zero);
            var pause = left < PollInterval ? left : PollInterval;
            Thread.Sleep(budget < pause ? budget : pause);
        }
    }

    private bool MatchesHint(int id, int hint) => id <= system.DirectPidLimit
        ? id == hint && system.UniquePidHint(id)
        : hint == ushort.MaxValue;

    private static bool OnlyOriginal(ClassCensus census, ProcessLease original) =>
        census.WaveLabCount == 1 && census.Targets is [var current] && current == original.Identity && original.IsAlive;

    private static ProbeReport Report(string status, ClassMeasurement[] results, int helpers) =>
        new(status, Classes: results, WaveLabStartupCount: helpers, IgnoredProcessName: StartupProcessName);
}
