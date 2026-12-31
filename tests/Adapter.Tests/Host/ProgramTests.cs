using System.Diagnostics;

namespace WaveLab.Mcp.Adapter.Tests.Host;

public sealed class ProgramTests
{
    [Fact]
    public async Task AdapterRunsAsItsOwnProcessAndKeepsStandardOutputEmpty()
    {
        using var adapter = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "Adapter.dll")])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        adapter.StandardInput.Close();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            string output = await adapter.StandardOutput.ReadToEndAsync(limit.Token);
            await adapter.WaitForExitAsync(limit.Token);

            Assert.Equal("", output);
            Assert.Equal(0, adapter.ExitCode);
        }
        finally
        {
            adapter.Kill();
        }
    }
}
