using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.ComHost;

/// <summary>Owns the local-server IDispatch reference on the StaComHost worker.</summary>
[SupportedOSPlatform("windows")]
internal sealed class DispatchComSession : IComSession
{
    private readonly ProcessEvidence evidence;
    private readonly nint proxy;
    private readonly Func<nint, int, bool> proveCallback;
    private ProcessImage? reached;

    internal DispatchComSession(nint proxy, ProcessEvidence evidence, Func<nint, int, bool> proveCallback)
    {
        this.proxy = proxy;
        this.evidence = evidence;
        this.proveCallback = proveCallback;
    }

    // Supply this cached, immutable value to ConnectionProfile.Check; it does not call COM.
    public ProcessImage? Reached => Volatile.Read(ref reached);

    // Read work borrows this handle on the STA; neither readiness nor disposal can replace it mid-order.
    internal WindowsWaveLabProcess? CarrierProcess => Reached?.Process;
    internal bool IsReadyForCarrier() => DispatchNative.IsReady(proxy);
    internal bool ProveCarrierReference(nint reference, WindowsWaveLabProcess process) =>
        evidence.ProvePeer(reference, process.Id, proveCallback);

    public static DispatchComSession Open(RegisteredContract contract) =>
        Open(contract, ProcessEvidence.Sample, DispatchNative.ProxyPid, DispatchNative.ProveCallbackPid);

    internal static DispatchComSession Open(RegisteredContract contract, Func<string, ProcessStamp?> sample,
        Func<nint, int?> proxyPid, Func<nint, int, bool> proveCallback, int directPidLimit = ushort.MaxValue,
        Func<int, SafeProcessHandle>? openProcess = null)
    {
        var evidence = new ProcessEvidence(contract.ExecutablePath, sample, proxyPid, directPidLimit, openProcess: openProcess);
        return new(DispatchNative.Activate(contract.ClassId), evidence, proveCallback);
    }

    public bool CheckReady()
    {
        ClearEvidence();
        try { return CheckWithEvidence(); }
        catch (COMException failure) when (ProcessEvidence.IsBusy(failure)) { return false; }
    }

    private bool CheckWithEvidence()
    {
        var before = evidence.Capture(proxy, proveCallback);
        try
        {
            bool ready = DispatchNative.IsReady(proxy);
            if (ready && before is not null && evidence.Confirm(proxy, before, proveCallback) is { } confirmed)
            {
                Volatile.Write(ref reached, confirmed);
                before = null; // The cached image now owns the handle.
            }

            // A definitive proof failure leaves Reached empty. Once IsReady is true,
            // verification rejects that attempt; until then, keep the normal poll.
            return ready;
        }
        finally
        {
            before?.Dispose();
        }
    }

    private void ClearEvidence() => Interlocked.Exchange(ref reached, null)?.Process!.Dispose();

    public void Dispose()
    {
        try { ClearEvidence(); }
        finally { Marshal.Release(proxy); }
    }
}
