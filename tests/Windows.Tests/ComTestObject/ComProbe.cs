using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

internal static class ComProbe
{
    private static readonly TaskCompletionSource GatedActivation = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static void WaitForGate() => GatedActivation.Task.Wait(TimeSpan.FromSeconds(15));
    internal static void OpenGate() => GatedActivation.TrySetResult();

    public const string DispatchId = "00020400-0000-0000-C000-000000000046";
    public const string FactoryId = "00000001-0000-0000-C000-000000000046";
    private const uint LocalServer = 4;
    private const uint MultipleUse = 1;
    private static readonly nint Ole = NativeLibrary.Load("ole32.dll", typeof(ComProbe).Assembly, DllImportSearchPath.System32);

    public static int Initialize(uint apartment) => Export<InitializeCall>("CoInitializeEx")(0, apartment);
    public static void Uninitialize() => Export<UninitializeCall>("CoUninitialize")();
    public static int ApartmentType()
    {
        Marshal.ThrowExceptionForHR(Export<GetApartment>("CoGetApartmentType")(out int apartment, out _));
        return apartment;
    }

    public static int Register(in Guid clsid, ProbeMode mode, out uint cookie)
    {
        nint factory = Marshal.GetComInterfaceForObject(new ProbeFactory(mode), typeof(IProbeFactory));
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

    public static int Create(in Guid clsid, out nint instance) =>
        Export<CreateCall>("CoCreateInstance")(clsid, 0, LocalServer, new Guid(DispatchId), out instance);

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
    private delegate int GetApartment(out int apartment, out int qualifier);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int RegisterCall(in Guid clsid, nint factory, uint context, uint flags, out uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int RevokeCall(uint cookie);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateCall(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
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
    private readonly ProbeMode mode;

    internal ProbeFactory(ProbeMode mode) => this.mode = mode;

    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0)
            return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        Console.WriteLine("factory-entered");
        Console.Out.Flush();
        if (mode == ProbeMode.Blocked)
            Thread.Sleep(Timeout.Infinite); // Only the disposable test process may be ended.
        if (mode == ProbeMode.Gated)
        {
            ComProbe.WaitForGate();
            return ProbeSession.Unclassified;
        }
        if (mode == ProbeMode.Denied)
            return PlatformErrors.AccessDenied;
        if (mode == ProbeMode.Unknown)
            return ProbeSession.Unclassified;
        object dispatch = mode switch
        {
            ProbeMode.IntegerReady => new IntegerDispatch(),
            ProbeMode.CallbackMeasurement or ProbeMode.CallbackSta or ProbeMode.CallbackMissingPoint or ProbeMode.CallbackSilent
                or ProbeMode.CallbackUnexpectedSuccess or ProbeMode.CallbackRetryLater or ProbeMode.CallbackRejectedAfterQuery
                or ProbeMode.CallbackReadyOnSecondCheck
                => new CallbackDispatch(mode),
            _ => new ProbeDispatch(mode),
        };
        return QueryDispatch(dispatch, iid, out instance);
    }

    internal static nint DispatchPointer(object dispatch, in Guid iid)
    {
        Marshal.ThrowExceptionForHR(QueryDispatch(dispatch, iid, out nint instance), new IntPtr(-1));
        return instance;
    }

    private static int QueryDispatch(object dispatch, in Guid iid, out nint instance)
    {
        nint unknown = Marshal.GetIUnknownForObject(dispatch);
        try { return Marshal.QueryInterface(unknown, iid, out instance); }
        finally { Marshal.Release(unknown); }
    }

    public int LockServer(int @lock) => 0;
}

[ComVisible(true)]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IProbeDispatch
{
    [DispId(1)]
    void Ping();

    [DispId(2)]
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool IsReady();

    [DispId(3)]
    void Quit();
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IProbeDispatch))]
public sealed class ProbeDispatch : IProbeDispatch
{
    private readonly ProbeMode mode;
    private int readinessCalls;

    internal ProbeDispatch(ProbeMode mode) => this.mode = mode;

    public void Ping()
    {
        Console.WriteLine("server-ping");
        Console.Out.Flush();
    }

    public bool IsReady()
    {
        Console.WriteLine($"ready-called={Environment.ProcessId}");
        Console.Out.Flush();
        if (mode == ProbeMode.InvokeDenied)
            throw new COMException("Disposable fixture denied the invocation.", PlatformErrors.AccessDenied);
        return mode != ProbeMode.NotReady && (mode != ProbeMode.DelayedReady || Interlocked.Increment(ref readinessCalls) > 1);
    }

    public void Quit()
    {
        Console.WriteLine("quit-called");
        Console.Out.Flush();
    }
}

[ComVisible(true)]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IIntegerDispatch
{
    [DispId(2)]
    int IsReady();
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IIntegerDispatch))]
public sealed class IntegerDispatch : IIntegerDispatch
{
    public int IsReady() => 1;
}

public enum ProbeMode
{
    Normal,
    Denied,
    Unknown,
    Blocked,
    NotReady,
    DelayedReady,
    IntegerReady,
    InvokeDenied,
    Gated,
    CallbackMeasurement,
    CallbackSta,
    CallbackMissingPoint,
    CallbackSilent,
    CallbackUnexpectedSuccess,
    CallbackRetryLater,
    CallbackRejectedAfterQuery,
    CallbackReadyOnSecondCheck,
}

internal sealed class ProbeSession(nint instance, Action<string> report) : IComSession
{
    public const int Unclassified = unchecked((int)0x80004005);

    public static IComSession Open(Guid clsid, Action<string> report)
    {
        int result = ComProbe.Create(clsid, out nint instance);
        report(ChildRoles.HResult("activate", result));
        RequireSuccess(result);
        return new ProbeSession(instance, report);
    }

    public bool CheckReady()
    {
        int result = ComProbe.Ping(instance);
        report(ChildRoles.HResult("call", result));
        RequireSuccess(result);
        return true;
    }

    public void Dispose() => Marshal.Release(instance);

    private static void RequireSuccess(int result) => Marshal.ThrowExceptionForHR(result, new IntPtr(-1));
}
