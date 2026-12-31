using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;

namespace WaveLab.Mcp.Transport.Tests.Listener;

internal static class SocketEvidence
{
    public static IPEndPoint[] Listeners() => OperatingSystem.IsMacOS()
        ? MacListeners()
        : IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();

    private static IPEndPoint[] MacListeners()
    {
        var options = new ProcessStartInfo("/usr/sbin/netstat") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string argument in new[] { "-an", "-p", "tcp" })
            options.ArgumentList.Add(argument);
        using Process process = Process.Start(options)!;
        string stdout = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(5000));
        Assert.Equal(0, process.ExitCode);
        var result = new List<IPEndPoint>();
        foreach (string line in stdout.Split('\n'))
        {
            string[] columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 6 || columns[5] != "LISTEN")
                continue;
            string local = columns[3];
            int separator = local.LastIndexOf('.');
            Assert.True(separator > 0);
            int port = int.Parse(local[(separator + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            if (port != 7730)
                continue;
            string address = local[..separator];
            IPAddress ip = address == "*" ? (columns[0] == "tcp6" ? IPAddress.IPv6Any : IPAddress.Any) : IPAddress.Parse(address);
            result.Add(new IPEndPoint(ip, port));
        }
        return [.. result];
    }
}
