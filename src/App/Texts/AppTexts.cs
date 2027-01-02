using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.App.Texts;

/// <summary>Texts that the error catalog does not have. The visible name stands only here.</summary>
internal static class AppTexts
{
    public const string AppName = "WaveLab MCP Bridge";
    public const string Quit = "Bridge beenden";
    public const string OpenWindow = "Fenster öffnen";
    public const string QuitHint = "Das Schliessen des Fensters beendet die laufende Bridge nicht.";
    public const string QuitExplanation = "WaveLab ist über die Bridge geöffnet. Damit es sich nicht schliesst, läuft die Bridge im Hintergrund weiter. " +
        "Schliesse zuerst WaveLab, wenn du die Bridge beenden willst.";
    public const string QuitWarning = "Wenn du die Bridge trotzdem beendest, kann sich WaveLab schliessen.";
    public const string KeepRunning = "Im Hintergrund weiterlaufen";
    public const string Back = "Zurück";
    public const string EmergencyExit = "Trotzdem beenden";
    public const string OpenWaveLab = "WaveLab öffnen";
    public const string NoSteinbergProduct = "Kein Produkt von Steinberg.";
    public const string CheckBlock = "Sperre prüfen";
    public const string CheckingBlock = "Die Sperre wird geprüft. Das kann gut zehn Sekunden dauern. Bitte WaveLab solange nicht starten.";
    public const string SetUpReading = "Lesen einrichten";

    public const string Connections = "Verbindungen";
    public const string Bridge = "Bridge";
    public const string Address = "Adresse";
    public const string Queue = "Warteschlange";
    public const string Detached = "Ergebnisse getrennter Clients";
    public const string LastFailure = "Letzter Fehler";
    public const string OpenOrder = "Offener Vorgang";

    public const string ConfirmTitle = "WaveLab in diesem Windows-Konto auslesen?";
    public const string ConfirmIntro = "Die Bridge darf danach verbinden und lesen, aber nichts ändern. Diese Risiken bleiben:";
    public const string ConfirmCheck = "Ich bestätige: In diesem Konto läuft kein alter Auftrag an WaveLab mehr.";
    public const string ConfirmAllow = "Lesen erlauben";
    public const string Cancel = "Abbrechen";

    private static readonly Dictionary<string, string> Capabilities = new(StringComparer.Ordinal)
    {
        ["connect"] = "WaveLab verbinden",
        ["check_ready"] = "Bereitschaft prüfen",
        ["carrier_selftest"] = "Selbsttest",
        ["montage_overview"] = "Montage lesen",
        ["list_clips"] = "Clips lesen",
        ["inspect_clip"] = "Clip lesen",
        ["plan_clip_move"] = "Verschieben planen",
        ["apply_clip_move"] = "Clip verschieben",
        ["verify_change"] = "Änderung prüfen",
        ["render_copy"] = "Kopie rendern",
    };

    private static readonly Dictionary<EffectClass, string> Effects = new()
    {
        [EffectClass.None] = "Auftrag ohne Änderung",
        [EffectClass.HelperDocument] = "Lesender Auftrag",
        [EffectClass.Montage] = "Änderung an einer Montage",
        [EffectClass.File] = "Änderung an einer Datei",
    };

    private static readonly Dictionary<BlockCheck, string> BlockChecks = new()
    {
        [BlockCheck.NotPossible] = "Die Prüfung ist mit diesem Journal nicht möglich. Die Sperre bleibt bestehen.",
        [BlockCheck.NothingOpen] = "Es ist kein Vorgang offen.",
        [BlockCheck.EndNotProven] =
            "Abgleich noch nicht verfügbar: Das Ende des früheren Auftrags ist nicht belegt. Die Sperre bleibt bestehen.",
        [BlockCheck.BridgeEndNotProven] = "Es ist nicht belegt, dass die Bridge beendet ist, die den Auftrag gestartet hat. " +
            "Bitte WaveLab schliessen, die Bridge beenden und neu starten, dann erneut prüfen. " +
            "Fehlt der Nachweis danach noch, bitte später erneut prüfen. Die Sperre bleibt bestehen.",
        [BlockCheck.WaveLabRunning] = "WaveLab oder ein Hilfsprogramm von WaveLab läuft noch. Bitte WaveLab schliessen und dann erneut prüfen. " +
            "Die Sperre bleibt bestehen.",
        [BlockCheck.WaveLabEndNotProven] = "Es ist nicht belegt, dass das frühere WaveLab beendet ist. " +
            "Bitte später erneut prüfen, notfalls nach einem Neustart des Computers. Die Sperre bleibt bestehen.",
        [BlockCheck.ProcessesUnreadable] = "Die laufenden Programme liessen sich nicht vollständig prüfen. Bitte später erneut prüfen. " +
            "Die Sperre bleibt bestehen.",
        [BlockCheck.ComparisonNotAvailable] = "Abgleich noch nicht verfügbar. Die Sperre bleibt bestehen.",
        [BlockCheck.EffectNotProven] = "Der Abgleich hat die Wirkung nicht geklärt. Die Sperre bleibt bestehen.",
        [BlockCheck.NotStored] = "Das Ergebnis ist nicht sicher gespeichert. Bitte die Bridge neu starten, dann gilt das Journal.",
        [BlockCheck.Released] = "Der Vorgang ist geklärt, die Sperre ist aufgehoben. Der alte Auftrag wird nicht wiederholt.",
    };

    private static readonly Dictionary<SetupOutcome, string> Setups = new()
    {
        [SetupOutcome.Unknown] = "Ob die Einrichtung vollständig ist, zeigt der nächste Start der Bridge.",
        [SetupOutcome.NotAcquired] = "Die Einrichtung ist jetzt nicht möglich. Es wurde nichts geändert.",
        [SetupOutcome.NotEmpty] = "Es gibt bereits Daten einer Einrichtung. Es wurde nichts geändert.",
        [SetupOutcome.NotProven] = "Eine Erstinstallation ist nicht belegt. Es wurde nichts geändert.",
        [SetupOutcome.Declined] = "Abgebrochen. Es wurde nichts geändert.",
        [SetupOutcome.Incomplete] = "Die Einrichtung ist unvollständig. Das Lesen bleibt gesperrt.",
        [SetupOutcome.Completed] = "Das Lesen ist erlaubt. Es gilt, sobald die Bridge neu gestartet ist.",
    };

    private static readonly Dictionary<SurroundingsFinding, string> Surroundings = new()
    {
        [SurroundingsFinding.Unclear] = "Die laufenden Programme liessen sich nicht vollständig prüfen. Es wurde nichts geändert.",
        [SurroundingsFinding.WaveLab] = "WaveLab läuft. Bitte zuerst WaveLab beenden. Es wurde nichts geändert.",
        [SurroundingsFinding.OtherBridge] = "Eine zweite Bridge läuft. Bitte zuerst die andere Bridge beenden. Es wurde nichts geändert.",
        [SurroundingsFinding.WaveLabAndBridge] =
            "WaveLab und eine zweite Bridge laufen. Bitte zuerst beide beenden. Es wurde nichts geändert.",
    };

    public static IReadOnlyList<string> ConfirmRisks { get; } =
    [
        "WaveLab kann beim Start die letzte Montage öffnen oder Einstellungen ändern.",
        "Eine zurückgespielte Sicherung kann eine Sperre unbemerkt entfernen.",
        "Gehen Nachweis und Journal zugleich verloren, fällt eine alte Sperre nicht auf.",
    ];

    public static string Describe(BlockCheck result) => BlockChecks[result];

    public static string Describe(ReadSetup setup) => setup.Outcome == SetupOutcome.SurroundingsNotClear
        ? Surroundings[setup.Surroundings]
        : Setups[setup.Outcome];

    public static string Describe(EffectClass effect) => Effects[effect];

    /// <summary>A capability without a label shows its own fixed name.</summary>
    public static string DescribeCapability(string name) => Capabilities.GetValueOrDefault(name, name);
}
