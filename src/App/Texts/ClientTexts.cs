using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Texts;

/// <summary>Texts of the dialog for the clients and of the uninstaller.</summary>
internal static class ClientTexts
{
    public const string Title = "Clients anbinden";
    public const string Intro =
        "Bei Claude Code und Codex trägt die Bridge ihren Adapter mit dem Befehl des Clients ein. Vorhandene Einträge überschreibt sie nicht. Danach den Client neu starten.";

    public const string ChoiceTitle = "Claude: einen der beiden Wege wählen";
    public const string ChoiceIntro = "Mit beiden zusammen erscheint WaveLab in lokalen Code-Sitzungen doppelt.";
    public const string ChooseDesktop = "Claude Desktop: für den Chat und für lokale Code-Sitzungen der Desktop-App.";
    public const string ChooseCode = "Claude Code: für das Terminal und für lokale Code-Sitzungen der Desktop-App.";

    public const string DesktopTitle = "In Claude Desktop nachsehen";
    public const string DesktopIntro =
        "Nötig vor jedem Eintragen und vor „Entfernen bestätigen“. Bitte in den Einstellungen von Claude Desktop beide Listen ansehen.";
    public const string DesktopExtensions = "Liste „Extensions“:";
    public const string DesktopServers = "Abschnitt „Local MCP servers“:";
    public const string DesktopAbsent = "WaveLab steht nicht dort";
    public const string DesktopPresent = "WaveLab steht dort";
    public const string DesktopUnsure = "weiss nicht";
    public const string DesktopNotInstalled = "Claude Desktop ist nicht installiert.";

    public const string DesktopPrepare = "Erweiterung vorbereiten";
    public const string DesktopCheck = "Erweiterung prüfen";
    public const string DesktopInstalled = "Installation bestätigen";
    public const string DesktopOrigin = "Herkunft anzeigen";
    public const string DesktopRemoved = "Entfernen bestätigen";
    public const string DesktopRemoval =
        "Entfernen: zuerst „Herkunft anzeigen“, dann die Erweiterung in Claude Desktop selbst entfernen. Danach dort nachsehen, " +
        "die Fragen oben beantworten und „Entfernen bestätigen“ wählen. Erst dann löscht die Bridge Datei und Nachweis.";

    public const string CodexScope = "Gilt auch für die ChatGPT-Desktop-App und die IDE-Erweiterung auf diesem Computer.";

    public const string CheckTitle = "Strecke prüfen";
    public const string CheckIntro = "Die App startet den Adapter und fragt über ihn die Bridge. Ob ein Client ihn benutzt, zeigt erst der Client.";
    public const string Check = "Verbindung prüfen";
    public const string Close = "Schliessen";
    public const string Working = "Bitte warten …";

    public const string StaysAfterUninstall =
        "Journal und Einrichtungsnachweis bleiben auf diesem Computer. So bleibt eine bestehende Sperre auch nach einer neuen Installation erkennbar.";

    private const string DesktopByHand = "Sie können die Erweiterung in Claude Desktop unter „Extensions“ selbst entfernen.";
    private const string NothingChanged = "Es wurde nichts geändert.";

    private static readonly Dictionary<ConnectionFinding, string> Findings = new()
    {
        [ConnectionFinding.NoAdapter] = "Der Adapter antwortet nicht. Bitte die Bridge neu installieren.",
        [ConnectionFinding.NoBridge] = "Der Adapter antwortet, erreicht die Bridge aber nicht. Bitte die Bridge neu starten.",
        [ConnectionFinding.Works] = "Adapter und Bridge antworten. Status und Diagnose sind angekommen.",
        [ConnectionFinding.NoExtension] = "Es gibt keine lesbare Erweiterung für den installierten Adapter. Bitte zuerst „Erweiterung vorbereiten“ wählen.",
    };

    public static string Add(Client client) => $"Bei {client.DisplayName} eintragen";

    public static string Remove(Client client) => $"Bei {client.DisplayName} entfernen";

    /// <summary>What will be changed, shown before the user decides.</summary>
    public static string Preview(Client client) =>
        $"Befehl: {client.AddCommand}\nGeänderte Datei: {client.Settings}\nVorher entsteht daneben eine Sicherung.";

    public static string Preview(ClaudeDesktopExtension desktop) =>
        $"Die Bridge erzeugt und öffnet nur diese Datei: {desktop.Package}\nSie startet: {desktop.Adapter}\n" +
        "Installieren Sie die Erweiterung in Claude Desktop selbst und wählen Sie danach „Installation bestätigen“. " +
        "Am besten vorher beide Listen als Bildschirmfoto festhalten.";

    public static string Describe(ConnectionFinding finding) => Findings[finding];

    public static string Describe(Client client, ClientResult result) =>
        Describe(client.DisplayName, client.Settings, $"Von Hand entfernen: {client.RemoveCommand}", result);

    public static string DescribeDesktop(ClientResult result) => result.Outcome is ClientOutcome.NoProof or ClientOutcome.Changed
        ? $"{ClaudeDesktopExtension.DisplayName}: Die Bridge kann die Herkunft nicht bestätigen. Steht WaveLab dort, gilt: {DesktopByHand}"
        : Describe(ClaudeDesktopExtension.DisplayName, "die Liste „Extensions“", DesktopByHand, result);

    public static string DesktopAfterUninstall(ClaudeDesktopExtension desktop)
    {
        string text = DescribeDesktop(desktop.ShowOrigin());
        return desktop.LeavesFiles
            ? $"{text}\nDas Deinstallieren entfernt dort nichts. Datei und Nachweis bleiben in {Path.GetDirectoryName(desktop.Package)}, bis das Entfernen bestätigt ist."
            : text;
    }

    /// <param name="settings">Where the user can look if the result is unclear.</param>
    private static string Describe(string name, string settings, string byHand, ClientResult result)
    {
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
            ClientOutcome.DesktopTaken => $"WaveLab steht schon in Claude Desktop. Ein zweiter Eintrag würde es doppelt zeigen. {NothingChanged}",
            ClientOutcome.DesktopUnsure => $"Ohne sicheren Blick in Claude Desktop trägt die Bridge nichts ein. {NothingChanged}",
            ClientOutcome.Prepared => $"{name}: „{result.Extension}“ ist bereit und geöffnet. {InstallByHand(result)}",
            ClientOutcome.NotOpened => $"{name}: „{result.Extension}“ ist bereit, liess sich aber nicht öffnen. {InstallByHand(result)}",
            ClientOutcome.Confirmed => $"{name}: Die Installation von „{result.Extension}“ ist festgehalten.",
            ClientOutcome.NotConfirmed => $"{name}: Die Installation ist nicht festgehalten. {result.Path} fehlt, ist nicht lesbar oder ist nicht mehr die vorbereitete Datei. {byHand}",
            ClientOutcome.Own => $"{name}: Von der Bridge stammt „{result.Extension}“. Bitte unter „Extensions“ nur entfernen, wenn genau ein Eintrag passt. "
                + $"Ist die Kennung dort nicht sichtbar, genügt genau ein Eintrag „{ClaudeDesktopExtension.ListName}“. Erteilte Freigaben für Werkzeuge können dabei verloren gehen.",
            ClientOutcome.StillThere => $"{name}: Datei und Nachweis bleiben, bis WaveLab dort sicher weg ist. {NothingChanged}",
            ClientOutcome.FileFailed => $"{name}: {result.Path} fehlt oder liess sich nicht lesen, schreiben oder löschen. In {name} hat die Bridge nichts geändert.",
            _ => $"{name}: Das Ergebnis ist unklar. Bitte {settings} ansehen. {byHand}",
        };
        return result.Backup is null ? text : $"{text}\nSicherung: {result.Backup}";
    }

    private static string InstallByHand(ClientResult result) =>
        $"Erscheint Claude Desktop nicht, dort in den Einstellungen unter „Extensions“ diese Datei installieren: {result.Path}";
}
