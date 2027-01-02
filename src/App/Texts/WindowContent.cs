using System.Globalization;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;

namespace WaveLab.Mcp.App.Texts;

/// <summary>Colour of the state. It never stands alone, the text says the same.</summary>
internal enum Tone
{
    Idle,
    Ready,
    Blocked,
}

internal sealed record ContentRow(string State, string Name, string Time, bool Active = false);

/// <summary>A code with the text of the catalog.</summary>
internal sealed record ContentError(string Time, string Text, string Code);

internal sealed record StateText(Tone Tone, string Heading, string Detail);

/// <summary>One snapshot in the words of the window. Contains no user interface types.</summary>
internal sealed record WindowContent(StateText State, string Connections, string WaveLabLabel, string WaveLab, string Bridge, string Address,
    string QueueSummary, string? QueueNote, IReadOnlyList<ContentRow> Queue, IReadOnlyList<ContentRow> Detached, ContentError? LastFailure,
    ContentRow? OpenOrder, ContentError? OpenOrderError, bool StaysOpen, bool OffersReading, WaveLabOpening Opening)
{
    private const string WaitsForRelease = "Bis zur Klärung geht nichts Neues an WaveLab.";
    private const string ReadOnly = "WaveLab ist verbunden. Änderungen sind gesperrt.";

    private static readonly StateText Unresolved = new(Tone.Blocked, "Gesperrt: ein Auftrag ist ungeklärt", WaitsForRelease);

    private static readonly Dictionary<SessionState, StateText> States = new()
    {
        [SessionState.Disconnected] = new(Tone.Idle, "Nicht mit WaveLab verbunden", "Die Bridge läuft und wartet auf Aufträge."),
        [SessionState.Connecting] = new(Tone.Idle, "WaveLab wird verbunden", "Das kann bis zu zwei Minuten dauern."),
        [SessionState.ConnectingBlocked] = new(Tone.Blocked, "WaveLab antwortet nicht",
            "Der Start ist noch nicht abgeschlossen. Es gibt keinen zweiten Versuch."),
        [SessionState.Ready] = new(Tone.Ready, "Bereit zum Lesen", ReadOnly),
        [SessionState.Busy] = new(Tone.Ready, "Ein Auftrag läuft", ReadOnly),
        [SessionState.BlockedByDialogSuspected] = new(Tone.Blocked, "WaveLab wartet vermutlich auf eine Eingabe",
            "Bitte in WaveLab nachsehen. Die Bridge schliesst keine Fenster."),
        [SessionState.Recovering] = new(Tone.Idle, "Verbindung zu WaveLab wird geprüft", WaitsForRelease),
        [SessionState.ReconciliationRequired] = Unresolved,
    };

    /// <summary>State and clients in one line, for the tray.</summary>
    public string Summary => $"{State.Heading}, {Connections}";

    public static WindowContent From(BridgeSnapshot snapshot, TimeZoneInfo zone)
    {
        var status = snapshot.Status;
        var clock = new LocalClock(snapshot.At, zone);
        bool connected = status.State is SessionState.Ready or SessionState.Busy;
        bool halted = status.State == SessionState.ReconciliationRequired;
        var queue = RowsOf(snapshot.Queue, snapshot.At);
        var open = snapshot.Open.Count == 0 ? null : snapshot.Open[0];
        return new WindowContent(
            StateOf(snapshot),
            snapshot.Connections switch { 0 => "Keine", 1 => "1 Client", var count => $"{count} Clients" },
            connected ? "WaveLab" : "Für WaveLab",
            $"Version {snapshot.TargetVersion}",
            status.Build.Version,
            snapshot.Listening ? $"127.0.0.1:{snapshot.Port}" : "nicht aktiv",
            halted ? "angehalten" : $"{snapshot.Queue.Waiting.Length} von {snapshot.Queue.Capacity} Plätzen belegt",
            NoteOf(halted, queue),
            queue,
            [.. snapshot.Queue.Detached.Select(done => RowOf(done, clock))],
            snapshot.LastFailure is { } failure ? ErrorOf(failure.Code, clock.Format(failure.At)) : null,
            open is null ? null : new ContentRow("Unklar", AppTexts.Describe(open.Effect), clock.Format(open.IntentAt)),
            open is null ? null : OpenErrorOf(open.Error ?? ErrorCode.OutcomeUnknown, snapshot.OpenFinding),
            snapshot.Listening,
            snapshot.OffersReading,
            snapshot.WaveLabOpening);
    }

    private static StateText StateOf(BridgeSnapshot snapshot)
    {
        if (snapshot.StartError is { } refusal)
            return new StateText(Tone.Blocked, "Bridge nicht gestartet", ErrorCatalog.Get(refusal).Answer);
        if (!snapshot.Listening)
            return new StateText(Tone.Blocked, "Bridge gestört", "Clients können sich nicht mehr verbinden. Bitte die Bridge beenden und neu starten.");
        if (snapshot.Status.Block != BlockScope.Session)
            return States[snapshot.Status.State];
        return snapshot.BlockReason switch
        {
            ErrorCode.PredecessorUnresolved => Unresolved,
            ErrorCode.InstallationUnproven => new StateText(Tone.Blocked, "Gesperrt: noch nicht eingerichtet",
                "Das Lesen aus WaveLab ist noch nicht freigegeben."),
            { } reason => new StateText(Tone.Blocked, "Gesperrt: Journal nicht verwendbar", ErrorCatalog.Get(reason).Answer),
            null => new StateText(Tone.Blocked, "Gesperrt", WaitsForRelease),
        };
    }

    private static string? NoteOf(bool halted, List<ContentRow> queue)
    {
        if (halted)
            return "Solange die Sperre besteht, wird kein Auftrag ausgeführt.";
        return queue.Count == 0 ? "Keine Aufträge." : null;
    }

    private static List<ContentRow> RowsOf(QueueView queue, DateTimeOffset now)
    {
        var rows = new List<ContentRow>();
        if (queue.Running is { } running)
            rows.Add(new ContentRow("Läuft", AppTexts.DescribeCapability(running.Capability), $"seit {Seconds(now - running.StartedAt)} s", true));
        rows.AddRange(queue.Waiting.Select(order =>
            new ContentRow("Wartet", AppTexts.DescribeCapability(order.Capability), $"noch {Seconds(order.ExpiresAt - now)} s")));
        return rows;
    }

    private static ContentRow RowOf(DetachedOrderView done, LocalClock clock)
    {
        string name = AppTexts.DescribeCapability(done.Capability);
        string time = clock.Format(done.FinishedAt);
        if (done.Error is not { } code)
            return new ContentRow("Fertig", name, time);
        var entry = ErrorCatalog.Get(code);
        return new ContentRow(entry.Effect == OrderEffect.Possible ? "Unklar" : "Fehler", $"{name} ({entry.WireName})", time);
    }

    private static ContentError ErrorOf(ErrorCode code, string time)
    {
        var entry = ErrorCatalog.Get(code);
        return new ContentError(time, entry.Answer, entry.WireName);
    }

    /// <summary>The outcome stays unknown. The finding says what the check of the order has seen.</summary>
    private static ContentError OpenErrorOf(ErrorCode outcome, ErrorCode? finding)
    {
        var error = ErrorOf(outcome, "");
        return finding is { } code && code != outcome ? error with { Code = $"{error.Code}, Befund: {ErrorCatalog.Get(code).WireName}" } : error;
    }

    /// <summary>A changed system time must not show a negative duration.</summary>
    private static int Seconds(TimeSpan span) => (int)Math.Max(0, span.TotalSeconds);

    /// <summary>Only the time for today, otherwise the date as well.</summary>
    private sealed class LocalClock(DateTimeOffset now, TimeZoneInfo zone)
    {
        private readonly DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;

        public string Format(DateTimeOffset moment)
        {
            var local = TimeZoneInfo.ConvertTime(moment, zone);
            return local.ToString(local.Date == today ? "HH:mm" : "dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
