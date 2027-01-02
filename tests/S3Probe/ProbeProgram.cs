using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.S3Probe;

internal static class ProbeProgram
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            return WriteFinal(new("unsupported_platform"));
        if (args is not [var command, var seconds] || command is not ("look" or "start" or "start-normal" or "classes")
            || !int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out int limit)
            || limit is < 1 or > 1800)
            return WriteFinal(new("invalid_arguments"));
        return RunWindows(command, TimeSpan.FromSeconds(limit));
    }

    [SupportedOSPlatform("windows")]
    private static int RunWindows(string command, TimeSpan limit)
    {
        var deadline = new ProbeDeadline(limit);
        var output = new object();
        bool finished = false;
        void Progress(ProbeReport report)
        {
            lock (output)
            {
                if (!finished && deadline.Remaining > TimeSpan.Zero)
                    Write("progress", report);
            }
        }

        var result = ProbeDeadline.RunBounded(deadline, () => Execute(command, deadline, Progress), sta: command != "look");
        lock (output)
        {
            finished = true;
            return WriteFinal(result);
        }
    }

    [SupportedOSPlatform("windows")]
    private static ProbeReport Execute(string command, ProbeDeadline deadline, Action<ProbeReport> progress)
    {
        var contract = WaveLabConnection.ReadRegistration();
        if (contract is null || command != "look" && VersionProfile.CheckRegistration(contract, WaveLabConnection.Approved).Status != ProfileStatus.Match)
            return new("profile_mismatch");
        if (command == "classes")
            return ClassProbe.ForWindows(contract.ExecutablePath, deadline, progress).Run();
        return ProbeRun.ForWindows(contract, deadline, Console.In, progress).Execute(command);
    }

    private static int WriteFinal(ProbeReport report)
    {
        Write("result", report);
        return report.Status switch
        {
            "look" or "quit" or "released" or "classes_observed" => 0,
            "invalid_arguments" or "unsupported_platform" => 2,
            "deadline_outcome_unknown" => 4,
            _ => 3,
        };
    }

    private static void Write(string kind, ProbeReport report)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { kind, report }, Json));
        Console.Out.Flush();
    }
}
