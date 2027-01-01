using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.ComHost;

/// <summary>Owns the local-server IDispatch reference on the StaComHost worker.</summary>
[SupportedOSPlatform("windows")]
internal sealed class DispatchComSession : IComSession
{
    private readonly ProcessEvidence evidence;
    private readonly nint proxy;
    private ProcessImage? reached;

    private DispatchComSession(nint proxy, ProcessEvidence evidence)
    {
        this.proxy = proxy;
        this.evidence = evidence;
    }

    // Supply this cached, immutable value to ConnectionProfile.Check; it does not call COM.
    public ProcessImage? Reached => Volatile.Read(ref reached);

    // The standalone S3 test tool invokes its test-only command on this exact STA reference.
    internal nint Proxy => proxy;

    public static DispatchComSession Open(RegisteredContract contract) =>
        Open(contract, ProcessEvidence.Sample, DispatchNative.ProxyPid);

    internal static DispatchComSession Open(RegisteredContract contract, Func<string, ProcessStamp?> sample,
        Func<nint, int?> proxyPid)
    {
        var evidence = new ProcessEvidence(contract.ExecutablePath, sample, proxyPid);
        return new(DispatchNative.Activate(contract.ClassId), evidence);
    }

    public bool CheckReady()
    {
        Volatile.Write(ref reached, null);
        var before = evidence.Capture(proxy);
        bool ready = DispatchNative.IsReady(proxy);
        if (ready)
            Volatile.Write(ref reached, evidence.Confirm(proxy, before));

        // This is the raw COM result. ConnectionTools never reports ready without VerifyProcess.
        return ready;
    }

    public void Dispose() => Marshal.Release(proxy);
}
