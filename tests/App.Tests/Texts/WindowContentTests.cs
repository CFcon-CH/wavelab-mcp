using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.App.Tests.Texts;

public sealed class WindowContentTests
{
    private static readonly DateTimeOffset Now = FakeBridgeHost.Now;

    [Fact]
    public void FirstStartLooksLikeTheDraft()
    {
        var content = Show(FakeBridgeHost.Create(block: BlockScope.Session, reason: ErrorCode.InstallationUnproven));

        Assert.Equal(new StateText(Tone.Blocked, "Gesperrt: noch nicht eingerichtet", "Das Lesen aus WaveLab ist noch nicht freigegeben."),
            content.State);
        Assert.Equal(("Keine", "Für WaveLab", "Version 13"), (content.Connections, content.WaveLabLabel, content.WaveLab));
        Assert.Equal(("0.1.0", "127.0.0.1:7730"), (content.Bridge, content.Address));
        Assert.Equal(("0 von 4 Plätzen belegt", "Keine Aufträge."), (content.QueueSummary, content.QueueNote));
        Assert.Empty(content.Queue);
        Assert.Empty(content.Detached);
        Assert.Null(content.LastFailure);
        Assert.Null(content.OpenOrder);
        Assert.Null(content.OpenOrderError);
        Assert.True(content.StaysOpen);
        Assert.False(content.OffersReading);
        Assert.Equal("Gesperrt: noch nicht eingerichtet, Keine", content.Summary);
    }

    [Fact]
    public void NormalOperationShowsQueueResultsAndLastFailure()
    {
        var queue = new QueueView(4, new RunningOrderView("montage_overview", Now.AddSeconds(-3)),
            [new WaitingOrderView("list_clips", Now.AddSeconds(17)), new WaitingOrderView("other", Now.AddSeconds(-1))],
            [
                new DetachedOrderView("montage_overview", null, Now.AddMinutes(-5)),
                new DetachedOrderView("list_clips", ErrorCode.PayloadTooLarge, Now.AddDays(-1)),
                new DetachedOrderView("list_clips", ErrorCode.OutcomeUnknown, Now),
            ]);
        var content = Show(FakeBridgeHost.Create(SessionState.Busy, queue: queue) with
        {
            Connections = 2,
            LastFailure = new LastFailure(ErrorCode.QueueFull, Now),
        });

        Assert.Equal((Tone.Ready, "2 Clients", "WaveLab"), (content.State.Tone, content.Connections, content.WaveLabLabel));
        Assert.Equal(("2 von 4 Plätzen belegt", null), (content.QueueSummary, content.QueueNote));
        Assert.Equal(
        [
            new ContentRow("Läuft", "Montage lesen", "seit 3 s", true),
            new ContentRow("Wartet", "Clips lesen", "noch 17 s"),
            new ContentRow("Wartet", "other", "noch 0 s"),
        ], content.Queue);
        Assert.Equal(
        [
            new ContentRow("Fertig", "Montage lesen", "15:02"),
            new ContentRow("Fehler", "Clips lesen (payload_too_large)", "30.12.2026 15:07"),
            new ContentRow("Unklar", "Clips lesen (outcome_unknown)", "15:07"),
        ], content.Detached);
        Assert.Equal(new ContentError("15:07", ErrorCatalog.Get(ErrorCode.QueueFull).Answer, "queue_full"), content.LastFailure);
    }

    [Theory]
    [InlineData(ErrorCode.OutcomeUnknown)]
    [InlineData(null)]
    public void UnresolvedOrderHaltsTheQueueAndIsShownWithoutAName(ErrorCode? error)
    {
        var snapshot = FakeBridgeHost.CreateUnresolved();
        var content = Show(snapshot with { Open = [snapshot.Open[0] with { Error = error }] });

        Assert.Equal((Tone.Blocked, "Gesperrt: ein Auftrag ist ungeklärt"), (content.State.Tone, content.State.Heading));
        Assert.Equal(("1 Client", "angehalten"), (content.Connections, content.QueueSummary));
        Assert.Equal("Solange die Sperre besteht, wird kein Auftrag ausgeführt.", content.QueueNote);
        Assert.Equal(new ContentRow("Unklar", "Lesender Auftrag", "15:07"), content.OpenOrder);
        Assert.Equal("outcome_unknown", content.OpenOrderError!.Code);
    }

    [Theory]
    [InlineData(ErrorCode.VerificationFailed, "outcome_unknown, Befund: verification_failed")]
    [InlineData(ErrorCode.OutcomeUnknown, "outcome_unknown")]
    [InlineData(null, "outcome_unknown")]
    public void TheFindingOfAnUnresolvedOrderIsShownNextToItsOutcome(ErrorCode? finding, string code)
    {
        var content = Show(FakeBridgeHost.CreateUnresolved() with { OpenFinding = finding });

        Assert.Equal(new ContentError("", ErrorCatalog.Get(ErrorCode.OutcomeUnknown).Answer, code), content.OpenOrderError);
        Assert.Contains($"    {code}", TrayLines.From(content));
    }

    [Theory]
    [InlineData(BlockCheck.BridgeEndNotProven, "Bitte WaveLab schliessen, die Bridge beenden und neu starten, dann erneut prüfen.")]
    [InlineData(BlockCheck.WaveLabRunning, "Bitte WaveLab schliessen und dann erneut prüfen.")]
    [InlineData(BlockCheck.BridgeEndNotProven, "Fehlt der Nachweis danach noch, bitte später erneut prüfen.")]
    [InlineData(BlockCheck.WaveLabEndNotProven, "Bitte später erneut prüfen, notfalls nach einem Neustart des Computers.")]
    [InlineData(BlockCheck.ProcessesUnreadable, "Bitte später erneut prüfen.")]
    public void AnUnmetConditionSaysWhatToDo(BlockCheck result, string advice)
    {
        Assert.Contains(advice, AppTexts.Describe(result), StringComparison.Ordinal);
        Assert.EndsWith("Die Sperre bleibt bestehen.", AppTexts.Describe(result), StringComparison.Ordinal);
    }

    /// <summary>A missing proof of the end does not say that the process runs or that its number is in use.</summary>
    [Theory]
    [InlineData(BlockCheck.BridgeEndNotProven)]
    [InlineData(BlockCheck.WaveLabEndNotProven)]
    public void AMissingProofIsNotShownAsARunningProcess(BlockCheck result)
    {
        string text = AppTexts.Describe(result);
        Assert.StartsWith("Es ist nicht belegt, dass ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("läuft", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Prozessnummer", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ErrorCode.SessionInUse)]
    [InlineData(ErrorCode.PortInUse)]
    public void RefusedStartUsesTheCatalogAndDoesNotStayOpen(ErrorCode refusal)
    {
        var content = Show(FakeBridgeHost.Create() with { Listening = false, StartError = refusal });

        Assert.Equal(new StateText(Tone.Blocked, "Bridge nicht gestartet", ErrorCatalog.Get(refusal).Answer), content.State);
        Assert.Equal(("nicht aktiv", false), (content.Address, content.StaysOpen));
    }

    [Fact]
    public void FailedListenerIsNamed()
    {
        Assert.Equal((Tone.Blocked, "Bridge gestört"), Heading(FakeBridgeHost.Create(SessionState.Ready) with { Listening = false }));
    }

    [Theory]
    [InlineData(ErrorCode.JournalUnreadable, "Gesperrt: Journal nicht verwendbar")]
    [InlineData(null, "Gesperrt")]
    public void OtherBlocksAreNamed(ErrorCode? reason, string heading)
    {
        Assert.Equal((Tone.Blocked, heading), Heading(FakeBridgeHost.Create(SessionState.Ready, BlockScope.Session, reason)));
    }

    [Fact]
    public void EveryStateHasItsOwnHeadingAndOnlyAUsableSessionIsGreen()
    {
        var shown = Enum.GetValues<SessionState>().ToDictionary(state => state, state => Heading(FakeBridgeHost.Create(state)));

        Assert.Equal(shown.Count, shown.Values.Select(text => text.Heading).Distinct().Count());
        Assert.Equal([SessionState.Ready, SessionState.Busy], shown.Where(entry => entry.Value.Tone == Tone.Ready).Select(entry => entry.Key));
    }

    [Fact]
    public void EveryResultHasAText()
    {
        Assert.All(Enum.GetValues<BlockCheck>(), result => Assert.NotEmpty(AppTexts.Describe(result)));
        Assert.All(Enum.GetValues<SetupOutcome>(), outcome => Assert.NotEmpty(AppTexts.Describe(new ReadSetup(outcome, SurroundingsFinding.WaveLab))));
        Assert.All(Enum.GetValues<EffectClass>(), effect => Assert.NotEmpty(AppTexts.Describe(effect)));
        Assert.StartsWith("Abgleich noch nicht verfügbar", AppTexts.Describe(BlockCheck.ComparisonNotAvailable), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SurroundingsFinding.WaveLab, "WaveLab läuft.")]
    [InlineData(SurroundingsFinding.OtherBridge, "Eine zweite Bridge läuft.")]
    [InlineData(SurroundingsFinding.WaveLabAndBridge, "WaveLab und eine zweite Bridge laufen.")]
    [InlineData(SurroundingsFinding.Unclear, "Die laufenden Programme liessen sich nicht vollständig prüfen.")]
    public void OccupiedSurroundingsAreNamed(SurroundingsFinding finding, string begin)
    {
        Assert.StartsWith(begin, AppTexts.Describe(new ReadSetup(SetupOutcome.SurroundingsNotClear, finding)), StringComparison.Ordinal);
    }

    private static (Tone Tone, string Heading) Heading(BridgeSnapshot snapshot) => (Show(snapshot).State.Tone, Show(snapshot).State.Heading);

    private static WindowContent Show(BridgeSnapshot snapshot) =>
        WindowContent.From(snapshot, TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test"));
}
