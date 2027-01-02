using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.ComHost;

/// <summary>Owns the local-server IDispatch reference on the StaComHost worker.</summary>
[SupportedOSPlatform("windows")]
internal sealed class DispatchComSession : IComSession
{
    private readonly ProcessEvidence evidence;
    private readonly nint proxy;
    private readonly Func<nint, int, StartProofFailure?> proveCallback;
    private readonly Version expectedVersion;
    private WindowsWaveLabProcess? pinned;
    private StartProofFailure? proofFailure;
    private ProcessImage? reached;

    internal DispatchComSession(nint proxy, ProcessEvidence evidence, Func<nint, int, StartProofFailure?> proveCallback, Version expectedVersion)
    {
        this.proxy = proxy;
        this.evidence = evidence;
        this.proveCallback = proveCallback;
        this.expectedVersion = expectedVersion;
    }

    // These cached values are read after the STA acknowledges the poll; neither getter calls COM.
    public ProcessImage? Reached => Volatile.Read(ref reached);
    public StartProofFailure? ProofFailure => Volatile.Read(ref proofFailure);

    // Carrier work borrows the proven process on the STA and never retries its own peer checks.
    internal WindowsWaveLabProcess? CarrierProcess => Reached?.Process;
    internal bool IsReadyForCarrier() => DispatchNative.IsReady(proxy);
    internal bool ProveCarrierReference(nint reference, WindowsWaveLabProcess process) =>
        evidence.ProvePeer(reference, process.Id, proveCallback);


    // The standalone S3 test tool invokes its test-only command on this exact STA reference.
    internal nint Proxy => proxy;

    public static DispatchComSession Open(RegisteredContract contract) =>
        Open(contract, ProcessEvidence.Sample, DispatchNative.ProxyPid, DispatchNative.CheckCallbackPid);

    internal static DispatchComSession Open(RegisteredContract contract, Func<string, ProcessStamp?> sample,
        Func<nint, int?> proxyPid, Func<nint, int, bool> proveCallback, int directPidLimit = ushort.MaxValue,
        Func<int, SafeProcessHandle>? openProcess = null) =>
        Open(contract, sample, proxyPid, ProcessEvidence.LegacyCallback(proveCallback), directPidLimit, openProcess);

    internal static DispatchComSession Open(RegisteredContract contract, Func<string, ProcessStamp?> sample,
        Func<nint, int?> proxyPid, Func<nint, int, StartProofFailure?> proveCallback, int directPidLimit = ushort.MaxValue,
        Func<int, SafeProcessHandle>? openProcess = null)
    {
        var evidence = new ProcessEvidence(contract.ExecutablePath, sample, proxyPid, directPidLimit, openProcess: openProcess);
        return new(DispatchNative.Activate(contract.ClassId), evidence, proveCallback, contract.FileVersion);
    }

    public bool CheckReady()
    {
        Volatile.Write(ref reached, null);
        Volatile.Write(ref proofFailure, null);
        try { evidence.CaptureAttempt(proxy, ref pinned, proveCallback); }
        catch (StartProofException error)
        {
            var failure = error.Failure;
            Volatile.Write(ref proofFailure, failure);
            if (failure.Status != StartProofStatus.Unavailable)
                return false;
            if (failure.HResult is { } hr && ProcessEvidence.IsBusy(hr))
                return false;
            return DispatchNative.IsReady(proxy);
        }
        if (!DispatchNative.IsReady(proxy))
            return false;
        try
        {
            var confirmed = evidence.ConfirmAttempt(proxy, pinned!, proveCallback);
            if (confirmed.FileVersion == expectedVersion)
                Volatile.Write(ref reached, confirmed);
            else
                Volatile.Write(ref proofFailure, new StartProofFailure(StartProofStep.Version, StartProofStatus.Conflict));
        }
        catch (StartProofException error)
        {
            Volatile.Write(ref proofFailure, error.Failure);
        }
        return true;
    }

    public void Dispose()
    {
        Volatile.Write(ref reached, null);
        try { pinned?.Dispose(); }
        finally { Marshal.Release(proxy); }
    }
}
