using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.BuildInfo;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using Xunit.Abstractions;
using ErrorCode = WaveLab.Mcp.Contracts.Errors.ErrorCode;

namespace WaveLab.Mcp.App.Tests;

public sealed class ProgramTests(ITestOutputHelper report)
{
    private const string LastStep = "reopened visible";
    private static readonly string[] Steps = ["closed hidden", LastStep];

    [Fact]
    public void ProductConnectionCompositionRegistersAnUnqualifiedBindingWithoutUnlockingReading()
    {
        var parts = Program.WithConnection(new HostParts(null!, null!, null!, new ProcessIdentity(1, DateTimeOffset.UnixEpoch)));
        Assert.False(parts.ReadingUnlocked);
        ReadingPermissionTests.AssertOutOfReach(parts);
        Assert.False(parts.Permits!(CapabilityName.Connect));
        Assert.False(parts.Permits!(CapabilityName.CheckReady));
        var readiness = parts.ReadReadiness!()!;
        Assert.Equal(SessionState.Disconnected, readiness.State);
        Assert.Null(readiness.WaveLabVersion);
    }

    [Theory]
    [InlineData("carrier_selftest", CapabilityName.CarrierSelftest)]
    [InlineData("montage_overview", CapabilityName.MontageOverview)]
    [InlineData("list_clips", CapabilityName.ListClips)]
    [InlineData("inspect_clip", CapabilityName.InspectClip)]
    public async Task ProductRegistersOnlyAPermanentRefusalForEachRead(string name, CapabilityName capability)
    {
        int processReads = 0;
        var parts = Program.WithConnection(new HostParts(null!, null!, null!, new ProcessIdentity(1, DateTimeOffset.UnixEpoch))
        {
            ReadProcesses = () => { processReads++; return new Dictionary<int, string>(); },
        });
        var read = parts.Capabilities.Find(name);
        Assert.NotNull(read);
        Assert.Equal(name, read.Name);
        Assert.Equal(EffectClass.HelperDocument, read.Effect);
        Assert.Equal(ErrorCode.NotDispatched, read.Block);
        Assert.False(parts.Permits!(capability));
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, name, read.Effect,
            JsonSerializer.SerializeToElement(new { script = "client-supplied text" }));
        Assert.Equal(ErrorCode.NotDispatched, parts.Permission.Check(order));
        Assert.Equal(ErrorCode.NotDispatched, Assert.IsType<OrderFailed>(await read.ExecuteAsync(order)).Code);
        Assert.Equal(0, processReads);
    }

    [Fact]
    public async Task ClosingHidesTheWindowAndOnlyQuitEndsTheProgramAndTheBridge()
    {
        string[] observed = await RunAsync(ChildRoles.Headless, () => Task.CompletedTask);
        Assert.Equal(["start visible", "measuring 0", "reading False", .. Steps, "ended 1"], observed);
    }

    /// <summary>Program, bridge, port, proof of identity and adapter are the real ones. Nothing is set up on the runner.</summary>
    [Fact]
    public async Task TheRealProgramAnswersARealAdapterAndQuits()
    {
        if (OperatingSystem.IsLinux())
        {
            Assert.Throws<PlatformNotSupportedException>(() => Program.Main([]));
            return;
        }
        string[] observed = await RunAsync(ChildRoles.Real, AskThroughTheAdapterAsync);
        // Offered only, nobody clicks it here.
        string[] offers = OperatingSystem.IsWindows() ? ["measuring 1", "reading True"] : ["measuring 0", "reading False"];
        Assert.Equal(["start visible", .. offers, .. Steps, "ended 0"], observed);
    }

    private async Task AskThroughTheAdapterAsync()
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "Adapter.dll")],
        });
        await using var client = await McpClient.CreateAsync(transport);

        var status = await AskAsync(client, "wavelab_status");
        Assert.Equal("disconnected", status.GetProperty("state").GetProperty("value").GetString());
        Assert.Equal("session", status.GetProperty("block_scope").GetProperty("value").GetString());
        Assert.Equal(BridgeBuildInfo.Current.Version, status.GetProperty("bridge_version").GetProperty("value").GetString());

        var diagnosis = await AskAsync(client, "diagnostics");
        Assert.Equal("installation_unproven", diagnosis.GetProperty("session_block").GetProperty("value").GetProperty("code").GetString());
        Assert.All(diagnosis.GetProperty("capabilities").EnumerateArray(),
            capability => Assert.True(capability.GetProperty("block").GetProperty("blocked").GetBoolean()));
        Assert.Equal(["wavelab_status", "diagnostics"], (await client.ListToolsAsync()).Select(tool => tool.Name));

        // The check of the dialog starts the adapter itself, like a client does.
        Assert.Equal(ConnectionFinding.Works, await ConnectionCheck.RunAsync(ClientPlace.ForThisComputer().Adapter, ConnectionCheck.Limit));
    }

    /// <summary>The adapter connects in the background, so the first answers may come before the connection.</summary>
    private async Task<JsonElement> AskAsync(McpClient client, string tool)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var result = await client.CallToolAsync(tool);
            string answer = result.StructuredContent!.Value.GetRawText();
            if (result.IsError != true)
            {
                report.WriteLine($"{tool}: {answer}");
                return result.StructuredContent.Value;
            }
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), answer);
            await Task.Delay(200);
        }
    }

    /// <summary>Returns every line of the program. It quits after <paramref name="whileOpen"/>.</summary>
    private static async Task<string[]> RunAsync(string role, Func<Task> whileOpen)
    {
        using var program = Process.Start(new ProcessStartInfo("dotnet", [typeof(ProgramTests).Assembly.Location])
        {
            Environment = { [ChildRoles.Variable] = role },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var lines = new List<string>();
            while (await program.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                lines.Add(line);
                if (line != LastStep)
                    continue;
                await whileOpen().WaitAsync(limit.Token);
                await program.StandardInput.WriteLineAsync();
            }
            await program.WaitForExitAsync(limit.Token);

            Assert.Equal(0, program.ExitCode);
            return [.. lines];
        }
        finally
        {
            program.Kill();
        }
    }
}
