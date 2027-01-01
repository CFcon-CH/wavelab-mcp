using System.Diagnostics;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Adapter.Host;
using WaveLab.Mcp.Adapter.Tests.Host;
using WaveLab.Mcp.Adapter.Tools;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Transport.Client;

namespace WaveLab.Mcp.Adapter.Tests.Tools;

public sealed class MeasureLoudnessTests
{
    private const string Tool = "measure_loudness";
    private const string Secret = @"C:\Kunde\geheim-4711.wav";
    private static readonly string[] Base = ["wavelab_status", "diagnostics"];
    private static readonly string[] Levels =
        ["integrated_lufs", "max_short_term_lufs", "max_momentary_lufs", "loudness_range_lu", "max_true_peak_dbtp"];

    private static readonly LoudnessMeasurement Measured = new(new(-23.04, null), new(-21.5, null), new(-20, null), new(5.25, null),
        new(-1.26, null), TimeSpan.FromMilliseconds(61500.7), 48000, 2, SampleFormat.Pcm24, "Verfahren 1");

    public static TheoryData<string> Versions => [.. TestClient.Versions];

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task AReleasedToolIsListedAndReturnsEveryValue(string version)
    {
        await using var bridge = Bridge(Complete(Measured));
        await using var client = await StartAsync(bridge, version);

        JsonElement[] tools = await ListAsync(client);
        Assert.Equal([.. Base, Tool], tools.Select(NameOf));
        var input = tools[2].GetProperty("inputSchema");
        Assert.Equal("path", Assert.Single(input.GetProperty("properties").EnumerateObject()).Name);
        Assert.Equal("path", Assert.Single(input.GetProperty("required").EnumerateArray()).GetString());
        Assert.False(input.GetProperty("additionalProperties").GetBoolean());
        Assert.True(tools[2].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.False(tools[2].GetProperty("annotations").GetProperty("openWorldHint").GetBoolean());

        var result = await MeasureAsync(client);
        var data = result.GetProperty("structuredContent");
        Assert.False(result.GetProperty("isError").GetBoolean());
        Assert.Equal("Integriert -23.0 LUFS, Maximum Short-term -21.5 LUFS, Maximum Momentary -20.0 LUFS, Lautheitsumfang 5.3 LU, True Peak -1.3 dBTP.",
            TextOf(result));
        Assert.True(JsonElement.DeepEquals(data, JsonSerializer.Deserialize<JsonElement>(result.GetProperty("content")[1].GetProperty("text").GetString()!)));
        Assert.Equal([-23.04, -21.5, -20, 5.25, -1.26], Levels.Select(level => data.GetProperty(level).GetProperty("value").GetDouble()));
        Assert.All(Levels, level => Assert.Equal(JsonValueKind.Null, data.GetProperty(level).GetProperty("missing").ValueKind));
        Assert.Equal((61500, 48000, 2, "pcm24", "Verfahren 1"), (data.GetProperty("duration_ms").GetInt64(), data.GetProperty("sample_rate_hz").GetInt32(),
            data.GetProperty("channels").GetInt32(), data.GetProperty("sample_format").GetString(), data.GetProperty("method").GetString()));
        Assert.Equal(data.EnumerateObject().Select(field => field.Name),
            tools[2].GetProperty("outputSchema").GetProperty("properties").EnumerateObject().Select(field => field.Name));
        Assert.Equal(Secret, Assert.Single(Requests(bridge)).Path);
        await AssertSilentAboutThePathAsync(client);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task WithoutAReleaseTheToolIsHiddenAndTheBridgeRefusesTheCall(string version)
    {
        await using var bridge = Bridge(Refuse(ErrorCode.MeasurementOff), released: false);
        await using var client = await StartAsync(bridge, version);

        Assert.Equal(Base, (await ListAsync(client)).Select(NameOf));
        AssertRefused(await MeasureAsync(client), "measurement_off: Das Messen ist ausgeschaltet.");
        var capabilities = (await client.CallAsync("diagnostics")).GetProperty("result").GetProperty("structuredContent").GetProperty("capabilities");
        var own = Assert.Single(capabilities.EnumerateArray());
        Assert.Equal((Tool, "measurement_off"), (NameOf(own), own.GetProperty("block").GetProperty("code").GetString()));
    }

    [Theory]
    [InlineData(MissingReason.TooShort, "too_short", "zu kurz")]
    [InlineData(MissingReason.Silent, "silent", "nur Stille")]
    [InlineData(MissingReason.BelowGate, "below_gate", "unter der Messschwelle")]
    public async Task AMissingValueIsNullWithItsReason(MissingReason reason, string code, string text)
    {
        await using var bridge = Bridge(Complete(Measured with { Integrated = new(null, reason) }));
        await using var client = await StartAsync(bridge);

        var result = await MeasureAsync(client);

        var reading = result.GetProperty("structuredContent").GetProperty("integrated_lufs");
        Assert.Equal((JsonValueKind.Null, code), (reading.GetProperty("value").ValueKind, reading.GetProperty("missing").GetString()));
        Assert.StartsWith($"Integriert ohne Wert ({text}), Maximum Short-term -21.5 LUFS", TextOf(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ErrorCode.PathNotAllowed, null, "path_not_allowed: ")]
    [InlineData(ErrorCode.FileUnavailable, ErrorReason.InUse, "file_unavailable (in_use): ")]
    [InlineData(ErrorCode.FileUnsupported, ErrorReason.SampleRate, "file_unsupported (sample_rate): ")]
    [InlineData(ErrorCode.FileInvalid, null, "file_invalid: ")]
    [InlineData(ErrorCode.MeasurementBusy, null, "measurement_busy: ")]
    [InlineData(ErrorCode.MeasurementTimeout, null, "measurement_timeout: ")]
    public async Task ARefusalNamesCodeAndReasonButNeverThePath(ErrorCode code, ErrorReason? reason, string start)
    {
        await using var bridge = Bridge(Refuse(code, reason));
        await using var client = await StartAsync(bridge);

        AssertRefused(await MeasureAsync(client), start + ErrorCatalog.Get(code).Answer);

        Assert.Single(Requests(bridge));
        await AssertSilentAboutThePathAsync(client);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"path":5}""")]
    [InlineData("""{"path":null}""")]
    [InlineData("""{"Path":"C:\\a.wav"}""")]
    [InlineData("""{"path":"C:\\a.wav","target_lufs":-23}""")]
    public async Task OtherArgumentsAreRefusedWithoutAskingTheBridge(string arguments)
    {
        await using var bridge = Bridge(Complete(Measured));
        await using var client = await StartAsync(bridge);

        AssertRefused((await client.CallAsync(Tool, JsonNode.Parse(arguments))).GetProperty("result"), "invalid_arguments: ");
        AssertRefused((await client.CallAsync(Tool)).GetProperty("result"), "invalid_arguments: ");

        Assert.Empty(Requests(bridge));
    }

    [Fact]
    public async Task APathThatFitsIntoNoMessageIsNotSent()
    {
        await using var bridge = Bridge(Complete(Measured));
        await using var client = await StartAsync(bridge);

        var reply = await client.CallAsync(Tool, new JsonObject { ["path"] = new string('a', BridgeProtocol.MaxMessageBytes) });

        AssertRefused(reply.GetProperty("result"), "invalid_arguments: ");
        Assert.Empty(Requests(bridge));
    }

    [Fact]
    public async Task ALossAfterSendingIsDisconnectedAndNothingIsSentAgain()
    {
        await using var bridge = Bridge(_ => null);
        await using var client = await StartAsync(bridge);

        AssertRefused(await MeasureAsync(client), "disconnected: ");
        // The other connection is not affected.
        Assert.False((await client.CallAsync("wavelab_status")).GetProperty("result").GetProperty("isError").GetBoolean());

        await client.EndAsync();
        Assert.Single(Requests(bridge));
        Assert.Equal("wavelab-mcp: connected", client.Errors.ToString().TrimEnd());
    }

    [Theory]
    [InlineData(ConnectionFinding.CredentialRejected, "client_not_authorized: ")]
    [InlineData(ConnectionFinding.NoListener, "bridge_not_running: ")]
    public async Task ALossBeforeSendingSendsNothing(ConnectionFinding finding, string start)
    {
        await using var bridge = Bridge(Complete(Measured));
        int attempts = 0;
        Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token) => Interlocked.Increment(ref attempts) == 1
            ? bridge.CreateClient().ConnectOnceAsync(token)
            : Task.FromResult<(ClientConnection?, ConnectionFailure?)>((null, ConnectionErrors.BeforeFirstOrder(finding)));
        await using var client = TestClient.Start(Connect, ToolList.Product);
        await client.NegotiateAsync("2025-11-25");

        AssertRefused(await MeasureAsync(client), start);

        Assert.Empty(Requests(bridge));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task StatusAndDiagnosisAnswerDuringAMeasurementAndACancelledOneLeavesTheBridge()
    {
        await using var bridge = Bridge(_ => []);
        await using var client = await StartAsync(bridge);
        int id = await client.RequestWithoutReplyAsync("tools/call", Call());
        await UntilAsync(() => Requests(bridge).Length == 1);

        var taken = Stopwatch.StartNew();
        foreach (string tool in Base)
        {
            var result = (await client.CallAsync(tool)).GetProperty("result");
            Assert.False(result.GetProperty("isError").GetBoolean());
            Assert.True(result.GetProperty("structuredContent").GetProperty("connection").GetProperty("verified").GetBoolean());
        }
        Assert.InRange(taken.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Equal(0, bridge.Left);

        await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":{{{id}}}}}""");
        await UntilAsync(() => bridge.Left == 1);
        // A given up request gets no answer, so the next line already belongs to this one.
        Assert.False((await client.CallAsync("wavelab_status")).GetProperty("result").GetProperty("isError").GetBoolean());
        await client.EndAsync();
        Assert.Single(Requests(bridge));
    }

    [Fact]
    public async Task TheEndOfTheClientEndsTheMeasurementAndTheAdapter()
    {
        await using var bridge = Bridge(_ => []);
        var toAdapter = new Pipe();
        var fromAdapter = new Pipe();
        await using var link = Link(bridge.CreateClient().ConnectOnceAsync);
        await using var transport = new StreamServerTransport(toAdapter.Reader.AsStream(), fromAdapter.Writer.AsStream());
        Task running = AdapterServer.RunAsync(transport, link);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toAdapter.Writer.AsStream(), fromAdapter.Reader.AsStream()));
        var call = client.CallToolAsync(Tool, new Dictionary<string, object?> { ["path"] = Secret }).AsTask();
        await UntilAsync(() => Requests(bridge).Length == 1);

        await toAdapter.Writer.CompleteAsync();

        await running.WaitAsync(TimeSpan.FromSeconds(10));
        await UntilAsync(() => bridge.Left >= 1);
        // As at the end of a process.
        await fromAdapter.Writer.CompleteAsync();
        Assert.IsNotType<TimeoutException>(await Record.ExceptionAsync(() => call.WaitAsync(TimeSpan.FromSeconds(10))));
    }

    [Fact]
    public async Task ACallThatIsGivenUpWhileConnectingSendsNothing()
    {
        await using var bridge = Bridge(Complete(Measured));
        using var end = new CancellationTokenSource();
        async Task<(ClientConnection?, ConnectionFailure?)> Connect(CancellationToken token)
        {
            var connected = await bridge.CreateClient().ConnectOnceAsync(CancellationToken.None);
            if (token.CanBeCanceled)
                await end.CancelAsync();
            return connected;
        }
        await using var link = Link(Connect);

        var failed = Assert.IsType<MeasurementFailed>(await link.MeasureAsync(Secret, end.Token));

        Assert.Equal(ErrorCode.Disconnected, failed.Failure.Code);
        Assert.Empty(Requests(bridge));
    }

    [Fact]
    public async Task APeerThatNeverAnswersTheCheckCostsOneAttempt()
    {
        await using var bridge = new TestBridge(Peer.Silent);
        await using var link = Link(bridge.CreateClient().ConnectOnceAsync);

        var taken = Stopwatch.StartNew();
        var failed = Assert.IsType<MeasurementFailed>(await link.MeasureAsync(Secret, CancellationToken.None));

        Assert.Equal(ErrorCode.Disconnected, failed.Failure.Code);
        Assert.InRange(taken.Elapsed, ReconnectPolicy.AttemptLimit - TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task TheWholeCallEndsBeforeFiftySeconds()
    {
        var clock = new TimerClock();
        await using var bridge = Bridge(_ => []);
        await using var link = new BridgeLink(bridge.CreateClient().ConnectOnceAsync, clock, new ErrorLog(TextWriter.Null));
        Assert.Equal(DeadlineKind.MeasurementInAdapter, ToolList.Product.Find(Tool)!.Deadline);

        using var limit = link.LimitAnswer(DeadlineKind.MeasurementInAdapter);
        var measuring = link.MeasureAsync(Secret, limit.Token);
        await UntilAsync(() => Requests(bridge).Length == 1);
        Assert.False(measuring.IsCompleted);
        clock.Fire(TimeSpan.FromSeconds(49));

        var failed = Assert.IsType<MeasurementFailed>(await measuring.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(ErrorCode.Disconnected, failed.Failure.Code);
        await UntilAsync(() => bridge.Left == 1);
        Assert.Single(Requests(bridge));
    }

    private static TestBridge Bridge(Func<MeasurementRequest, byte[]?> measure, bool released = true)
    {
        var others = TestBridge.AnswerWith(TestBridge.Status, null, new CapabilityFinding(CapabilityName.MeasureLoudness,
            released ? null : new BlockFinding(ErrorCode.MeasurementOff), released));
        return new TestBridge { Answer = message => message is MeasurementRequest request ? measure(request) : others(message) };
    }

    private static Func<MeasurementRequest, byte[]?> Complete(LoudnessMeasurement result) =>
        request => TestBridge.Encode(new MeasurementCompleted(request.CorrelationId, result));

    private static Func<MeasurementRequest, byte[]?> Refuse(ErrorCode code, ErrorReason? reason = null) =>
        request => TestBridge.Encode(new MeasurementFailed(request.CorrelationId, new MeasurementFailure(code, reason)));

    private static MeasurementRequest[] Requests(TestBridge bridge) => [.. bridge.Received.OfType<MeasurementRequest>()];

    private static BridgeLink Link(Func<CancellationToken, Task<(ClientConnection?, ConnectionFailure?)>> connect) =>
        new(connect, TimeProvider.System, new ErrorLog(TextWriter.Null));

    /// <summary>The adapter with the tools of the product, connected.</summary>
    private static async Task<TestClient> StartAsync(TestBridge bridge, string version = "2025-11-25")
    {
        var client = TestClient.Start(bridge.CreateClient().ConnectOnceAsync, ToolList.Product);
        await client.NegotiateAsync(version);
        await client.CallAsync("wavelab_status");
        return client;
    }

    private static JsonObject Call() => new() { ["name"] = Tool, ["arguments"] = new JsonObject { ["path"] = Secret } };

    private static async Task<JsonElement> MeasureAsync(TestClient client) => (await client.RequestAsync("tools/call", Call())).GetProperty("result");

    private static async Task<JsonElement[]> ListAsync(TestClient client) =>
        [.. (await client.RequestAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray()];

    private static string? NameOf(JsonElement named) => named.GetProperty("name").GetString();

    private static string? TextOf(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString();

    private static void AssertRefused(JsonElement result, string start)
    {
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.StartsWith(start, TextOf(result), StringComparison.Ordinal);
    }

    private static async Task AssertSilentAboutThePathAsync(TestClient client)
    {
        await client.EndAsync();
        Assert.DoesNotContain("geheim", string.Concat(client.Output) + client.Errors, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task UntilAsync(Func<bool> reached)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!reached())
            await Task.Delay(10, limit.Token);
    }

    /// <summary>Real time, but a timer runs only when the test fires it.</summary>
    private sealed class TimerClock : TimeProvider
    {
        private readonly Lock gate = new();
        private readonly List<(TimeSpan Due, Action Run)> timers = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (gate)
                timers.Add((dueTime, () => callback(state)));
            return new Waiting();
        }

        public void Fire(TimeSpan due)
        {
            Action run;
            lock (gate)
                run = Assert.Single(timers, timer => timer.Due == due).Run;
            run();
        }

        private sealed class Waiting : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
                // There is no real timer.
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
