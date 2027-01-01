using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Texts;

/// <summary>Texts of the dialog for the clients and of the uninstaller.</summary>
internal static class ClientTexts
{
    public const string Title = "Clients anbinden";
    public const string Intro =
        "Die Bridge trägt ihren Adapter mit dem Befehl des Clients ein. Vorhandene Einträge überschreibt sie nicht. Danach den Client neu starten.";

    public const string DesktopTitle = "Zuerst in Claude Desktop nachsehen";
    public const string DesktopIntro =
        "Lokale Code-Sitzungen laden auch die Server aus Claude Desktop. Steht WaveLab dort schon, erscheint es doppelt. " +
        "Bitte in den Einstellungen von Claude Desktop beide Listen ansehen.";
    public const string DesktopExtensions = "Liste „Extensions“:";
    public const string DesktopServers = "Abschnitt „Local MCP servers“:";
    public const string DesktopAbsent = "WaveLab steht nicht dort";
    public const string DesktopPresent = "WaveLab steht dort";
    public const string DesktopUnsure = "weiss nicht";
    public const string DesktopNotInstalled = "Claude Desktop ist nicht installiert.";

    public const string ClaudeScope = "Gilt für das Terminal und für lokale Code-Sitzungen der Desktop-App.";
    public const string CodexScope = "Gilt auch für die ChatGPT-Desktop-App und die IDE-Erweiterung auf diesem Computer.";

    public const string CheckTitle = "Strecke prüfen";
    public const string CheckIntro = "Die App startet den Adapter und fragt über ihn die Bridge. Ob ein Client ihn benutzt, zeigt erst der Client.";
    public const string Check = "Verbindung prüfen";
    public const string Close = "Schliessen";
    public const string Working = "Bitte warten …";

    public const string StaysAfterUninstall =
        "Journal und Einrichtungsnachweis bleiben auf diesem Computer. So bleibt eine bestehende Sperre auch nach einer neuen Installation erkennbar.";

    private const string NothingChanged = "Es wurde nichts geändert.";

    private static readonly Dictionary<ConnectionFinding, string> Findings = new()
    {
        [ConnectionFinding.NoAdapter] = "Der Adapter antwortet nicht. Bitte die Bridge neu installieren.",
        [ConnectionFinding.NoBridge] = "Der Adapter antwortet, erreicht die Bridge aber nicht. Bitte die Bridge neu starten.",
        [ConnectionFinding.Works] = "Adapter und Bridge antworten. Status und Diagnose sind angekommen.",
    };

    public static string Add(Client client) => $"Bei {client.DisplayName} eintragen";

    public static string Remove(Client client) => $"Bei {client.DisplayName} entfernen";

    /// <summary>What will be changed, shown before the user decides.</summary>
    public static string Preview(Client client) =>
        $"Befehl: {client.AddCommand}\nGeänderte Datei: {client.Settings}\nVorher entsteht daneben eine Sicherung.";

    public static string Describe(ConnectionFinding finding) => Findings[finding];

    public static string Describe(Client client, ClientResult result)
    {
        string name = client.DisplayName;
        string byHand = $"Von Hand entfernen: {client.RemoveCommand}";
        string text = result.Outcome switch
        {
            ClientOutcome.Added => $"{name}: WaveLab ist eingetragen. Bitte {name} neu starten.",
            ClientOutcome.Removed => $"{name}: Der Eintrag ist entfernt.",
            ClientOutcome.Gone => $"{name}: Der Eintrag war schon entfernt.",
            ClientOutcome.NoProof => $"{name}: Die Bridge hat keinen Nachweis für einen eigenen Eintrag. Falls dort WaveLab steht, bleibt es stehen. {byHand}",
            ClientOutcome.Changed => $"{name}: Der Eintrag ist geändert oder liess sich nicht sicher prüfen. Er bleibt stehen. {byHand}",
            ClientOutcome.Taken => $"{name}: WaveLab steht schon in {result.Path}. {NothingChanged}",
            ClientOutcome.Unreadable => $"{name}: {result.Path} liess sich nicht sicher prüfen. {NothingChanged}",
            ClientOutcome.Refused => $"{name}: Der Befehl hatte keine Wirkung. Die Einstellungen sind unverändert.",
            ClientOutcome.CommandMissing => $"{name}: Der Befehl „{result.Path}“ wurde nicht gefunden. {NothingChanged}",
            ClientOutcome.Redirected => $"{name}: Die Umgebungsvariable {result.Path} ist gesetzt. Das unterstützt die Einrichtung nicht. {NothingChanged}",
            ClientOutcome.CopyLeft => $"{name}: Der Eintrag bleibt stehen. Bitte diesen Ordner löschen, er enthält eine Kopie der Einstellungen: {result.Path}",
            ClientOutcome.DesktopNotAnswered => $"Bitte zuerst beide Fragen zu Claude Desktop beantworten. {NothingChanged}",
            ClientOutcome.DesktopTaken => $"WaveLab steht schon in Claude Desktop. Zusammen mit {name} würde es doppelt erscheinen. {NothingChanged}",
            ClientOutcome.DesktopUnsure => $"Ohne sicheren Blick in Claude Desktop trägt die Bridge nichts ein. {NothingChanged}",
            _ => $"{name}: Das Ergebnis ist unklar. Bitte {client.Settings} ansehen. {byHand}",
        };
        return result.Backup is null ? text : $"{text}\nSicherung: {result.Backup}";
    }
}
