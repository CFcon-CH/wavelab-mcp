using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IProbeDispatch))]
public sealed class ReadApplicationProbe : IProbeDispatch
{
    private readonly Func<bool> checkReady;

    internal ReadApplicationProbe(Func<bool> checkReady) => this.checkReady = checkReady;

    public void Ping() => throw new NotSupportedException();
    public bool IsReady() => checkReady();
    public void Quit() => throw new NotSupportedException();
}

[ComVisible(true)]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IReadScriptProbe
{
    [DispId(1)]
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool Execute([MarshalAs(UnmanagedType.BStr)] string path);
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IReadScriptProbe))]
public sealed class ReadScriptProbe : IReadScriptProbe
{
    private readonly Func<string, bool> execute;

    internal ReadScriptProbe(Func<string, bool> execute) => this.execute = execute;

    public bool Execute(string path) => execute(path);
}

[ComVisible(true)]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IReadAudioProbe
{
    [DispId(1)]
    void Open([MarshalAs(UnmanagedType.BStr)] string path);

    [DispId(2)]
    void Close();

    [DispId(5)]
    void SaveAs([MarshalAs(UnmanagedType.BStr)] string path, [MarshalAs(UnmanagedType.BStr)] string format);
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IReadAudioProbe))]
public sealed class ReadAudioProbe : IReadAudioProbe
{
    private readonly Action<string> record;

    internal ReadAudioProbe(Action<string> record) => this.record = record;

    public void Open(string path) => record($"open:{path}");
    public void Close() => record("close");
    public void SaveAs(string path, string format) => record($"save:{path}:{format}");
}
