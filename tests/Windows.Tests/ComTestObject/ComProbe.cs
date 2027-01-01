using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class ComProbe
{
    public const string DispatchId = "00020400-0000-0000-C000-000000000046";
    public const string FactoryId = "00000001-0000-0000-C000-000000000046";
    private const uint LocalServer = 4;
    private const uint MultipleUse = 1;
    private static readonly nint Ole = NativeLibrary.Load("ole32.dll", typeof(ComProbe).Assembly, DllImportSearchPath.System32);

    public static int Initialize(uint apartment) => Export<InitializeCall>("CoInitializeEx")(0, apartment);
    public static void Uninitialize() => Export<UninitializeCall>("CoUninitialize")();

    public static int Register(in Guid clsid, out uint cookie)
    {
        nint factory = Marshal.GetComInterfaceForObject(new ProbeFactory(), typeof(IProbeFactory));
        try
        {
            return Export<RegisterCall>("CoRegisterClassObject")(clsid, factory, LocalServer, MultipleUse, out cookie);
        }
        finally
        {
            Marshal.Release(factory);
        }
    }

    public static int Revoke(uint cookie) => Export<RevokeCall>("CoRevokeClassObject")(cookie);

    public static int Find(in Guid clsid, out nint factory) =>
        Export<FindCall>("CoGetClassObject")(clsid, LocalServer, 0, new Guid(FactoryId), out factory);

    public static int Create(nint factory, out nint instance) =>
        Method<CreateCall>(factory, 3)(factory, 0, new Guid(DispatchId), out instance);

    public static int Ping(nint instance)
    {
        var arguments = new DISPPARAMS();
        return Method<InvokeCall>(instance, 6)(instance, 1, Guid.Empty, 0, 1, ref arguments, 0, 0, 0);
    }

    private static T Export<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(Ole, name));

    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), IntPtr.Size * slot));

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int InitializeCall(nint reserved, uint apartment);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void UninitializeCall();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int RegisterCall(in Guid clsid, nint factory, uint context, uint flags, out uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int RevokeCall(uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int FindCall(in Guid clsid, uint context, nint reserved, in Guid iid, out nint factory);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateCall(nint self, nint outer, in Guid iid, out nint instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int InvokeCall(nint self, int member, in Guid iid, uint locale, ushort flags, ref DISPPARAMS arguments,
        nint result, nint exception, nint argumentError);
}

[ComVisible(true)]
[Guid(ComProbe.FactoryId)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProbeFactory
{
    [PreserveSig]
    int CreateInstance(nint outer, in Guid iid, out nint instance);

    [PreserveSig]
    int LockServer(int @lock);
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ProbeFactory : IProbeFactory
{
    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0)
            return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        Console.WriteLine("factory-entered");
        Console.Out.Flush();
        nint unknown = Marshal.GetIUnknownForObject(new ProbeDispatch());
        try
        {
            return Marshal.QueryInterface(unknown, iid, out instance);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public int LockServer(int @lock) => 0;
}

[ComVisible(true)]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IProbeDispatch
{
    [DispId(1)]
    void Ping();
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IProbeDispatch))]
public sealed class ProbeDispatch : IProbeDispatch
{
    public void Ping()
    {
        Console.WriteLine("server-ping");
        Console.Out.Flush();
    }
}
