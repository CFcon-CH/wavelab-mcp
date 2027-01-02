using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Transport.Listener;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Profile;
using WaveLab.Mcp.Windows.Tests.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class ConnectionTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan StartLimit = DeadlineTable.Get(DeadlineKind.TotalStart).Limit;
    private static readonly Version Version = new(1, 2, 3);

    [Theory]
    [InlineData("ready", "ready", null)]
    [InlineData("different-process", "reconciliation_required", "verification_failed")]
    [InlineData("no-process-proof", "reconciliation_required", "outcome_unknown")]
    [InlineData("denied", "reconciliation_required", "access_denied")]
    [InlineData("lost-com", "reconciliation_required", "outcome_unknown")]
    [InlineData("timeout", "reconciliation_required", "outcome_unknown")]
    public async Task AdapterReportsOnlyWhatTheAttemptProved(string scenario, string state, string? error)
    {
        Guid clsid = Guid.NewGuid();
        ProbeMode mode = scenario switch { "timeout" => ProbeMode.Blocked, "denied" => ProbeMode.Denied, _ => ProbeMode.Normal };
        using var server = ChildRoles.StartServer(clsid, mode);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        string root = Directory.CreateTempSubdirectory("wavelab-s3c-").FullName;
        var clock = new ReadinessResultTests.PollingClock();
        int opens = 0;
        using var com = new StaComHost(() =>
        {
            Interlocked.Increment(ref opens);
            return ProbeSession.Open(clsid, text =>
            {
                // End only the fixture process after the factory returned a live proxy and before the readiness invocation.
                if (scenario == "lost-com" && text.StartsWith("activate=", StringComparison.Ordinal))
                {
                    server.Kill();
                    Assert.True(server.WaitForExit((int)Watchdog.TotalMilliseconds));
                }
            });
        }, TimeProvider.System, StartLimit);
        try
        {
            Assert.StartsWith("server-init=0x0000000", await LineAsync(server, timeout.Token));
            Assert.Equal("register=0x00000000", await LineAsync(server, timeout.Token));
            string image = server.MainModule!.FileName;
            var contract = new RegisteredContract(clsid, image, Version, Guid.NewGuid(), "1.2", "fixture.tlb", "fixture-hash");
            var approved = new ApprovedBuild(clsid, Version, contract.TypeLibraryId, contract.TypeLibraryVersion, contract.TypeLibraryHash);
            var profile = ConnectionProfile.Check(contract, approved, () => scenario switch
            {
                "different-process" => new ProcessImage(image, new Version(1, 2, 4)),
                "no-process-proof" => null,
                _ => new ProcessImage(image, Version),
            });
            Assert.Null(profile.Block);
            await ThroughAdapterAsync(root, clock, profile, com, async (host, client, token) =>
            {
                Assert.Contains(await client.ListToolsAsync(cancellationToken: token), tool => tool.Name == "connect");
                await RefusedAsync(client, "start_forbidden", token);
                Assert.Equal(0, Volatile.Read(ref opens));
                var connected = await client.CallToolAsync("connect", new Dictionary<string, object?> { ["allow_start"] = true }, cancellationToken: token);
                Assert.NotEqual(true, connected.IsError);
                Assert.Equal("connecting", Data(connected).GetProperty("state").GetString());
                Assert.Equal("factory-entered", await LineAsync(server, token));

                if (scenario == "timeout")
                {
                    var pending = Data(await client.CallToolAsync("check_ready", cancellationToken: token));
                    Assert.Equal("connecting", pending.GetProperty("state").GetString());
                    Assert.False(pending.GetProperty("version_verified").GetBoolean());
                    Assert.Equal(1, Volatile.Read(ref opens));
                    clock.ExpireStart();
                }
                else if (mode == ProbeMode.Normal && scenario != "lost-com")
                    Assert.Equal("server-ping", await LineAsync(server, token));

                if (scenario == "no-process-proof")
                {
                    Assert.True(await clock.NextPollAsync().WaitAsync(token));
                    var diagnostics = Data(await client.CallToolAsync("diagnostics", cancellationToken: token));
                    Assert.Equal(JsonValueKind.Object, diagnostics.GetProperty("start_proof").GetProperty("value").ValueKind);
                    clock.ExpireStart();
                }

                var final = await WaitForAsync(client, state, token);
                Assert.Equal(error, final.GetProperty("block").GetString());
                Assert.Equal(error is null, final.GetProperty("version_verified").GetBoolean());
                Assert.Equal(error is null ? Version.ToString() : null, final.GetProperty("wavelab_version").GetString());
                while (host.Read().Queue.Running is not null)
                    await Task.Delay(20, token);
                if (error is null)
                    await RefusedAsync(client, "start_forbidden", token);
                else
                    Assert.Equal(BlockScope.Session, host.Read().Status.Block);
                Assert.Equal(1, Volatile.Read(ref opens));
            }, scenario == "different-process"
                ? () => new StartProofFailure(StartProofStep.Version, StartProofStatus.Conflict) : null, timeout.Token);
        }
        finally
        {
            com.Dispose();
            if (!server.HasExited)
                server.Kill();
            await server.WaitForExitAsync().WaitAsync(Watchdog);
            await com.Completion.WaitAsync(Watchdog);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RegistrationMismatchCannotReleaseTheToolsOrVerifyTheInstance()
    {
        var contract = new RegisteredContract(Guid.NewGuid(), "fixture.exe", Version, Guid.NewGuid(), "1.2", "fixture.tlb", "observed");
        var approved = new ApprovedBuild(contract.ClassId, Version, contract.TypeLibraryId, contract.TypeLibraryVersion, "different");
        var profile = ConnectionProfile.Check(contract, approved, () => new ProcessImage(contract.ExecutablePath, Version));
        Assert.Equal(ErrorCode.ProfileMismatch, profile.Block);
        Assert.Null(profile.VerifyProcess());
        Assert.Null(ConnectionProfile.Unqualified.VerifyProcess());
    }

    private static async Task ThroughAdapterAsync(string root, TimeProvider clock, ConnectionProfile profile, StaComHost com,
        Func<BridgeHost, McpClient, CancellationToken, Task> run, Func<StartProofFailure?>? readFailure, CancellationToken token)
    {
        var platform = HostPlatforms.Detect();
        var folders = new SessionFolders(root, SessionFolders.PilotVersion);
        using (var setup = new SessionOwnership(platform, folders))
        {
            Assert.Null(setup.Acquire());
            Assert.Equal(SetupOutcome.Completed, await new SessionSetup(setup, folders, platform, clock).InstallAsync(new FixtureProof()));
        }

        var parts = new HostParts(platform, new SessionOwnership(platform, folders), folders, HostPlatforms.CurrentProcess())
        {
            Clock = clock,
            Listen = (ownership, dispatch, reports, _, stop) => BridgeListener.ServeAsync(ownership, dispatch, reports, TimeProvider.System, stop),
        };
        var host = new BridgeHost(ConnectionTools.Register(parts, profile.Block, com, profile.VerifyProcess, readFailure));
        try
        {
            Assert.True(host.Read().Listening);
            var transport = new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [Path.Combine(AppContext.BaseDirectory, "Adapter.dll")],
            });
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: token);
            await WaitForAsync(client, "disconnected", token);
            await run(host, client, token);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private static async Task<JsonElement> WaitForAsync(McpClient client, string state, CancellationToken token)
    {
        while (true)
        {
            var result = await client.CallToolAsync("check_ready", cancellationToken: token);
            if (result.IsError != true && Data(result).GetProperty("state").GetString() == state)
                return Data(result);
            await Task.Delay(20, token);
        }
    }

    private static async Task RefusedAsync(McpClient client, string reason, CancellationToken token)
    {
        var result = await client.CallToolAsync("connect", new Dictionary<string, object?> { ["allow_start"] = false }, cancellationToken: token);
        Assert.Equal(true, result.IsError);
        Assert.StartsWith(reason + ":", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static JsonElement Data(CallToolResult result) => result.StructuredContent!.Value;

    private static async Task<string> LineAsync(Process server, CancellationToken token) =>
        Assert.IsType<string>(await server.StandardOutput.ReadLineAsync(token));

    private sealed class FixtureProof : IFirstInstallationProof
    {
        public Task<bool> ProveAsync() => Task.FromResult(true);
    }
}