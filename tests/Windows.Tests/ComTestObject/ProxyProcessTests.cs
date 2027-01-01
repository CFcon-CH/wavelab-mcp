using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class ProxyProcessTests
{
    [Fact]
    public async Task MarshaledDispatchIdentifiesTheChildThatAnswers()
    {
        Guid clsid = Guid.NewGuid();
        using var server = ChildRoles.StartServer(clsid, ProbeMode.Normal);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        try
        {
            Assert.StartsWith("server-init=0x0000000", await server.StandardOutput.ReadLineAsync(token));
            Assert.Equal("register=0x00000000", await server.StandardOutput.ReadLineAsync(token));
            int? observed = null;
            using var host = new StaComHost(() =>
            {
                Marshal.ThrowExceptionForHR(ComProbe.Create(clsid, out nint proxy));
                try
                {
                    observed = ReadProxyPid(proxy);
                    Marshal.ThrowExceptionForHR(ComProbe.Ping(proxy));
                }
                finally
                {
                    Marshal.Release(proxy);
                }
                return new CompletedProbe();
            }, TimeProvider.System, TimeSpan.FromSeconds(10));
            var activation = await host.ActivateAsync().WaitAsync(token);
            Assert.Equal("factory-entered", await server.StandardOutput.ReadLineAsync(token));
            Assert.Equal("server-ping", await server.StandardOutput.ReadLineAsync(token));
            Assert.True(activation.Value);
            Assert.Equal(server.Id, observed);
        }
        finally
        {
            server.StandardInput.Close();
            if (!server.HasExited)
                server.Kill();
            await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static int ReadProxyPid(nint proxy)
    {
        var ole = NativeLibrary.Load("ole32.dll", typeof(ProxyProcessTests).Assembly, DllImportSearchPath.System32);
        try
        {
            Marshal.ThrowExceptionForHR(Export<CreateStream>(ole, "CreateStreamOnHGlobal")(0, 1, out var stream));
            try
            {
                Marshal.ThrowExceptionForHR(Export<MarshalInterface>(ole, "CoMarshalInterface")(stream, new Guid(ComProbe.DispatchId), proxy, 0, 0, 0));
                try
                {
                    stream.Stat(out var stat, 1);
                    Assert.True(stat.cbSize >= 64);
                    stream.Seek(0, 0, 0);
                    byte[] header = new byte[64];
                    stream.Read(header, header.Length, 0);
                    Assert.Equal(0x574f454dU, BinaryPrimitives.ReadUInt32LittleEndian(header));
                    Assert.Equal(1U, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)));
                    return BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(52));
                }
                finally
                {
                    stream.Seek(0, 0, 0);
                    Marshal.ThrowExceptionForHR(Export<ReleaseData>(ole, "CoReleaseMarshalData")(stream));
                }
            }
            finally
            {
                Marshal.ReleaseComObject(stream);
            }
        }
        finally
        {
            NativeLibrary.Free(ole);
        }
    }

    private static T Export<T>(nint ole, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(ole, name));

    private delegate int CreateStream(nint memory, int deleteOnRelease, [MarshalAs(UnmanagedType.Interface)] out IStream stream);
    private delegate int MarshalInterface(IStream stream, in Guid iid, nint proxy, uint context, nint reserved, uint flags);
    private delegate int ReleaseData(IStream stream);

    private sealed class CompletedProbe : IComSession
    {
        public bool CheckReady() => true;
        public void Dispose() { }
    }
}
