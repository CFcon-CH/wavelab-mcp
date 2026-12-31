using System.Diagnostics;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>A second real process that runs one of the <see cref="ChildRoles"/>.</summary>
internal sealed class ChildProcess : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private readonly Process process;
    private bool disposed;

    public ChildProcess(string[] role, params (string Name, string Value)[] environment)
    {
        var start = new ProcessStartInfo("dotnet", [typeof(ChildProcess).Assembly.Location])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        start.Environment[ChildRoles.Variable] = string.Join('|', role);
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        process = Process.Start(start)!;
    }

    public int Id => process.Id;

    /// <summary>A regular end returns 0 and an unhandled exception another code.</summary>
    public bool WasKilled => process.ExitCode is 137 or -1;

    public async Task<string?> ReadLineAsync() => await process.StandardOutput.ReadLineAsync().WaitAsync(Limit);

    /// <summary>Lets a waiting role go on to its regular end.</summary>
    public async Task FinishAsync()
    {
        process.StandardInput.Close();
        await WaitAsync();
        Assert.Equal(0, process.ExitCode);
    }

    public Task WaitAsync() => process.WaitForExitAsync().WaitAsync(Limit);

    /// <summary>Hard end without any clean-up in the child.</summary>
    public async Task KillAsync()
    {
        process.Kill();
        await WaitAsync();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        if (!process.HasExited)
            process.Kill();
        process.Dispose();
    }
}
