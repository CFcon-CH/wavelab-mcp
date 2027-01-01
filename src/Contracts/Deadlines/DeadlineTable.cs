namespace WaveLab.Mcp.Contracts.Deadlines;

public sealed record DeadlineRow(DeadlineKind Kind, TimeSpan Limit, string StartsAt, string EndsAt);

/// <summary>Decided start values. They have not been measured with WaveLab.</summary>
public static class DeadlineTable
{
    private const string Dispatched = "Auftrag ist an die Plattform übergeben";
    private const string LastCallReturned = "letzter Plattformaufruf der Ausführung ist zurückgekehrt";

    private static readonly Dictionary<DeadlineKind, DeadlineRow> Rows = new DeadlineRow[]
    {
        new(DeadlineKind.ClientCall, TimeSpan.FromSeconds(60), "Client sendet den Aufruf", "Client hat die Antwort empfangen"),
        new(DeadlineKind.StatusAnswer, TimeSpan.FromSeconds(5), "Adapter hat den Aufruf empfangen", "Adapter hat die Antwort gesendet"),
        new(DeadlineKind.QueueWait, TimeSpan.FromSeconds(20), "Auftrag ist angenommen", Dispatched),
        new(DeadlineKind.Execution, TimeSpan.FromSeconds(20), Dispatched, LastCallReturned),
        new(DeadlineKind.Verification, TimeSpan.FromSeconds(10), LastCallReturned, "Rücklesen und Aufräumen sind beendet"),
        new(DeadlineKind.ClientBuffer, TimeSpan.FromSeconds(10), "Arbeitsbudget ist aufgebraucht", "Client-Frist läuft ab"),
        new(DeadlineKind.TotalStart, TimeSpan.FromSeconds(120), "Verbindungsvorgang beginnt", "WaveLab ist bereit gemeldet"),
        new(DeadlineKind.MeasurementInBridge, TimeSpan.FromSeconds(45), "Bridge hat die Anfrage empfangen", "Ergebnis der Messung liegt vor"),
        new(DeadlineKind.MeasurementInAdapter, TimeSpan.FromSeconds(50), "Adapter hat den Aufruf empfangen", "Adapter hat die Antwort gesendet"),
    }.ToDictionary(row => row.Kind);

    public static IReadOnlyCollection<DeadlineRow> All => Rows.Values;

    /// <summary>Waiting, execution and verification together.</summary>
    public static TimeSpan WorkBudget =>
        Get(DeadlineKind.QueueWait).Limit + Get(DeadlineKind.Execution).Limit + Get(DeadlineKind.Verification).Limit;

    public static DeadlineRow Get(DeadlineKind kind) => Rows[kind];
}
