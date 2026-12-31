using System.Diagnostics;
using System.Runtime.CompilerServices;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Session.Tests.Release;
using WaveLab.Mcp.Session.Tests.Setup;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>
/// What a child process does instead of running tests. Everything stays on the first thread, because the module is still
/// being initialised.
/// </summary>
internal static class ChildRoles
{
    public const string Variable = "WAVELAB_S2B_ROLE";
    public const string Held = "held";
    public const string Refused = "refused";

    /// <summary>Put before the step at which half of the next write is stored.</summary>
    public const string TornPrefix = "torn ";

    [ModuleInitializer]
    internal static void Run()
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { } role)
            return;
        Play(role.Split('|'));
        Environment.Exit(0);
    }

    private static void Play(string[] role)
    {
        switch (role)
        {
            case ["wait"]:
                Say(Held);
                break;
            case ["linger"]:
                Console.WriteLine(Held);
                Thread.Sleep(TimeSpan.FromSeconds(60));
                break;
            case ["own", var root, var version]:
                Own(root, version, () => Say(Held));
                break;
            case ["own-with-child", var root, var version]:
                Own(root, version, SayChild);
                break;
            case ["hold", var path]:
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Say(Held);
                break;
            case ["lock-twice", var path]:
                using (FaultyPlatform.Real.Open(path, FileMode.OpenOrCreate))
                    Say(CanOpen(path) ? Held : Refused);
                break;
            case ["setup", var root, var version, var step]:
                Setup(new SessionFolders(root, version), step);
                break;
            case ["order", var root, var version, var step]:
                Order(new SessionFolders(root, version), step);
                break;
            case ["orders", var root, var version]:
                RepeatOrders(new SessionFolders(root, version));
                break;
            case ["release", var root, var version, var step]:
                Release(new SessionFolders(root, version), step);
                break;
            default:
                throw new ArgumentException(string.Join('|', role));
        }
    }

    /// <summary>Tells the parent and waits until it closes the input.</summary>
    private static void Say(string line)
    {
        Console.WriteLine(line);
        Console.In.ReadToEnd();
    }

    private static void Own(string root, string version, Action acquired)
    {
        using var ownership = new SessionOwnership(FaultyPlatform.Real, new SessionFolders(root, version));
        if (ownership.Acquire() is null)
            acquired();
        else
            Say(Refused);
    }

    private static void SayChild()
    {
        var start = new ProcessStartInfo("dotnet", [typeof(ChildRoles).Assembly.Location]) { RedirectStandardInput = true };
        start.Environment[Variable] = "linger";
        start.RedirectStandardOutput = true;
        using var child = Process.Start(start)!;
        child.StandardOutput.ReadLine();
        Say(child.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static bool CanOpen(string path)
    {
        try
        {
            FaultyPlatform.Real.Open(path, FileMode.Open).Dispose();
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Ends this process without any clean-up when the step is reached.</summary>
    private static FaultyPlatform StopAt(string step)
    {
        var platform = new FaultyPlatform();
        if (step.StartsWith(TornPrefix, StringComparison.Ordinal))
        {
            string name = step[TornPrefix.Length..];
            platform.Opening = (path, mode) => FaultyPlatform.Label(path) == name
                ? new TornStream(path, mode, Stop) : FaultyPlatform.Real.Open(path, mode);
        }
        platform.Step = reached =>
        {
            if (reached == step)
                Stop();
        };
        return platform;
    }

    private static void Stop()
    {
        using var self = Process.GetCurrentProcess();
        self.Kill();
        Thread.Sleep(Timeout.Infinite);
    }

    private static void Setup(SessionFolders folders, string step)
    {
        var platform = StopAt(step);
        using var ownership = new SessionOwnership(platform, folders);
        ownership.Acquire();
        var setup = new SessionSetup(ownership, folders, platform, TimeProvider.System);
        Console.WriteLine(setup.InstallAsync(new Answers()).GetAwaiter().GetResult());
    }

    private static void Order(SessionFolders folders, string step)
    {
        var platform = StopAt(step);
        using var bridge = new BridgeRun(folders, platform);
        platform.Step("ready");
        bridge.Dispatch();
        platform.Step("called");
        bridge.Identify();
        platform.Step("returned");
        bridge.Check();
        platform.Step("checked");
        bridge.Close();
        platform.Step("closed");
    }

    private static void RepeatOrders(SessionFolders folders)
    {
        using var bridge = new BridgeRun(folders);
        Console.WriteLine(Held);
        while (bridge.Dispatch() is null && bridge.Identify() is null && bridge.Check() is null)
            bridge.Close();
    }

    private static void Release(SessionFolders folders, string step)
    {
        using var bridge = new BridgeRun(folders, StopAt(step));
        bridge.EndOldProcesses();
        bridge.Reconciliation.IsAvailable = true;
        bridge.Reconciliation.EffectProven = true;
        bridge.Release.ProveExecutionEndedAsync().GetAwaiter().GetResult();
        bridge.Release.ReconcileAsync(requestedInBridgeApp: true).GetAwaiter().GetResult();
    }
}
