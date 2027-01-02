using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class DispatchProcessTests
{
    private static int? MalformedProxyPid(string scenario, int pid)
    {
        byte[] header = new byte[scenario == "short-objref" ? 67 : 68];
        BinaryPrimitives.WriteUInt32LittleEndian(header, scenario == "wrong-signature" ? 0u : 0x574f454du);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), scenario == "wrong-kind" ? 2u : 1u);
        (scenario == "wrong-iid" ? Guid.Empty : new Guid(ComProbe.DispatchId)).ToByteArray().CopyTo(header, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(52), checked((ushort)pid));
        return DispatchNative.ParseProxyPid(header);
    }

    [Fact]
    public void AVariantBoolMustUseTheCanonicalSignedValue()
    {
        Assert.Throws<InvalidOperationException>(() => DispatchNative.DecodeBoolean(11, 1));
    }

    [Theory]
    [InlineData(0, 3u, 65536u, true)]
    [InlineData(1725, 3u, 65536u, false)]
    [InlineData(0, 1u, 65536u, false)]
    [InlineData(0, 3u, 0u, false)]
    [InlineData(0, 3u, 65537u, false)]
    public void CallerMustBeTheFullExpectedPidOverLocalRpc(int status, uint protocol, uint actual, bool matches)
    {
        Assert.Equal(matches, CallbackPidSink.Matches(65536, status, protocol, actual));
    }

    [Theory]
    [InlineData(1725, 3u, 17u, StartProofStatus.Unavailable, unchecked((int)0x800706bd))]
    [InlineData(0, 3u, 0u, StartProofStatus.Unavailable, null)]
    [InlineData(0, 3u, 17u, StartProofStatus.Conflict, null)]
    public void AForeignCallerRequiresAReadablePositivePid(int status, uint protocol, uint actual, StartProofStatus result, int? hr)
    {
        Assert.Equal(new StartProofFailure(StartProofStep.Callback, result, hr), CallbackPidSink.CheckCaller(65536, status, protocol, actual));
    }

    [Fact]
    public void RetainedSinkStillRefusesQueriesAfterOwnerRelease()
    {
        var sink = new CallbackPidSink(Environment.ProcessId);
        nint retained;
        try
        {
            Assert.Equal(0, Marshal.QueryInterface(sink.Pointer, CallbackPidSink.UnknownId, out retained));
        }
        finally { sink.Dispose(); }
        try
        {
            Assert.Equal(CallbackPidSink.NoInterface, Marshal.QueryInterface(retained, CallbackPidSink.PropertySinkId, out nint unexpected));
            Assert.Equal(0, unexpected);
            Assert.False(sink.End(out bool observed));
            Assert.False(observed);
        }
        finally { Marshal.Release(retained); }
    }

    [Fact]
    public void FileWithoutVersionCannotSupplyAProvenBuild()
    {
        string path = Path.GetTempFileName();
        try { Assert.Null(ProcessEvidence.ReadVersion(path)); }
        finally { File.Delete(path); }
        Assert.Throws<FileNotFoundException>(() => ProcessEvidence.ReadVersion(path));
    }
}
