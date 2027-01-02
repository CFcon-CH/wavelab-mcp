using System.Runtime.Versioning;
using System.Text.Json;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Transport.Listener;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.App.Tests;

/// <summary>
/// The composition of the product with real journal files in a folder of its own, never in those of the user. Only the port and
/// the list of processes are replaced.
/// </summary>
public sealed class ReadingPermissionTests : IDisposable, IReadConfirmation
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly JsonElement StartAllowed = JsonSerializer.SerializeToElement(new { allow_start = true });
    private readonly string root = Directory.CreateTempSubdirectory("wavelab-read-").FullName;
    private Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> send = null!;
    private ConnectionReports reports = null!;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task AValidPermissionToReadStillDoesNotReachWaveLab()
    {
        // Only Windows has the permission. ProgramTests shows that the window does not offer it elsewhere.
        if (!OperatingSystem.IsWindows())
            return;
        await RunAsync(Compose(), async host =>
        {
            Assert.True(host.Read().OffersReading);
            Assert.Equal(SetupOutcome.Completed, (await host.AllowReadingAsync(this)).Outcome);
        });
        string[] permitted = ReadFiles();
        Assert.NotEmpty(permitted);

        var parts = Compose();
        // Comes first, so that a failing test never starts WaveLab.
        AssertOutOfReach(parts);
        await RunAsync(parts, async host =>
        {
            Assert.Equal((BlockScope.None, null, false), (host.Read().Status.Block, host.Read().BlockReason, host.Read().OffersReading));
            var connection = Guid.NewGuid();
            reports.Began(connection);
            var answer = await send(connection, new OrderRequest(Guid.NewGuid(), Guid.NewGuid(), "connect", StartAllowed), CancellationToken.None)
                .AsTask().WaitAsync(Limit);
            reports.Ended(connection);

            Assert.Equal(ErrorCode.ProfileMismatch, Assert.IsType<OrderFailed>(answer).Code);
            Assert.Equal((SessionState.Disconnected, null), (host.Read().Status.State, host.Read().Queue.Running));
        });
        // The journal gets an entry before every handoff. Without a new one nothing was handed over.
        Assert.Equal(permitted, ReadFiles());
    }

    public Task<bool> AskAsync() => Task.FromResult(true);

    /// <summary>Profile and platform are two locks. Each one is checked alone, because the other would hide that it is open.</summary>
    internal static void AssertOutOfReach(HostParts parts)
    {
        Assert.Equal(ErrorCode.ProfileMismatch, parts.Capabilities.Find("connect")!.Block);
        var order = new Order(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "connect", EffectClass.None, StartAllowed);
        Assert.Equal(ErrorCode.ProfileMismatch, parts.Permission.Check(order));
    }

    private static async Task RunAsync(HostParts parts, Func<BridgeHost, Task> use)
    {
        var host = new BridgeHost(parts);
        try
        {
            await use(host);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [SupportedOSPlatform("windows")]
    private HostParts Compose()
    {
        var platform = HostPlatforms.Detect();
        var folders = new SessionFolders(root, SessionFolders.PilotVersion);
        var parts = new HostParts(platform, new SessionOwnership(platform, folders), folders, HostPlatforms.CurrentProcess())
        {
            Listen = ListenAsync,
            ReadProcesses = () => new Dictionary<int, string> { [Environment.ProcessId] = "test" },
        };
        return Program.ForWindows(parts, new FolderChoice(Path.Combine(root, "folder.txt"), _ => (null, null)),
            ConnectionProfile.Unqualified, null);
    }

    private string[] ReadFiles() => [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(file => $"{file}: {Convert.ToHexString(File.ReadAllBytes(file))}")];

    private async Task<ErrorCode?> ListenAsync(ISessionOwnership ownership,
        Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports connections, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        send = dispatch;
        reports = connections;
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return null;
    }
}
