using System.Diagnostics;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Transport.Client;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Adapter.Tests.Host;

/// <summary>Speaks MCP line by line, so that every line of the adapter is checked. Works in this process and with a real one.</summary>
internal sealed class TestClient : IAsyncDisposable
{
    public const string Modern = "2026-07-28";
    public static readonly string[] Versions = ["2025-06-18", "2025-11-25", Modern];

    private readonly StreamWriter input;
    private readonly StreamReader output;
    private readonly Func<Task> end;
    private readonly List<string> dialog = [];
    private readonly CancellationTokenSource limit = new(TimeSpan.FromSeconds(60));
    private string? version;
    private int lastId;
    private int returned;
    private bool ended;

    private TestClient(Stream input, Stream output, Func<Task> end)
    {
        this.input = new StreamWriter(input) { AutoFlush = true, NewLine = "\n" };
        this.output = new StreamReader(output);
        this.end = end;
    }

    /// <summary>Everything the adapter has written, line by line.</summary>
    public List<string> Output { get; } = [];

    /// <summary>Messages without an id that arrived so far.</summary>
    public List<JsonElement> Notifications { get; } = [];

    /// <summary>Whether the adapter has announced in the handshake that it reports changes of the list.</summary>
    public bool AnnouncesChanges { get; private set; }

    public StringWriter Errors { get; private init; } = new();

    public static TestClient Start(BridgeClient bridge) => Start(bridge.ConnectOnceAsync);

    /// <param name="tools">Null: only status and diagnostics. Then the adapter asks the bridge nothing on its own, so requests can be counted.</param>
    public static TestClient Start(Func<CancellationToken, Task<(ClientConnection?, Contracts.Errors.ConnectionFailure?)>> connect,
        ToolList? tools = null)
    {
        var toAdapter = new Pipe();
        var fromAdapter = new Pipe();
        var errors = new StringWriter();
        Task running = ServeAsync(connect, tools ?? new ToolList(), toAdapter.Reader.AsStream(), fromAdapter.Writer.AsStream(), errors);
        return new TestClient(toAdapter.Writer.AsStream(), fromAdapter.Reader.AsStream(), () => running) { Errors = errors };
    }

    public static TestClient StartProcess()
    {
        var process = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "Adapter.dll")])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var errors = new StringWriter();
        Task<string> reading = process.StandardError.ReadToEndAsync();
        return new TestClient(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, async () =>
        {
            using (process)
            {
                await process.WaitForExitAsync();
                await errors.WriteAsync(await reading);
                Assert.Equal(0, process.ExitCode);
            }
        })
        { Errors = errors };
    }

    /// <summary>Selects the version. Older ones negotiate it in a handshake, the modern one states it with every request.</summary>
    public async Task<string> NegotiateAsync(string requested)
    {
        if (requested == Modern)
            return version = requested;
        var reply = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = requested,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
        });
        await SendAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        AnnouncesChanges = reply.GetProperty("result").GetProperty("capabilities").GetProperty("tools").TryGetProperty("listChanged", out _);
        return version = reply.GetProperty("result").GetProperty("protocolVersion").GetString()!;
    }

    public Task<JsonElement> CallAsync(string tool, JsonNode? arguments = null)
    {
        var parameters = new JsonObject { ["name"] = tool };
        if (arguments is not null)
            parameters["arguments"] = arguments;
        return RequestAsync("tools/call", parameters);
    }

    /// <summary>Waits for a notification that has not been returned before.</summary>
    public async Task<JsonElement> NextNotificationAsync()
    {
        while (Notifications.Count == returned)
            Assert.True((await ReadAsync()).TryGetProperty("method", out _));
        return Notifications[returned++];
    }

    public async Task<JsonElement> RequestAsync(string method, JsonObject? parameters = null)
    {
        int id = await RequestWithoutReplyAsync(method, parameters);
        var reply = await ReadAsync();
        while (reply.TryGetProperty("method", out _))
            reply = await ReadAsync();
        Assert.Equal(id, reply.GetProperty("id").GetInt32());
        return reply;
    }

    /// <returns>The id of the request.</returns>
    public async Task<int> RequestWithoutReplyAsync(string method, JsonObject? parameters = null)
    {
        int id = ++lastId;
        if (version == Modern)
        {
            parameters ??= [];
            parameters["_meta"] = new JsonObject
            {
                ["io.modelcontextprotocol/protocolVersion"] = Modern,
                ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
            };
        }
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
            request["params"] = parameters;
        await SendAsync(request.ToJsonString());
        return id;
    }

    public Task SendAsync(string line)
    {
        dialog.Add($"STDIN  {line}");
        return input.WriteLineAsync(line.AsMemory(), limit.Token);
    }

    /// <summary>Puts the dialog and each output channel on its own into the test report. Call it after the end of the adapter.</summary>
    public void Record(ITestOutputHelper report)
    {
        report.WriteLine($"== Dialog\n{string.Join('\n', dialog)}\n== STDOUT\n{string.Join('\n', Output)}\n== STDERR\n{Errors}== Ende");
    }

    /// <summary>Next line. Fails if it is anything but a valid MCP message.</summary>
    public async Task<JsonElement> ReadAsync()
    {
        string line = Assert.IsType<string>(await output.ReadLineAsync(limit.Token));
        Output.Add(line);
        dialog.Add($"STDOUT {line}");
        var message = JsonSerializer.Deserialize<JsonElement>(line);
        Assert.Equal("2.0", message.GetProperty("jsonrpc").GetString());
        if (message.TryGetProperty("method", out _))
            Notifications.Add(message);
        else
            Assert.True(message.TryGetProperty("result", out _) ^ message.TryGetProperty("error", out _));
        return message;
    }

    /// <summary>Ends standard input and waits for the adapter to end. Nothing may follow on standard output.</summary>
    public async Task EndAsync()
    {
        if (ended)
            return;
        ended = true;
        await input.DisposeAsync();
        Assert.Equal("", await output.ReadToEndAsync(limit.Token));
        await end().WaitAsync(limit.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await EndAsync();
        output.Dispose();
        limit.Dispose();
    }

    private static async Task ServeAsync(Func<CancellationToken, Task<(ClientConnection?, Contracts.Errors.ConnectionFailure?)>> connect,
        ToolList tools, Stream input, Stream output, StringWriter errors)
    {
        await using var link = new BridgeLink(connect, TimeProvider.System, new ErrorLog(TextWriter.Synchronized(errors)));
        await using var transport = new StreamServerTransport(input, output);
        await AdapterServer.RunAsync(transport, link, tools);
    }
}
