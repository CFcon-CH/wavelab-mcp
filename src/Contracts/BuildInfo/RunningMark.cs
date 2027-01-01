namespace WaveLab.Mcp.Contracts.BuildInfo;

/// <summary>
/// Tells the setup program that files of this installation are in use. It must not update or remove them until the bridge and
/// every adapter have ended. The name also stands in <c>packaging/windows/setup.iss</c>.
/// </summary>
public static class RunningMark
{
    public const string Name = "CFcon.WaveLabMcpBridge.Running";

    /// <summary>Held until it is disposed or the process ends. Null if there is no mark: it must never keep a program from working.</summary>
    public static IDisposable? Hold(string name = Name)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            return new Mutex(initiallyOwned: false, name);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
