using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WaveLab.Mcp.Adapter.Tests.Host;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.Adapter.Tests.Tools;

public sealed class DiagnosticToolsTests
{
    // Document name, marker text, user path, secret and an argument of the call.
    private static readonly string[] Markers =
        ["Testmontage-0815.mon", "Markertext-0815", "C:/Users/Testname-0815", "geheim-0815", "argument-0815"];

    [Theory]
    [InlineData("state", "ready")]
    [InlineData("state_age_ms", 2500L)]
    [InlineData("session_generation", 7L)]
    [InlineData("queue_depth", 3L)]
    [InlineData("blocked", false)]
    [InlineData("block_scope", "none")]
    [InlineData("platform", "windows-x64")]
    [InlineData("bridge_version", "1.2.3.4")]
    public async Task EachStatusFieldHasItsValueOrIsMarkedAsNotAvailable(string field, object expected)
    {
        await using var bridge = new TestBridge();
        var (_, data) = await AskAsync("wavelab_status", bridge);
        AssertReading(data.GetProperty(field), "available", JsonSerializer.SerializeToElement(expected));
        AssertReading((await AskAsync("wavelab_status", null)).Data.GetProperty(field), "not_available", null);
    }

    [Fact]
    public async Task TheVersionProfileIsReportedAsMissingAndNotInvented()
    {
        await using var bridge = new TestBridge();
        AssertReading((await AskAsync("diagnostics", bridge)).Data.GetProperty("version_profile"), "not_implemented", null);
        AssertReading((await AskAsync("diagnostics", null)).Data.GetProperty("version_profile"), "not_available", null);
    }

    [Theory]
    [InlineData(BlockScope.None, "Sperre: keine.")]
    [InlineData(BlockScope.Capability, "Sperre: einzelne Funktionen.")]
    [InlineData(BlockScope.Session, "Sperre: ganze Sitzung.")]
    public async Task TheStatusNamesOnlyExistenceAndScopeOfABlock(BlockScope scope, string text)
    {
        await using var bridge = new TestBridge
        {
            Answer = TestBridge.AnswerWith(TestBridge.Status with { Block = scope, State = SessionState.ReconciliationRequired }),
        };
        var (summary, data) = await AskAsync("wavelab_status", bridge);
        Assert.Equal($"WaveLab-Sitzung: reconciliation_required, Befund 2 s alt. Wartende Aufträge: 3. {text} Bridge 1.2.3.4, Plattform windows-x64.", summary);
        Assert.Equal(scope != BlockScope.None, data.GetProperty("blocked").GetProperty("value").GetBoolean());
        Assert.Equal(["connection", "state", "state_age_ms", "session_generation", "queue_depth", "blocked", "block_scope", "platform", "bridge_version"],
            data.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public async Task DiagnosticsNamesTheReasonOfEveryBlock()
    {
        await using var bridge = new TestBridge
        {
            Answer = TestBridge.AnswerWith(TestBridge.Status, new BlockFinding(ErrorCode.PredecessorUnresolved),
                new CapabilityFinding(CapabilityName.Connect, null, true),
                new CapabilityFinding(CapabilityName.MontageOverview, new BlockFinding(ErrorCode.ProfileMismatch), false),
                new CapabilityFinding(CapabilityName.RenderCopy, new BlockFinding(null), false)),
        };
        var (summary, data) = await AskAsync("diagnostics", bridge);
        Assert.StartsWith("Die Sitzung ist gesperrt. Ein früherer Auftrag ist ungeklärt.", summary, StringComparison.Ordinal);
        Assert.EndsWith("Gesperrte Funktionen: 2 von 3. Ein Versionsprofil gibt es noch nicht.", summary, StringComparison.Ordinal);
        AssertBlock(data.GetProperty("session_block").GetProperty("value"), true, ErrorCode.PredecessorUnresolved);
        var capabilities = data.GetProperty("capabilities").EnumerateArray().ToArray();
        Assert.Equal(["connect", "montage_overview", "render_copy"], capabilities.Select(entry => entry.GetProperty("name").GetString()));
        AssertBlock(capabilities[0].GetProperty("block"), false, null);
        AssertBlock(capabilities[1].GetProperty("block"), true, ErrorCode.ProfileMismatch);
        AssertBlock(capabilities[2].GetProperty("block"), true, null, "Diese Funktion gibt es noch nicht.");
    }

    [Theory]
    [InlineData("callback", SessionState.Connecting)]
    [InlineData("activation", SessionState.ReconciliationRequired)]
    [InlineData("readiness", SessionState.Ready)]
    public async Task DiagnosticsShowOnlyBoundedStartProofEvidence(string step, SessionState state)
    {
        Assert.True(Enum.TryParse<StartProofStep>(step, ignoreCase: true, out var proofStep));
        await using var bridge = new TestBridge
        {
            Answer = message => message is DiagnosticsRequest request ? TestBridge.Encode(new DiagnosticsReport(request.CorrelationId, null, [])
            {
                Readiness = new(state, DateTimeOffset.UnixEpoch, null)
                {
                    StartProof = new(new(proofStep, StartProofStatus.Unavailable, PlatformErrors.AccessDenied), 3, 500),
                },
            }) : TestBridge.AnswerWith(TestBridge.Status)(message),
        };
        var (_, data) = await AskAsync("diagnostics", bridge);
        var observation = data.GetProperty("start_proof");
        Assert.Equal("available", observation.GetProperty("availability").GetString());
        var proof = observation.GetProperty("value");
        Assert.Equal(3, proof.GetProperty("attempt").GetInt32());
        Assert.Equal(500, proof.GetProperty("elapsed_ms").GetInt64());
        var failure = proof.GetProperty("failure");
        Assert.Equal(step, failure.GetProperty("step").GetString());
        Assert.Equal("unavailable", failure.GetProperty("status").GetString());
        Assert.Equal(PlatformErrors.AccessDenied, failure.GetProperty("h_result").GetInt32());
        Assert.Equal(3, failure.EnumerateObject().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnknownReasonOfTheSessionBlockIsSaidSo(bool blocked)
    {
        await using var bridge = new TestBridge { Answer = TestBridge.AnswerWith(TestBridge.Status, blocked ? new BlockFinding(null) : null) };
        var (summary, data) = await AskAsync("diagnostics", bridge);
        Assert.StartsWith(blocked ? "Die Sitzung ist gesperrt. Der Grund ist noch nicht verfügbar." : "Die Sitzung ist nicht gesperrt.",
            summary, StringComparison.Ordinal);
        AssertBlock(data.GetProperty("session_block").GetProperty("value"), blocked, null, blocked ? "Der Grund ist noch nicht verfügbar." : null);
    }

    [Fact]
    public async Task WithoutABridgeEveryCapabilityIsBlockedForThatReason()
    {
        var (summary, data) = await AskAsync("diagnostics", null);
        Assert.StartsWith("Die Bridge-App läuft nicht. Bitte die Bridge-App starten.", summary, StringComparison.Ordinal);
        AssertReading(data.GetProperty("session_block"), "not_available", null);
        var capabilities = data.GetProperty("capabilities").EnumerateArray().ToArray();
        Assert.Equal(Enum.GetValues<CapabilityName>().Length, capabilities.Length);
        Assert.All(capabilities, entry => AssertBlock(entry.GetProperty("block"), true, ErrorCode.BridgeNotRunning));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoKnownTestValueReachesAnAnswerOrTheErrorChannel(bool withBridge)
    {
        string all = string.Join(' ', Markers);
        await using var bridge = new TestBridge
        {
            // A source that puts document data into the reason of a block. Only the raw bytes can carry it.
            Answer = message => message is DiagnosticsRequest request
                ? Encoding.UTF8.GetBytes(new JsonObject
                {
                    ["type"] = "diagnostics_report",
                    ["protocol_version"] = BridgeProtocol.Version,
                    ["correlation_id"] = request.CorrelationId,
                    ["session_block"] = new JsonObject { ["reason"] = all },
                    ["capabilities"] = new JsonArray(),
                }.ToJsonString())
                : [],
        };
        await using var client = TestClient.Start(withBridge ? bridge.CreateClient() : TestBridge.CreateLonelyClient());
        await client.NegotiateAsync("2025-11-25");
        var data = (await client.CallAsync("diagnostics")).GetProperty("result").GetProperty("structuredContent");
        Assert.Equal(withBridge ? "invalid_reply" : "no_listener", data.GetProperty("connection").GetProperty("reason").GetString());
        await client.CallAsync("diagnostics", new JsonObject { [Markers[4]] = all });
        await client.EndAsync();
        Assert.All(Markers, marker =>
        {
            Assert.DoesNotContain(client.Output, line => line.Contains(marker, StringComparison.Ordinal));
            Assert.DoesNotContain(marker, client.Errors.ToString(), StringComparison.Ordinal);
        });
    }

    /// <summary>Without a bridge if there is none given. Also checks that the text repeats the typed data.</summary>
    private static async Task<(string Summary, JsonElement Data)> AskAsync(string tool, TestBridge? bridge)
    {
        await using var client = TestClient.Start(bridge?.CreateClient() ?? TestBridge.CreateLonelyClient());
        await client.NegotiateAsync("2025-11-25");
        var result = (await client.CallAsync(tool)).GetProperty("result");
        Assert.Equal(bridge is null, result.GetProperty("isError").GetBoolean());
        var content = result.GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        var data = result.GetProperty("structuredContent");
        Assert.True(JsonElement.DeepEquals(data, JsonSerializer.Deserialize<JsonElement>(content[1].GetProperty("text").GetString()!)));
        var connection = data.GetProperty("connection");
        Assert.Equal(bridge is not null, connection.GetProperty("verified").GetBoolean());
        Assert.Equal(JsonValueKind.Number, connection.GetProperty("age_ms").ValueKind);
        return (content[0].GetProperty("text").GetString()!, data);
    }

    private static void AssertReading(JsonElement reading, string availability, JsonElement? value)
    {
        Assert.Equal(availability, reading.GetProperty("availability").GetString());
        Assert.True(JsonElement.DeepEquals(value ?? JsonSerializer.SerializeToElement<object?>(null), reading.GetProperty("value")));
    }

    private static void AssertBlock(JsonElement block, bool blocked, ErrorCode? code, string? reason = null)
    {
        Assert.Equal(blocked, block.GetProperty("blocked").GetBoolean());
        var entry = code is { } known ? ErrorCatalog.Get(known) : null;
        Assert.Equal(entry?.WireName, block.GetProperty("code").GetString());
        Assert.Equal(entry?.Answer ?? reason, block.GetProperty("reason").GetString());
    }
}
