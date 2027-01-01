using System.Runtime.Versioning;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.S3Probe;

internal sealed record Candidate(int Pid, DateTime? StartedUtc, bool? PathMatches)
{
    public bool PidAbove65535 => Pid > ushort.MaxValue;
}

internal sealed record ProbeReport(string Status, Candidate[]? Candidates = null, Candidate? Target = null,
    int? IpidPid = null, string? Version = null, bool? DcomParent = null, bool? Ready = null,
    bool? ProcessEnded = null, int? HResult = null, bool? StartedAfterActivation = null)
{
    public int? MatchingCount => Candidates?.Count(candidate => candidate.PathMatches == true);
}

[SupportedOSPlatform("windows")]
internal sealed record ProbeSystem(Func<Candidate[]> Census, Func<int, ProcessLease> Pin, Func<ProcessLease> Launch,
    Func<DispatchComSession> Activate, Func<nint, int?> ProxyPid, Func<int, bool> UniquePidHint,
    Func<int, bool?> HasDcomParent, Func<Version?> ReadVersion);

[SupportedOSPlatform("windows")]
internal sealed class ProbeRun(ProbeSystem system, Version approvedVersion, ProbeDeadline deadline,
    TextReader input, Action<ProbeReport> progress)
{
    private static readonly TimeSpan ReadyInterval = TimeSpan.FromMilliseconds(250);

    public static ProbeRun ForWindows(RegisteredContract contract, ProbeDeadline deadline, TextReader input,
        Action<ProbeReport> progress) => new(new(
            () => ProcessLease.Census(contract.ExecutablePath), pid => ProcessLease.Pin(pid, contract.ExecutablePath),
            () => ProcessLease.Launch(contract.ExecutablePath), () => DispatchComSession.Open(contract),
            DispatchNative.ProxyPid, ProcessLease.UniquePidHint, LaunchParent.IsDcomLaunch,
            () => ProcessEvidence.ReadVersion(contract.ExecutablePath)), contract.FileVersion, deadline, input, progress);

    public ProbeReport Execute(string command)
    {
        var before = system.Census();
        if (command == "look")
            return new("look", before);
        if (before.Length != 0)
            return new("already_running", before);
        deadline.RequireTime();
        return command == "start" ? StartCom() : StartNormal();
    }

    private ProbeReport StartCom()
    {
        var activatedAt = DateTime.UtcNow;
        ProcessLease? process = null;
        try
        {
            ProbeReport result;
            using (var session = system.Activate())
            {
                var target = Single(system.Census());
                if (target is not null)
                    process = system.Pin(target.Pid);
                result = UseStarted(session, process, activatedAt);
            }
            return process is null ? result : Observe(result, process);
        }
        finally
        {
            process?.Dispose();
        }
    }

    private ProbeReport UseStarted(DispatchComSession session, ProcessLease? process, DateTime activatedAt)
    {
        var proof = Prove(session, process);
        if (!proof.Matches)
            return proof.Report with { Status = "process_mismatch" };

        var evidence = proof.Report with
        {
            DcomParent = system.HasDcomParent(process!.Identity.Pid),
            StartedAfterActivation = process.Identity.StartedUtc > activatedAt,
        };
        if (!WaitReady(session))
            return evidence with { Status = "not_ready", Ready = false };
        evidence = evidence with { Ready = session.Reached?.FileVersion == approvedVersion };
        progress(evidence with { Status = "awaiting_input" });
        string? line = input.ReadLine();
        if (line != "quit")
            return evidence with { Status = ReleaseStatus(line) };

        var current = Prove(session, process);
        var report = evidence with { Candidates = current.Report.Candidates, IpidPid = current.Report.IpidPid, Version = current.Report.Version };
        return Quit(session, report, current.Matches && evidence.DcomParent == true
            && evidence.StartedAfterActivation == true && evidence.Ready == true);
    }

    private ProbeReport StartNormal()
    {
        using var process = system.Launch();
        var started = new ProbeReport("awaiting_input", Target: process.Identity);
        progress(started);
        string? line = input.ReadLine();
        if (line != "quit")
            return Observe(started with { Status = ReleaseStatus(line) }, process);

        var before = system.Census();
        if (!Fits(process, before))
            return Observe(started with { Status = "process_mismatch", Candidates = before }, process);

        deadline.RequireTime();
        ProbeReport result;
        using (var session = system.Activate())
        {
            var proof = Prove(session, process);
            if (proof.Report.Candidates!.Any(candidate => candidate.Pid != process.Identity.Pid && candidate.PathMatches != false))
                result = proof.Report with { Status = "unexpected_start" };
            else
                result = Quit(session, proof.Report, proof.Matches);
        }
        return Observe(result, process);
    }

    private ProbeReport Quit(DispatchComSession session, ProbeReport report, bool eligible)
    {
        if (!eligible)
            return report with { Status = "quit_refused" };
        deadline.RequireTime();
        try
        {
            NativeQuit.Invoke(session.Proxy);
            return report with { Status = "quit" };
        }
        catch (Exception error)
        {
            return report with { Status = "quit_outcome_unknown", HResult = error.HResult };
        }
    }

    private Proof Prove(DispatchComSession session, ProcessLease? process)
    {
        deadline.RequireTime();
        int? pid = system.ProxyPid(session.Proxy);
        var version = system.ReadVersion();
        var candidates = system.Census();
        bool matches = process is not null && pid == process.Identity.Pid && !process.Identity.PidAbove65535
            && version == approvedVersion && system.UniquePidHint(process.Identity.Pid) && Fits(process, candidates);
        return new(matches, new("evidence", candidates, process?.Identity, pid, version?.ToString()));
    }

    private ProbeReport Observe(ProbeReport report, ProcessLease process)
    {
        // Leave a small budget for returning and emitting the final observation.
        var remaining = deadline.Remaining - TimeSpan.FromMilliseconds(50);
        bool ended = remaining > TimeSpan.Zero ? process.Wait(remaining) : !process.IsAlive;
        return report with { ProcessEnded = ended };
    }

    private bool WaitReady(DispatchComSession session)
    {
        while (deadline.Remaining > ReadyInterval)
        {
            if (session.CheckReady())
                return true;
            Thread.Sleep(ReadyInterval);
        }
        return false;
    }

    private static bool Fits(ProcessLease process, Candidate[] candidates) =>
        process.Identity == Single(candidates) && process.IsAlive;

    private static Candidate? Single(Candidate[] candidates) =>
        candidates is [{ PathMatches: true, StartedUtc: not null } only] ? only : null;

    private static string ReleaseStatus(string? line) => line is null or "release" ? "released" : "invalid_input";

    private sealed record Proof(bool Matches, ProbeReport Report);
}
