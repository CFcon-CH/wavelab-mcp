using ModelContextProtocol.Client;

namespace WaveLab.Mcp.App.Clients;

internal enum ConnectionFinding
{
    /// <summary>First on purpose: a value nobody set must never read as a success.</summary>
    NoAdapter,
    NoBridge,
    Works,

    /// <summary>There is no readable extension that starts the installed adapter.</summary>
    NoExtension,
}

/// <summary>
/// Starts the adapter like a client does and asks both tools. This proves adapter and bridge, not that a client uses them.
/// </summary>
internal static class ConnectionCheck
{
    /// <summary>The adapter connects in the background, so the first answers may come before the connection.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    public static async Task<ConnectionFinding> RunAsync(string adapter, TimeSpan limit)
    {
        var finding = ConnectionFinding.NoAdapter;
        using var stop = new CancellationTokenSource(limit);
        try
        {
            var transport = new StdioClientTransport(new StdioClientTransportOptions { Command = adapter });
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: stop.Token).ConfigureAwait(false);
            while (finding != ConnectionFinding.Works)
            {
                var status = await client.CallToolAsync("wavelab_status", cancellationToken: stop.Token).ConfigureAwait(false);
                var diagnosis = await client.CallToolAsync("diagnostics", cancellationToken: stop.Token).ConfigureAwait(false);
                finding = new[] { status, diagnosis }.Any(answer => answer.IsError == true) ? ConnectionFinding.NoBridge : ConnectionFinding.Works;
                await Task.Delay(Pause, stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // The last finding counts. Without an answer there is no adapter.
        }
        return finding;
    }
}
