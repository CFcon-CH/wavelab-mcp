# WaveLab Pro 13 über MCP steuern

**Technische Konzeption · Windows und macOS · WaveLab Pro 13.0.40**
Entwurf 1.1 · Befundstand 31.12.2026 · Entscheidungsvorlage vor einer Implementierung

Fassung 1.1 ergänzt Fassung 1.0 um die Bridge-App, den lokalen Endpunkt und macOS und übernimmt bestätigte Korrekturen aus Architektur-, QA- und Kreuzreview. Abschnitt 12 fasst die Änderungen zusammen. Als **Vorschlag** gekennzeichnete Werte sind noch nicht entschieden.

## 1. Entscheidung

**Die Kopplung ist im Labor nachgewiesen. Für einen ersten Pilotbetrieb empfiehlt sich eine eng begrenzte Montageinspektion auf Testkopien. Für Änderungen an Nutzerdokumenten fehlt die Freigabe.** Die zwei entscheidenden Nachweise stehen noch aus. Die Bridge-App muss WaveLab im vorgesehenen Benutzerkontext erreichen. Eine Abfrage muss außerdem ein eindeutig bestimmtes Dokument lesen und den Arbeitsbereich anschließend sicher hinterlassen können.

Ziel ist dieselbe Bedienlogik wie beim vorhandenen Cubase MCP. Der Assistent ermittelt den Zustand, benennt die betroffenen Objekte und Einheiten, zeigt die geplante Änderung und prüft anschließend die tatsächliche Wirkung. Eine Aussage wie „Clip verschoben“ setzt einen passenden Rücklesewert voraus. „Gespeichert“ verlangt einen eigenständigen Nachweis der Persistenz.

Die bestehende Cubase-Integration verbindet eine lokale STDIO-Anwendung mit einer Erweiterung in Cubase. Für WaveLab genügen als Ausgangspunkt die von Steinberg vorgesehenen Schnittstellen ActiveX/COM und internes Scripting. Der hier vorgeschlagene Rückkanal über eine WAV-Datei kombiniert diese Schnittstellen. **Er ist ein experimentelles Verfahren und kein zugesichertes Steinberg-Protokoll.**

Gesteuert wird WaveLab durch eine **eigenständige Bridge-App** nach dem Vorbild des Cubase MCP. Codex und Claude erreichen sie über je einen STDIO-Adapter. COM steht nur unter Windows zur Verfügung. Für macOS ist bisher kein unterstützter externer Zugang nachgewiesen (Abschnitt 2). **Zwischen den Plattformen wird keine Parität zugesagt.**

| Entscheidung heute | Konsequenz |
|---|---|
| Architektur als Grundlage für die nächste Entscheidung verwenden | Zuerst Hostzugriff und Nebenwirkungen prüfen. Die Implementierung ist ein gesonderter Auftrag. |
| Eine WaveLab-Sitzung hat genau eine steuernde Bridge | Mehrere autorisierte Clients dürfen gleichzeitig anfragen. Alle WaveLab-Aufrufe laufen nacheinander über eine gemeinsame Warteschlange. |
| Windows und macOS getrennt qualifizieren | macOS erhält eine eigene Machbarkeitsprüfung mit eigenem GO oder NO-GO. Verträge, Warteschlange und Fehlersemantik sind gemeinsam. Plattformadapter, Nachweise und Freigaben sind getrennt. |
| Reihenfolge (Vorschlag) | Windows zuerst. Diese Reihenfolge ist noch nicht entschieden. |
| Sprachlich einfache, fachlich eng definierte Werkzeuge | Kein frei aufrufbares JavaScript, keine Shell, keine generische COM-Weiterleitung, keine Folge beliebiger Tastenkürzel. |
| Schreibzugriff stufenweise und je Fähigkeit freigeben | Bei unklarer Dokumentidentität, fehlendem Wirkungsnachweis oder ungeklärtem Vorgänger bleibt die betreffende Funktion gesperrt. |

Ausgeschlossen sind Eingriffe in WaveLab-Interna, eine nachgebaute In-Process-Erweiterung, automatische Änderungen an Sicherheitsgrenzen von Windows oder macOS, Echtzeit-Audiosteuerung und das unbeaufsichtigte Bearbeiten von Originalen. Das Konzept enthält keine Installation, Konfiguration oder Umsetzung.

## 2. Was nachgewiesen ist

### Befunde und Grenzen

| Versuch | Ergebnis | Aussagegrenze |
|---|---|---|
| Interne Skripte über COM | Montage mit drei Spuren gelesen. Erster Testclip von Sample 48.000 auf 96.000 verschoben und auf 48.000 zurückgesetzt. Werte jeweils erneut gelesen. Absichtlich ausgelöster Fehler im Skript abgefangen. | Die Rückstellung betrifft die Position. Undo-Verlauf, Änderungskennzeichen, Fokus und gespeicherte Montage sind damit nicht geprüft. |
| Serieller Kurztest | 50 von 50 eindeutigen Antworten. Median 642,5 ms, p95 680 ms, Maximum 780 ms. | Testkopie mit Pausen. Die Messung enthält die Dateiabfrage im 250-ms-Raster, endet vor dem Schließen und enthält keine MCP-Wartezeit. Kein zugesicherter Durchsatz. |
| Vier parallele Clients | Je 60 erfolgreiche `IsReady()`-Abfragen, insgesamt 240 von 240, etwa 59 s Überlappung, maximal 18 ms. | Separater Abschnitt nach den seriellen Runden. Keine parallelen Skripte, Schreibvorgänge oder gemischten Lasten getestet. |
| Prozess über etwa 5 min 43 s | Gleicher WaveLab-Prozess. Privater Speicher von rund 970 auf 1.028 MiB, nach dem Aufwärmen weitgehend stabil. Handles von 1.879 auf 2.001. | Kurzzeitbeobachtung. Keine Aussage über dauerhafte Ressourcenfreiheit. |
| Ein Kaltstart ohne vorherigen WaveLab-Prozess | Aktivierung nach 1.920 ms, bereit nach insgesamt 6.001 ms. Erste Abfrage negativ, zweite positiv bei 1 s Pause. | Eine Stichprobe. Die Zeiten sind kumulativ. Der erste Aufruf kann selbst blockieren. |
| Geplanter Langzeittest | Nach zwei von 180 Runden auf Benutzerwunsch beendet. | **Drei-Stunden-Abnahme offen.** Der Abbruch ist weder ein bestandener Test noch der Nachweis eines Absturzes. |
| Vorlauf der Lastprobe | Abgebrochen, WaveLab meldete sich noch nicht bereit. | Zu frühe Bereitschaftsprüfung ist naheliegend, die Ursache ist nicht abschließend bewiesen. |

Die Lastprobe markiert eine Ausgabe zunächst nur als `candidate`. Für diese Konzeption wurden die 50 vorhandenen Ausgabedateien separat anhand ihrer RIFF-Struktur geprüft. In allen Fällen stimmten Zuordnung, Markerlabels, Montagewerte, verschachtelte Daten, Unicode einschließlich Emoji, Anführungszeichen, Rückstrich, Testfehler und das zusätzliche Feld mit 2.048 Zeichen `x`. Der p95 entspricht dem 48. aufsteigend sortierten Wert. Das ist ein Nachweis für genau diese Nutzdaten und dieses Preset.

### Befunde auf macOS

Kurztest am 30.12.2026 mit WaveLab 13.0.40 und Wegwerfdateien, ohne Montage.

| Versuch | Ergebnis | Aussagegrenze |
|---|---|---|
| Externe Schnittstelle | Kein AppleScript-Wörterbuch vorhanden. Eine mit COM vergleichbare, dokumentierte Schnittstelle wurde nicht gefunden. | Kein Beweis, dass es keine gibt. URL-Schemas, Kommandozeile und MIDI sind nicht qualifiziert. |
| Skript von außen | `open -a` öffnet eine Skriptdatei, führt sie aber nicht aus. Ausgeführt wurde sie durch einen simulierten Klick auf „Execute Script“ nach Bildposition. | Weg über die Oberfläche, kein unterstützter Aufrufvertrag. Tastenkürzel offen. |
| Rückkanal | JSON mit Zufallskennung stand nach dem Speichern über das Menü im Markerkommentar der Hilfs-WAV. | Ein Einzelfall. Die Skripthilfe nennt keinen Speicherbefehl. `render` übernahm die Marker nicht. |
| Skriptfehler | Ein nicht abgefangener Fehler öffnet ein Fenster, das WaveLab blockiert. | Fehler müssen in der Vorlage selbst abgefangen werden. |

**Einordnung:** Der technische Durchgriff ist einmal gezeigt. Er erfüllt die Vorgabe einer dokumentierten, autorisierten Schnittstelle nicht. macOS bleibt für die Steuerung bis zu einem eigenen GO gesperrt.

### Drei wichtige Unterschiede zwischen Dokumentation und Betrieb

1. **Signatur.** Die lokale ActiveX-Hilfe [A] zeigt ältere Beispiele mit `WaveLab10_0` und nennt `Execute(context, scriptFilePath)`. Auf dem geprüften Build werden `WaveLab13.Application`, `WaveLab13.AudioMontage`, `WaveLab13.AudioFile` und `WaveLab13.InnerScript` verwendet. Für `InnerScript.Execute` wurde **ein BSTR mit dem vollständigen Skriptdateipfad** und ein boolescher Rückgabewert beobachtet. Es gibt dort keinen direkten JSON-Rückgabewert. Die Version muss vor Freischaltung anhand des tatsächlichen Vertrags geprüft werden.
2. **Aktiver Kontext.** Laut interner Hilfe [I] können `activeMontage` und `activeWave` jeweils das zuletzt aktivierte, noch offene Dokument des betreffenden Typs bezeichnen. Sichtbarer Tab, aktives Audioobjekt und gewünschtes Ziel können auseinanderfallen. Auch `Open` kann bei einer bereits geöffneten Datei wirkungslos bleiben.
3. **Presets.** Die interne Hilfe kennt den Präfix `%factory%/`. Für den erprobten COM-Weg mit `AudioFile.SaveAs` war eine als Benutzerpreset gespeicherte Kopie unter dem Testnamen erforderlich. Das Formatpreset lag unter `%APPDATA%\Steinberg\WaveLab Pro 13\Presets\AudioFileFormat\Master\Codex JSON Probe.dat`. WaveLab löste im Versuch den Ordner `Master` automatisch auf. Übergeben wurde allein `Codex JSON Probe`. Dies ist kein Nachweis für andere Presettypen oder Einstellungen der Master Section.

## 3. Architektur und Entscheidungsgründe

### Komponenten und Datenfluss

| Komponente | Aufgabe | Darf ausdrücklich nicht |
|---|---|---|
| Codex, Claude oder ein anderer zugelassener MCP-Client | Werkzeug auswählen, Wirkung erklären, erforderliche Zustimmung einholen | Skripttext oder Freigaben aus Dokumentinhalten ableiten |
| STDIO-Adapter, einer je Client | MCP aushandeln, Eingabeschema prüfen, sich an der Bridge ausweisen, Aufträge und Ergebnisse weiterreichen | WaveLab ansprechen, eine eigene Warteschlange führen, Freigaben erteilen |
| Bridge-App | Clients autorisieren, Berechtigungen durchsetzen, Status anzeigen, Lebenszyklus verwalten. Alle folgenden Komponenten laufen in ihr. | Von außerhalb des Rechners erreichbar sein, Skripte, Shell-Befehle oder COM-Aufrufe generisch weiterleiten |
| Sitzungsverwaltung und Warteschlange | Exklusivbesitz, Ablaufzeiten, Zustandswechsel und offene Vorgänge verwalten | Eine blockierte Sitzung durch einen zweiten Besitzer ersetzen |
| Plattformadapter Windows mit einem COM-Worker | Alle COM-Objekte erzeugen, aufrufen und freigeben. Bereitschaft prüfen und fest vorgegebene Operationen ausführen | COM-Referenzen mit anderen Threads oder Clients teilen |
| Plattformadapter macOS | Bis zu einem GO nur Diagnose mit Sperrgrund | Klicks oder Tastendrücke als Ersatz für eine fehlende Schnittstelle verwenden. Eine Abweichung setzt eine ausdrückliche Änderung des Auftrags voraus. |
| Interner Skriptadapter | Ausschließlich freigegebene Vorlagen mit typisierten Daten für die konkrete WaveLab-Version verwenden | Frei übermittelte Befehle, Methoden, Dateipfade zu Skripten oder dynamische Auswertung zulassen |
| Ergebnisprüfung und lokales Journal | Antwortdatei dekodieren, Kontext und Wirkung prüfen, Status und erforderliche Aufräumarbeiten festhalten | Fehlende Antworten in Erfolg umdeuten oder unbearbeitete Markertexte als Anweisungen verwenden |

**ADR 01 – Lokaler Transport in zwei Stufen.** Ein zugelassener Client startet seinen STDIO-Adapter über die unterstützte MCP-Integration. Standardausgabe ist ausschließlich für MCP reserviert. Begrenzte, bereinigte Diagnosen laufen über den Fehlerkanal. Der Adapter verbindet sich mit der Bridge unter `127.0.0.1:7730`. MCP-Version und Fähigkeiten werden mit dem Client ausgehandelt, die Version des Bridge-Protokolls zwischen Adapter und Bridge. Passen sie nicht zusammen, folgt `protocol_mismatch`. Weder Verbindungsaufbau noch Diagnose dürfen WaveLab starten oder ein Dokument öffnen.

- **Bindung:** nur `127.0.0.1`, keine Wildcard-, LAN- oder IPv6-Bindung und keine Firewalländerung. Ist der Port belegt, meldet die Bridge `port_in_use` und startet keinen Listener. Sie weicht nicht auf einen anderen Port aus. Port 7720 des Cubase MCP bleibt unberührt.
- **Vertrag:** begrenzte, typisierte und versionierte Nachrichten mit fester Höchstgröße. Kein HTTP. Unbekannte Nachrichten beenden die Verbindung.
- **Bridge nicht gestartet:** Der Adapter meldet `bridge_not_running`. Er startet die App nicht selbst (Vorschlag).

**ADR 02 – Eine Bridge als einziger Besitzer.** Die Bridge läuft unabhängig von Codex und Claude und besitzt die WaveLab-Sitzung. Alle Adapter teilen sich diesen Besitz, ein zweiter Client wird nicht abgewiesen. Beim Start gilt eine feste Reihenfolge: Zuerst erwirbt die Bridge den Besitz atomar, dann bindet sie den Port. Eine zweite Bridge für denselben Benutzer, dieselbe Anmeldesitzung und dieselbe WaveLab-Zielversion meldet deshalb `session_in_use`, ohne den Port zu binden oder WaveLab anzusprechen. `port_in_use` steht für einen Port, den ein anderes Programm oder eine andere Anmeldesitzung belegt. Unter Windows soll ein benannter Mutex den Besitz sichern, ohne Ablauffristen. Für macOS ist ein gleichwertiger Mechanismus noch zu wählen. Er ist Voraussetzung für GB auf dieser Plattform. Eine Übergabe des Besitzes an eine andere Bridge und eine Freigabe nach Leerlauf werden nicht unterstützt. Der Besitz endet mit dem Beenden der Bridge. Ob gearbeitet werden darf, entscheidet das Journal (ADR 06). Da der Port je Rechner nur einmal existiert, kann auch nur eine Anmeldesitzung gleichzeitig eine Bridge betreiben. Eine weitere erhält `port_in_use` und übernimmt nichts. Der Besitz bindet weder manuelle Bedienung noch fremde Automatisierung.

**ADR 03 – Serielle Ausführung.** Ein dedizierter STA-Thread mit Nachrichtenschleife ist eine zu validierende Windows-Designannahme. Er hält den exklusiven Zugriff vom Vorabgleich bis zur Ergebnisprüfung und zum sicheren Abschluss. Alle COM-Zugriffe einschließlich Bereitschaftsprüfungen werden dort eingeordnet. Ein zweiter Thread darf einen blockierenden Aufruf beobachten, aber keinen Ersatzaufruf starten. Ein möglicher späterer separater Worker-Prozess müsste denselben Exklusivbesitz und dieselben Wiederanlaufregeln einhalten.

**ADR 04 – Begrenzte Warteschlange.** Es gibt genau eine Warteschlange in der Bridge, FIFO nach Annahme und über alle Clients. Als Startwerte gelten **vorgeschlagene** vier wartende Aufträge und 20 s maximale Wartezeit. Der laufende Auftrag zählt nicht mit. WaveLab-Aufträge werden nur in `ready` und `busy` angenommen, sonst folgt sofort `not_ready`. Ausgenommen ist `connect`: Es wird auch in `disconnected` angenommen, belegt keinen Warteplatz und startet nach Berechtigungs- und Journalprüfung höchstens einen Verbindungsvorgang. Diagnose und `check_ready` laufen nie über die Warteschlange. Ob ein einzelner Client alle Plätze belegen darf, ist offen. Überlast ergibt `queue_full`, Fristablauf vor Beginn `expired_before_dispatch`. Eine Freigabe wird außerhalb der Warteschlange eingeholt und unmittelbar vor der Ausführung erneut geprüft. Veraltete Pläne werden verworfen. Lokale Statusauskünfte dürfen den letzten bekannten Zustand mit Zeitstempel melden. Sie dürfen ihn nicht als frischen WaveLab-Befund darstellen.

**ADR 05 – Kleinster Rückkanal je Aufgabe.** Ein direktes COM-Ergebnis genügt etwa für die Bereitschaft. Für strukturierte Skriptdaten dient zunächst die kontrollierte WAV-Datei aus Abschnitt 6. Ein später dokumentierter direkter Rückkanal wäre vorzuziehen, sofern er dieselben Prüfungen besteht. Das Logfenster ist optional und kann Meldungen ignorieren. Es taugt nicht als verbindlicher Rückkanal.

**ADR 06 – Wiederanlaufsperre vor jeder WaveLab-Arbeit.** Vor jeder Aktivierung, Bereitschaftsprüfung und Skriptausführung schreibt die Bridge die Absicht mit Auftrag und Wirkungsklasse dauerhaft ins Journal. Findet sie beim Start einen offenen Eintrag oder ein unlesbares Journal, bleibt WaveLab unangetastet und nur die Diagnose antwortet.

- **Einrichtung:** Nur die vom Benutzer autorisierte Einrichtung darf ein Journal anlegen, und nur nach positiv belegter Erstinstallation. Die Bridge legt es nie selbst an. Ein fehlendes oder leeres Journal und eine Bestätigung des Benutzers sind kein solcher Beleg. Ohne Beleg bleibt die Steuerung gesperrt. Eine erneute Einrichtung, ein Update oder eine Reparatur darf eine bestehende Sperre nicht aufheben und ein nach früherer Nutzung fehlendes oder unlesbares Journal nicht durch ein leeres ersetzen. Das Nachweisverfahren ist offen (Abschnitt 10). Bis zu seiner Festlegung bleibt auch eine echte Erstinstallation gesperrt.
- **Fehlendes, gelöschtes oder unlesbares Journal:** Es gilt die Sperre.
- **Ende der Ausführung:** Die Sperre bleibt, bis unabhängig und belastbar nachgewiesen ist, dass weder ein früherer Aufruf noch eine ausstehende Aktivierung fortwirken kann. Ein beendeter Prozess und eine leere Prozessliste genügen allein nicht, weil ein Start noch anlaufen kann. Ebenso wenig genügen eine Ausgabedatei, eine abgelaufene Frist, eine Bestätigung oder ein Neustart des Rechners.
- **Wirkung:** Das Ende der Ausführung beweist nicht, was der Auftrag bewirkt hat. Erst danach ist ein begrenzter, autorisierter Abgleich erlaubt. Bleibt die Wirkung unklar, bleibt der betroffene Umfang gesperrt, auch in einer neuen Sitzungsgeneration.
- **Kein Ausweg ohne Nachweis:** Für ein fehlendes oder unlesbares Journal und für eine Aktivierung ohne verzeichneten Prozess gibt es derzeit keinen Aufhebungsweg. Die Sperre bleibt, bis ein belastbarer Nachweis qualifiziert ist (Abschnitt 10).
- **Auslösung:** Der Benutzer löst die Prüfung in der Bridge-App aus. Kein MCP-Werkzeug kann die Sperre aufheben. Der alte Auftrag bleibt `outcome_unknown` und wird nie wiederholt.

**ADR 07 – Bridge-App und Oberfläche.** Die App ist ohne Client startbar und zeigt in Fenster und Tray oder Menüleiste Verbindung, Versionen, Warteschlange, letzten Fehler und offene Vorgänge. Verbindungsversuche sind begrenzt, unklare Änderungen werden dabei nie wiederholt.

- **Beenden:** Die Bridge übergibt nichts Neues an WaveLab. Wartende Aufträge schließt sie nachvollziehbar mit `not_dispatched` ab. Offene Absichten bleiben im Journal erhalten. WaveLab wird nicht erzwungen geschlossen.
- **Icon:** Das rechtlich zulässige Icon aus der lokalen WaveLab-Installation wird, soweit unterstützt, in Fenster, Tray oder Menüleiste, Taskleiste oder Dock und lokaler Verknüpfung verwendet. Ohne zulässige, lesbare Quelle erscheint ein neutrales Symbol. Repository und Paket enthalten kein proprietäres Icon. Die App darf nicht wie ein Steinberg-Produkt wirken.

## 4. Berechtigungen und Zielbindung

### Host und Transport

**Loopback ist keine Autorisierung.** Jedes lokale Programm kann den Port erreichen. Vor der Annahme eines Auftrags müssen beide Seiten über ein etabliertes authentifiziertes Verfahren geprüft sein. Zusätzlich muss die Bridge den zulässigen lokalen Sitzungs- und Berechtigungskontext des Clients nachweisen. Fehlt ein Nachweis, ist jede WaveLab-Aktivierung gesperrt.

- **Vertrauensgrenze (Vorschlag):** Vertraut wird dem Benutzerkonto in derselben Anmeldesitzung, unter Windows ab mittlerer Integritätsstufe. Einzelne Programme werden damit nicht ausgewiesen. Ein Schadprogramm mit denselben Rechten wird nicht abgewehrt. Für macOS ist die entsprechende Grenze noch festzulegen.
- **Verfahren:** noch offen. Eine Datei, die nur der angemeldete Benutzer lesen kann, reicht allein nicht. Windows hindert Prozesse mit niedriger Integritätsstufe standardmäßig am Schreiben in höher eingestufte Dateien, nicht am Lesen. Sitzung und Integritätsstufe sind deshalb zusätzlich zu prüfen.
- **Fremder Listener:** Auch der Adapter muss erkennen, dass er mit der echten Bridge spricht.
- **Ablage:** kein Geheimnis in Kommandozeile, Umgebungsvariablen, Protokollen, Fehlermeldungen oder MCP-Antworten.
- **Keine Rechteausweitung:** Ein Prozess mit niedriger Integritätsstufe oder in einer Sandbox darf über die Bridge keinen Zugriff erhalten, den er direkt nicht hat. Das ist noch nicht gemessen und in GB nachzuweisen.

Die folgenden Beobachtungen betreffen Windows. Die untersuchte Codex-Shell lief mit Low Integrity (RID 4096). Bei fünf COM-Objekten trat `E_ACCESSDENIED` auf. Die reguläre PowerShell, WaveLab und die beobachteten Cubase-MCP-STDIO-Prozesse samt Codex-Elternprozess liefen im untersuchten Benutzerkontext mit Medium Integrity (RID 8192, Sitzung 1). Diese Beobachtung belegt weder die alleinige Fehlerursache noch die künftige Zugriffsberechtigung.

Die Integration erfolgt über die offiziellen MCP-Einstellungen oder `config.toml` [O]. Der Client kann mit `enabled_tools` und `disabled_tools` die Auswahl eingrenzen. `default_tools_approval_mode` und das werkzeugspezifische `approval_mode` steuern die Rückfrage. `startup_timeout_sec` betrifft den Serverstart, `tool_timeout_sec` den Werkzeugaufruf. Die innere Frist muss Zeit für eine geordnete Rückmeldung vor dem Clientabbruch lassen.

**Der erste Nachweis erfolgt im tatsächlichen Host.** Das ist die vom Benutzer gestartete Bridge, angesprochen durch den Adapter aus dem echten Client. Bei Zugriffsverweigerung endet der Versuch mit einer Diagnose. Keine erhöhten Rechte, keine Änderung von Registry, Sandbox, UAC, DCOM oder Systemrichtlinien. Ein erfolgreicher PowerShell-Test ersetzt den Hosttest nicht.

| Berechtigung | Zulässige Wirkung | Voraussetzung |
|---|---|---|
| Diagnose | Version, Funktionsumfang und letzter Status | Keine COM-Aktivierung |
| Verbindung | Bereitschaft prüfen, dabei möglicherweise WaveLab starten | Erlaubnis zum Programmstart oder nachgewiesener Anschluss ohne Start. Fehlt beides, vor jeder Aktivierung abbrechen, auch wenn WaveLab bereits läuft. Eine Prozessprüfung mit nachträglichem Vergleich genügt nicht. |
| Montage lesen | Bestimmte Testmontage inspizieren, private Hilfsdateien erzeugen und entfernen | Freigabe des Testbereichs und der möglichen Fokuswechsel. Keine Änderung der Nutzdaten. |
| Montage ändern | Eine freigegebene Operation im Arbeitsspeicher | Bestätigter Plan, eindeutige Zielbindung und Rücklesen |
| Export | Neue Datei im freigegebenen Zielbereich | Separate Freigabe für Ziel, Format, Master-Preset und Umfang. Bestehende Dateien bleiben erhalten. |
| Original speichern, schließen, Aufnahme, Verwerfen | Im Pilot gesperrt | Eigenständige spätere Entscheidung je Funktion |

Die Bestätigung bindet Operation, Objekt, Ausgangs- und Zielwerte, betroffene Dateien, Nebenwirkungen, Sitzung und Gültigkeitsfrist. Ein Modellargument wie `confirmed: true` genügt nicht. Der Client muss die betreffende Werkzeugausführung vertrauenswürdig zur Freigabe vorlegen können. Andernfalls bleibt die Änderung deaktiviert. Ein Plan allein erteilt keine Berechtigung.

**Schreiben bleibt gesperrt**, bis ein Freigabeweg im tatsächlichen Host nachgewiesen ist. Die Bridge muss die Freigabe selbst prüfen können. Weder Modell noch Adapter noch ein Werkzeugargument dürfen sie erzeugen. Eine Clienteinstellung wie `approve` genügt nicht. Ein Dialog in der Bridge-App ist ein möglicher Weg, aber weder erprobt noch beschlossen.

`connect`, `carrier_selftest` und `montage_overview` werden nicht als nur-lesend gekennzeichnet. Sie können WaveLab starten, Hilfsdateien anlegen oder den Fokus wechseln.

### Dokumente, Clips und Eigentum

- **Dokument.** Ein `document_ref` bindet Sitzungsgeneration, Dokumenttyp, genehmigten Ursprung und beobachtete Merkmale. Im Pilot sind nur eindeutig erzeugte Testkopien einschließlich der referenzierten Medien vorgesehen. Ein kopiertes `.mon` allein garantiert keine Isolation. Externe Verweise und geteilte Ressourcen sind vorab auszuschließen. Die Testmontage wird neu angelegt, alle Medien sind verzeichnet und mit Hash versehen, und Originale sind aus dem Testkontext nicht erreichbar. Bleibt ein Verweis ungeklärt, wird die Montage nicht geöffnet. Das gilt vor jedem Live-Versuch mit einer Montage.
- **Identität.** Möglichst im selben Skript mit dem von `workspace.openMontage` erhaltenen Objekt arbeiten. Die genaue Bindung bei bereits geöffneten Dateien ist zu prüfen. Rate, Spurzahl, Kanalzahl und Clipmerkmale bilden einen Fingerabdruck. Zwei identische Kopien können dieselben Werte liefern. Dieser Vergleich ersetzt nie die eindeutige Zielbindung.
- **Clip.** `clip_ref` gilt nur für eine Momentaufnahme. Native IDs gelten bis zur nachgewiesenen Stabilität nur im jeweiligen Skriptlauf. `clipWithName` liefert den ersten Treffer, `nextClip` garantiert keine zeitliche Reihenfolge. Bei Mehrdeutigkeit oder geänderter Zuordnung abbrechen.
- **Konflikte.** Unmittelbar vor einer Änderung im selben Skript Ziel, erwartete Position, Größe, Name und betroffene Nachbarn prüfen. Wenn sich eine relevante manuelle Änderung nicht erkennen oder ausschließen lässt, bleibt die Aktion für diese Nutzung gesperrt.
- **Eigentum.** Nur zweifelsfrei eigene Hilfsdokumente schließen. Nach `SaveAs` prüfen, welche Datei das Objekt repräsentiert. Bei Unsicherheit weder schließen noch löschen. Kein pauschales `closeAllFilesInActiveGroup`, `undo`, `Quit` oder Zurücksetzen der Master Section.
- **Zeitangaben.** Positionen und Längen sind ganzzahlige Samples. Die Rate je Dokument lesen, Sekunden einmal umrechnen und Rundung im Plan ausweisen. Relative Wünsche an die Ausgangsposition binden. Negative oder nicht sicher darstellbare Werte zurückweisen.

## 5. Fähigkeiten und Werkzeugumfang

Die Werkzeugnamen sind **MCP-Entwürfe**. „Erprobt“ bezeichnet einen lokalen Teilnachweis, „dokumentiert“ den vorgesehenen Zugriff laut [A] oder [I]. Jede Freigabe setzt die zugehörigen Abnahmen in Abschnitt 9 voraus. Die Tabelle beschreibt Windows. Unter macOS steht bis zu einem GO nur die Diagnose zur Verfügung.

| Werkzeug oder Thema | WaveLab-Grundlage | Nachweis und Einordnung |
|---|---|---|
| `session_status`, `capabilities` | Serverseitiger Zustand und Versionsprofil | Basisumfang ohne COM, mit Alter des letzten Befunds |
| `connect`, `check_ready` | `Application.IsReady`, abgefragt durch die Bridge im Verbindungsvorgang | Erprobt, auch ein Kaltstart. Zunächst nur im autorisierten Testhost. |
| `carrier_selftest` | `InnerScript.Execute`, `workspace.openWave`, `addMarker` auf dem geöffneten Objekt, `AudioFile.Open/SaveAs/Close`, `workspace.closeFile` | Rückweg mit `activeWave.addMarker` erprobt. Dieser Aufruf kann bei gescheitertem Öffnen ein fremdes Dokument treffen und ist im Produkt nicht zulässig. Objektbindung, Eigentum, Abschluss und Fokus noch abzunehmen. |
| `montage_overview` | `workspace.openMontage`, `activateFile`, `numTracks`, `numChannels`, `firstClip`, `clipName/Position/Size` | Teilweise erprobt. Erste Leseoperation. Rate und Länge über `sampleRate` und `size` separat prüfen. |
| `list_clips`, `inspect_clip` | `firstClip`, `nextClip`, Clipbeobachter | Erster Clip erprobt. Vollständige Enumeration, stabile Seiten und Mehrdeutigkeit noch zu prüfen. Zweite Lesestufe. |
| `plan_clip_move`, `apply_clip_move`, `verify_change` | `moveClip`, `clipPosition` | Verschieben mit Rückstellung erprobt. Erste mögliche Schreibstufe ausschließlich an Testkopien, ohne Speichern. |
| Umbenennen, Länge und Standardblenden | `setClipName`, `resizeClip`, `setClipDefaultFadeIn/Out` | Testskripte vorhanden. Wirkung und Nebeneffekte einzeln abzunehmen. Kein verifizierter Blendenleser. |
| Spuren und Einfügen | `insertMonoTrack`, `insertStereoTrack`, `setTrackName`, `insertClip` mit Ripple-Modus | Dokumentiert. Indexbasis, Verschiebungen und Nachweis des Spurnamens offen. |
| Wave-Datei, Bereich und Marker | `AudioObject` mit Positions-, Auswahl- und Längenabfragen, `Wave.numChannels`, `findNextMarkerPosition`, `addMarker` | Markerschreiben auf dem Hilfs-WAV erprobt. Der Träger kann die gewünschte Wave-Datei aus dem aktiven Kontext verdrängen. Eigene Abnahme erforderlich. |
| Wave-Bearbeitung | `select`, `setCursorChannel`, `changeLevel`, `normalizeLoudness`, `fadeIn/Out`, `trim`, `readSamples` | Dokumentiert. Auswahl, Kanäle und Benutzereinstellungen beeinflussen den Umfang. Keine implizite Ganzdateibearbeitung. |
| Wiedergabe | `AudioFile.Play`, `AudioMontage.Play`, `Player.IsNowPlaying/Stop` | Dokumentiert. Ziel, gleichnamige Clips und Eingriff in laufende Wiedergabe offen. |
| `render_copy` | COM `AudioFile.Render` oder `AudioMontage.Render`, intern Editor-Preset und `render` | Interner Testexport vorhanden. Pro Zieltyp und Preset getrennt prüfen. Ein Render übernahm die benötigten Marker nicht. |
| Batch und Master Section | `BatchProcess.AddFile/Run`, `Batch.start`, `masterSection.loadPreset/reset` | Dokumentiert. Geteilte Zustände, Ausgaben und Effekte gesondert absichern. |
| Tastenkürzel und Aufnahme | `KeyShortcut.Trigger`, `Recorder.Record/Discard` | `Ctrl+S` war kein verlässlicher Speicherweg. Aufnahme kann laut [A] ohne Warnung überschreiben. Ausgeschlossen. |
| Dokumentliste, vollständige Markerdetails, Clip-Gain, Montage speichern, einzelne Plug-in-Parameter | Keine hinreichende Grundlage in [A] und [I] für die geforderte Funktion | Gesperrt. Markerpositionen sind keine vollständige Markerliste. `AudioFile.SaveAs` gilt für Audiodateien. |

Der erste Pilot enthält nur lokale Diagnose, Verbindung, Selbsttest und minimale Montageübersicht. Weitere Werkzeuge werden erst sichtbar, wenn Versionsprofil, Rechte und Wirkungsnachweis zusammenpassen. `capabilities` nennt den Grund für jede Sperre.

## 6. Strukturierte Antworten über eine WAV-Hilfsdatei

### Ablauf eines Auftrags

1. Die Bridge, im Folgenden auch Server genannt, vergibt eine neue interne `request_id` und reserviert ein privates lokales Verzeichnis pro Versuch. Eingang, Skript und Ausgang haben eindeutige, serverseitig bestimmte Namen. Vorhandene Ausgänge, Pfadumleitungen, fremde Verzeichnisse und unzulässige Ziele führen zum Abbruch. Nur Daten aus einer kontrollierten Vorlage werden als Hilfs-WAV verwendet.
2. Die Bridge prüft Versionsprofil, Formatpreset, Platz und Schreibbarkeit. Der STDIO-Adapter hat keinen Zugriff auf Hilfsdateien oder WaveLab. Die Bridge bereitet die freigegebene Skriptvorlage mit streng typisierten, korrekt als Daten serialisierten Parametern vor. Keine freie Textersetzung in ausführbaren Anweisungen. Ein konkurrierender Austausch der Vorlage oder der Hilfsdateien muss ausgeschlossen sein.
3. Vor Übergabe an WaveLab wird die Ausführungsabsicht lokal dauerhaft erfasst. Das interne Skript prüft das Ziel und bildet ein kleines Antwortobjekt. Ein abgefangener Fehler liefert Phase und begrenzten Fehlercode. Ein Fehler nach einer möglichen Änderung bleibt bis zum Abgleich ungeklärt. Die Nutzdaten werden vor Aktivierung des Trägers gewonnen.
4. Das Skript öffnet und aktiviert den eigenen Träger. Es setzt den Marker nur auf dem Objekt, das eindeutig als eigener Träger gebunden ist, niemals ersatzweise über `activeWave`. Vor dem ersten Marker muss die Bindung an genau diesen Träger sichergestellt sein. Ein fehlgeschlagenes Öffnen darf niemals einen Marker im zuvor aktiven Audiodokument erzeugen. Der Marker trägt ein festes Label und den serialisierten JSON-Kommentar.
5. Der COM-Worker verwendet den erprobten Weg über `AudioFile.Open` auf dem Eingang und `SaveAs` in eine neue Ausgangsdatei mit dem qualifizierten Benutzerpreset. Dass ein schon offener Eingang und das COM-Objekt denselben Bearbeitungsstand referenzieren, ist Bestandteil der Abnahme. `Execute = true`, die rückgabewertlose Speicherung und die bloße Dateiexistenz reichen jeweils nicht aus.
6. Erst nach geschlossener Schreibphase und vollständiger Prüfung wird die Antwort lokal freigegeben. Gleichbleibende Dateigröße ist nur ein Indiz. Bei unvollständiger Datei kann bis zur Frist erneut **gelesen** werden. Das Skript wird dabei nicht erneut ausgeführt. Die interne Veröffentlichung von Ergebnis und Journalstatus erfolgt atomar. WaveLab-Aufruf, Datei und Journal bilden zusammen keine atomare Transaktion.
7. Nur eigene Dokumente schließen und ausschließlich verzeichnete Hilfsdateien einschließlich eindeutig zugeordneter Nebenprodukte aufräumen. Fokus nur zurücksetzen, falls Eigentum, vorheriger Zustand und fehlende Benutzerinteraktion nachweisbar sind. Bei Konflikt nichts erzwingen. Reste isolieren, mit begrenzter Aufbewahrung und Speicherquote behandeln und bei Unsicherheit zur Prüfung melden.

### Verbindliche Prüfregeln für den Pilot

- RIFF/WAVE-Kennung, deklarierte Größen, Grenzen, Little-Endian-Längen, gerade Ausrichtung und eventuelle Füllbytes prüfen. Nur das qualifizierte Trägerformat akzeptieren. Unter `LIST/adtl` über den numerischen Cue-Bezug von `labl` und `note` genau einen passenden Antwortmarker zuordnen und gegen `cue ` prüfen. Eine globale Textsuche kann eine gekürzte oder anders kodierte Kopie der Markerdaten treffen.
- In `note` wurde `type=0|comment=<JSON>|Id=<Ziffern>` beobachtet. Strikt UTF-8 dekodieren, nur definierte Terminatoren entfernen, genau ein vollständiges JSON-Objekt mit korrektem Abschluss lesen. Nie pauschal an `|` trennen. Die abschließende Marker-ID ist keine Auftrags-ID und bleibt als Ziffernfolge erhalten. Unbekannte Varianten, doppelte Schlüssel, falsche Labels, Fremd-IDs und unvollständige Antworten verwerfen.
- Für den späteren Umschlag werden `schema_version`, `request_id`, `session_generation`, `operation`, `phase`, `ok` und genau ein Nutzdaten- oder Fehlerbereich verlangt. Diese Erweiterung ist noch zu testen. Vor der Übernahme Typen, Wertebereiche, Auftragsbezug und fachliche Nachbedingungen prüfen. Jede Wiederverwendung eines alten Ergebnisses ausschließen.
- **Vorgeschlagenes Pilotbudget** sind 1.024 UTF-8-Bytes für den gesamten JSON-Kommentar und maximal vier Verschachtelungsebenen. Die 2.048 erprobten ASCII-Zeichen belegen keine allgemeine Obergrenze. Grenzwerte vorab mit mehrbyteigen Zeichen, Steuerzeichen, Trennfolgen und Escape-Sequenzen qualifizieren. Überlange Ergebnisse als `payload_too_large` melden. Keine stille Kürzung. Listen nur mit erneut geprüftem Snapshot seitenweise ausgeben. Bei Änderungen zwischen Seiten neu beginnen.
- Der Träger transportiert weder Audioströme noch vollständige Projekte. Ein erfolgreicher Selbsttest verwendet nur Testdaten und verändert keine Nutzermontage. Das alte Messskript mit seiner Verschiebung und Rückstellung ist **kein** Selbsttest für laufende Nutzersitzungen.

## 7. Fachliche MCP-Verträge und Bedienung

Die folgenden Verträge beschreiben die gewünschte Oberfläche. Unbekannte Eingabefelder werden abgelehnt. Ausgaben enthalten eine knappe deutschsprachige Zusammenfassung und typisierte Ergebnisdaten. Dokumentnamen und Kommentare sind ausschließlich Daten.

| Aufruf | Eingabe | Ergebnis oder Abbruch |
|---|---|---|
| `session_status` | Keine | Zustand, Alter, Sitzungsgeneration, Warteschlangentiefe, Bestehen und Umfang einer Sperre, Plattform und Version der Bridge |
| `connect` | Start zulässig oder unerwünscht | Antwortet ohne Warten mit `connecting`, `ready` oder Sperrgrund. Startet nur nach eigener Berechtigung und Journalprüfung den asynchronen Verbindungsvorgang. |
| `check_ready` | Keine | Letzter Stand dieses Vorgangs, beobachtete Version soweit verifizierbar und aktivierte Fähigkeiten. Löst selbst keine COM-Prüfung aus. |
| `montage_overview` | Autorisierter Testverweis oder gültiger `document_ref` | Dokumentbezug, Momentaufnahme, vorhandene geprüfte Felder, Zeitbasis und Nebenwirkungen |
| `list_clips` | Dokument, Snapshot, optional undurchsichtiger Seitenverweis | Clipverweise, Namen, Start und Länge in Samples, Fortsetzung oder `snapshot_stale` |
| `plan_clip_move` | Dokument, Snapshot, Clip, erwartete und gewünschte Position in Samples | Befristete `plan_id`, Vorher/Nachher, Konflikte und Persistenzumfang |
| `apply_clip_move` | Gültige `plan_id` sowie stabiler `operation_id` für denselben fachlichen Auftrag | Nur nach Freigabe. Befund vor und nach der Aktion, Verifikationsgrad, mögliche Restunsicherheit |
| `verify_change` | `operation_id` | Nur über die ursprüngliche Verbindung: Journalbefund und, falls sicher möglich, neuer Leseabgleich ohne erneute Änderung. Sonst `result_not_available`. |

**Getrennte Identitäten.** Die MCP-Nachrichten-ID ordnet den Transport zu. Die interne Request-ID gehört zu genau einem Versuch. Die fachliche Operations-ID bleibt bei wiederholter Zustellung stabil. Das Journal bindet sie an Plan und Parameter. Innerhalb derselben Verbindung wird bei gleichem Auftrag sein bekannter Stand geliefert, bei anderem Inhalt ein Konflikt. Eine Request-ID allein macht eine Änderung nicht idempotent.

**Zugriff auf Ergebnisse.** Ursprünglicher Client ist die authentifizierte Adapterverbindung, über die der Auftrag angenommen wurde. Eine neue Verbindung gilt als anderer Client, auch bei demselben Programm. Nach dem Ende der ursprünglichen Verbindung zeigt nur die Bridge-App das Ergebnis. Über andere Verbindungen liefern `verify_change` und eine erneute Zustellung weder Ergebnis noch auftragsspezifische Journaldaten und lösen weder Abgleich noch Ausführung aus. Sie antworten mit `result_not_available` (Vorschlag für den Namen). Dieser Code sagt nichts darüber aus, ob der Auftrag ausgeführt wurde, erlaubt keine Wiederholung und verweist auf die Bridge-App. `verify_change` antwortet bei unbekannter Kennung ebenso. `operation_id` dient der Zuordnung und Deduplizierung und ist kein Zugriffsnachweis. `session_status` nennt allen zugelassenen Clients nur Bestehen und Umfang einer Sperre.

**Beispiel für einen späteren Skill.** Auf „Verschiebe den Clip um eine Sekunde nach rechts“ folgt bei einer geprüften Rate von 48.000 Hz zunächst der Plan „Testmontage, Clip A, Start 48.000 → 96.000 Samples, Länge unverändert. Die Montage bleibt ungespeichert.“ Erst nach Bestätigung, frischem Vorabgleich und erfolgreichem Rücklesen darf die Antwort „Clip A beginnt jetzt bei 2,000 s. Die Änderung ist im Speicher geprüft. Die Montage wurde nicht gespeichert.“ lauten. Bei zwei gleichnamigen Clips werden unterscheidbare Merkmale vorgelegt. Bleibt die Zuordnung unklar, entfällt die Aktion.

Ein späterer WaveLab-Skill kann diese Reihenfolge für Inspektion, Schnitt und Export vereinheitlichen. Er nutzt den gemeldeten Funktionsumfang und bündelt zusammengehörige Werte in einer Abfrage. Autorisierung, Versionsgrenzen und Wirkungsprüfung bleiben Aufgaben des Servers.

## 8. Sitzung, Fehler und Wiederanlauf

Normalweg von `disconnected` über `connecting` und `ready` nach `busy` und zurück zu `ready`. `recovering` prüft einen Verbindungsverlust. `reconciliation_required` sperrt abhängige Änderungen bis zum Abgleich. Unklare globale Auswirkungen sperren die ganze WaveLab-Sitzung. Lokale Diagnose bleibt verfügbar.

| Ereignis | Verbindliche Reaktion |
|---|---|
| Start oder `IsReady = false` | Beim autorisierten Start begrenzt abfragen. Ausgangswerte aus dem Versuch sind 1 s Pause und 90 s Bereitschaftsfrist. Sie sind keine bestätigten Vorgaben. Zusätzlich Gesamtfrist einschließlich COM-Aktivierung überwachen. |
| Abbruch vor Übergabe | Auftrag entfernen, `not_dispatched` melden. Bereits erstellte eigene Hilfsdateien sicher aufräumen. |
| Adapter oder Client endet nach Übergabe | Die Bridge führt den Auftrag zu Ende, prüft ihn und hält das Ergebnis im Journal und in der Bridge-App fest. Ein Abruf über eine andere Verbindung ist nicht vorgesehen (`result_not_available`). Clientverlust ist kein Wiederholungsgrund. |
| Bridge nicht erreichbar, Port belegt oder Ausweis ungültig | `bridge_not_running`, `port_in_use` oder `client_not_authorized`. Kein Ausweichen auf direkten COM-Zugriff durch den Adapter. |
| Blockierter Aufruf oder Abbruch nach Übergabe | `outcome_unknown` im Journal. Keine zweite Ausführung, keine erzwungene Prozessbeendigung. Eine Frist beendet keinen bereits laufenden COM-Aufruf. Späte Ergebnisse nur im zugehörigen Abgleich berücksichtigen. |
| `Execute = false`, Ausnahme, fehlende oder ungültige Antwort | Phase und mögliche Teilwirkung prüfen. Nur bei nachweislich ausgebliebener Änderung eindeutigen Fehlschlag melden. Sonst Abgleich verlangen. |
| Abweichendes Ziel oder falscher Rücklesewert | Vor Ausführung `conflict`, nach Ausführung `verification_failed` mit beobachteten Werten und Sperre. Keine automatische Gegenbewegung und kein blindes Undo. |
| `RPC_E_DISCONNECTED` | Alte Referenzen aufgeben, Sitzungsgeneration wechseln, alle Pläne und Verweise verwerfen. Im Versuch half eine frische Sitzung nach regulärem Beenden, gegebenenfalls mit Neustart durch den Benutzer. Offene Änderungen zuerst abgleichen. |
| Hostende oder Absturz | Neue Aufträge stoppen, offene Zustände sichern, COM-Referenzen geordnet freigeben, WaveLab geöffnet lassen. Beim nächsten Start vor der Freigabe das Journal auf unvollständige Vorgänge prüfen. |

Bei einem Absturz oder blockierten Aufruf ist eine geordnete Freigabe nicht zugesichert. Dann gelten allein die vorab geschriebenen Journaldaten und ADR 06.

**Fehlervertrag.** Alle Codes stehen in einem geschlossenen Katalog mit Phase, möglicher Wirkung, Sperrumfang und zulässiger Wiederholung. Wirkungsklassen sind keine, nur Hilfsdokument, Montage und Datei. Ein unbekannter Plattformfehler gilt als `outcome_unknown`. Ein vermuteter modaler Dialog wird als eigener Zustand gemeldet und nie automatisch geschlossen.

**Fristen (Vorschlag).** Warten, Ausführung und Prüfung ergeben zusammen 50 s Arbeitsbudget. Mit 10 s Puffer bleibt der Aufruf innerhalb von 60 s. Statusantworten und der asynchrone Start haben eigene Fristen. Die Antwortfrist beendet nicht die Arbeit: Ein laufender COM-Aufruf wird durch eine Frist nicht gestoppt. Fehlerkatalog und Messung vom Client bis zur Antwort werden vor der Umsetzung festgelegt.

| Frist | Vorschlag |
|---|---|
| Aufruf durch den Client | 60 s |
| Antwort von Diagnose, `connect` und `check_ready` | 5 s |
| Warten in der Warteschlange | 20 s |
| Ausführung bis zur Rückkehr des letzten Plattformaufrufs | 20 s |
| Prüfung, Rücklesen und Aufräumen, auch mit weiteren Plattformaufrufen | 10 s |
| Puffer | 10 s |
| Gesamtstart einschließlich Aktivierung und Bereitschaft | 120 s, asynchron über `check_ready` |

Das lokale Journal enthält nur notwendige Metadaten, Phasen, Vergleichswerte, Zeitstempel, Fehlerklasse und Zuordnung eigener Artefakte. Keine vollständigen Skripte, Audiodaten oder Markertexte im normalen Protokoll. Vor einer Änderung muss das Journal beschreibbar sein. Beim Abgleich die Zielidentität erneut herstellen und tatsächliche Werte mit Vorher und Soll vergleichen. Ein passender Endwert zeigt den gegenwärtigen Zustand, beweist aber bei fremden Eingriffen keine Urheberschaft. Ist ein sicherer Abgleich unmöglich, bleiben die Unsicherheit und die Sperre sichtbar. Ein neuer Auftrag ist erst nach Aufhebung der Sperre gemäß ADR 06 möglich.

## 9. Abnahme und Freigabestufen

Alle Zahlen in diesem Abschnitt sind **vorgeschlagene Abnahmewerte**. Sie beschreiben ausstehende Tests. Jede Stufe wird je Plattform und Fähigkeit einzeln abgenommen. Ein Windows-Nachweis zählt nicht für macOS. Jede Stufe setzt die vorherigen für die Plattform geltenden Stufen voraus. Unter macOS tritt das GO der Machbarkeitsprüfung an die Stelle von G0. Der Offline-Teil von G2 wird vor G1 abgenommen. Die Testumgebung enthält ausschließlich entbehrliche Dokumente und Medien. Für jeden Durchlauf werden Build, Hostversion, Presetprofil, Eingabestand, beobachteter Zustand und Abweichungen protokolliert.

| Stufe | Versuch und messbares Freigabekriterium | NO-GO |
|---|---|---|
| **GB · Bridge und Transport** (ohne WaveLab) | Bindung ausschließlich an `127.0.0.1:7730` unter Windows und macOS nachweisen. Zwei gleichzeitig gestartete Bridges in derselben Sitzung (`session_in_use`) und ein fremd belegter Port (`port_in_use`) als getrennte Fälle. Fehlender, falscher, veralteter und wiederverwendeter Ausweis, falsches Protokoll und übergroße Nachricht. Fremdes Programm auf dem Port. Zwei Clients gleichzeitig an einer Bridge: eine Warteschlange, ein Besitzer. Falsche Anmeldesitzung, Sandbox und unter Windows niedrige Integritätsstufe. Absturz an jeder Journalgrenze. Belegte Erstinstallation, nach Nutzung gelöschtes Journal, unlesbares Journal und ausstehende Aktivierung getrennt prüfen, simuliert ohne WaveLab. Erneute Einrichtung, Update und Reparatur nach Verlust des Journals: Die Sperre bleibt, keine Übergabe an WaveLab. Auf beiden Plattformen App-Start ohne Client, Anzeige von Verbindung, Versionen, Warteschlange und Fehlern, Icon und neutrales Fallback, geordnetes Beenden sowie begrenzter Reconnect ohne erneute Aktion. Port 7720 und Sicherheitseinstellungen bleiben unverändert. In allen Fällen null WaveLab-Aktivierungen. | Erreichbarkeit von außen, Ausweichport, angenommener unberechtigter Client, Geheimnis in Protokollen, Rechteausweitung, proprietäres Icon im Paket oder Arbeit trotz offener Absicht |
| **G0 · Host und Besitz** (nur Windows) | In der Bridge, angesprochen aus dem echten Client, alle benötigten COM-Klassen und Signaturen prüfen. Zehn Starts aus vollständig beendetem Zustand. Je zehn warme Verbindungen zu einer von Hand und einer durch COM gestarteten Instanz. Alle innerhalb der vereinbarten Frist. Eine zweite Bridge bleibt ohne COM-Zugriff. Startverbot je zehnmal mit und ohne laufendes WaveLab: null Starts. Verweigerte Rechte gesondert prüfen. | Rechteänderung nötig, unerwarteter Start, unklare Zielinstanz, konkurrierender Besitzer oder ungültiger Versionsvertrag |
| **G1 · Lesesicherheit und Rückweg** | Mindestens 100 vollständige Lesezyklen über MCP. Zwei gleichartige Montagen, offene ungespeicherte Audiodatei, wechselnder Fokus, fehlender Eingang, fehlendes oder geändertes Preset. Null Marker in Nutzerdokumenten, null unbeabsichtigte Änderungen oder Schließungen. Nur vereinbarte Fokuswechsel. Keine offenen Hilfsdokumente nach normalem Abschluss. | Identität des Ziels oder Trägers unklar, ungewollter Fokusverlust, Speicherdialog, ungeprüfte Nebenwirkung, unerklärte Restdatei |
| **G2 · Protokoll und Datenintegrität** | Positive und negative Testreihe für gültiges JSON, Unicode, Trennfolgen, Grenzgröße ±1 Byte, verkürzte RIFF-Chunks, falsche Längen, Padding, abweichende IDs, doppelte Marker, alte oder verspätete Dateien, unbekannte Schemaversion. Alle gültigen Fälle vollständig, alle ungültigen Fälle sicher verworfen. | Ein falsch positiver Erfolg, eine Verwechslung oder stille Kürzung |
| **G3 · Warteschlange und Ausfälle** | Vier gleichzeitige Anfragereihen mit je 60 gemischten Status- und Leseaufträgen aus mindestens zwei Clients über dieselbe Bridge. Überlast, Abbruch, Clientende, verlorene Sperre, blockiertes COM, Neustart und Absturz vor und nach Übergabe simulieren. Maximal ein aktiver COM-Auftrag, jeder Auftrag nachvollziehbar abgeschlossen oder als offen markiert. | Zweite Ausführung, verwaiste Freigabe, nicht zuordenbare Antwort, Übernahme trotz laufender Arbeit |
| **G4 · Dauerbetrieb** | Mindestens drei zusammenhängende Stunden **und** mindestens 180 vollständige geprüfte Runden. Laufzeit, p50/p95/Maximum, Wartezeiten, Handles, privaten Speicher, Hilfsdateien und offene Tabs getrennt messen. Nach 15 min Aufwärmen Messfenster vergleichen. Als Startkriterium höchstens 10 % Anstieg der Medianwerte für Speicher und Handles zwischen erstem und letztem 15-min-Fenster nach Aufwärmen und kein fortlaufender unerklärter Anstieg. | Abgebrochener Lauf, Crash, Hänger, falsche Daten, unkontrolliertes Ressourcenwachstum oder offene Fehler |
| **G5 · Einzeländerung** | Erst an Testkopien. Mindestens 30 bestätigte Verschiebungen mit frischem unabhängigen Rücklesen. Zusätzlich doppelte Operations-ID, auch über eine zweite Verbindung, zwei konkurrierende Pläne, manuelles Verschieben, Tabwechsel, gleichnamige Clips, falsche Freigabe und Abbruch unmittelbar nach Änderung. Nur eine Wirkung pro Auftrag. Vergleich von Clip, Nachbarn, Quelldateien und gespeichertem Montagezustand. | Falsches Objekt, fremde Änderung überschrieben, fehlende Bestätigung, unbelegte Erfolgsmeldung oder automatische Wiederholung bei unklarem Ausgang |
| **G6 · Persistenz und Export** | Je Funktion gesondert. Neue Zielnamen, unbeschreibbares Ziel, vorhandene Datei, belegte Datei, fehlendes Plug-in und falsches Preset testen. Ausgabe unabhängig öffnen, Format, Kanäle, Rate, Dauer, erwartetes Signal und erforderliche Metadaten kontrollieren. Originalmedien vor und nach dem Lauf vergleichen. | Überschreiben, unklare Master-Section-Wirkung, fehlende Ausgabekontrolle oder nicht belegbare Speicherfunktion |

Bei G1 und G5 reichen Dateivergleiche allein nicht aus. Auch im Speicher befindliche Änderungen, Auswahl, aktiver Tab und Änderungskennzeichen sind während der Abnahme unabhängig zu beobachten. Kann eine unverzichtbare Eigenschaft im späteren Betrieb nicht abgesichert werden, bleibt die betreffende Funktion auch nach gelungenen Einzeltests gesperrt.

Die Prüfregeln des Rückkanals aus G2 werden zuerst ohne WaveLab abgenommen, bevor Lesezyklen für G1 zählen. G0 bis G2 sind technische Nachweise und keine Pilotfreigabe. Bei neuen Messungen wird der Hash des verwendeten Skripts festgehalten.

**macOS-Machbarkeit.** Vor jeder macOS-Steuerung steht ein eigener Versuch mit GO oder NO-GO. Er muss einen zugelassenen Aufrufweg, den Nachweis der Ausführung, einen überprüfbaren Rückweg und das Verhalten bei Fehlern zeigen. Ohne dokumentierte, autorisierte und belastbare Schnittstelle bleibt die Steuerung unter macOS blockiert. Ein Weg über die Oberfläche ist unter dem geltenden Auftrag kein Ersatz. Eine Abweichung setzt eine ausdrückliche Änderung durch den Auftraggeber voraus. Es bleibt dann bei Bridge, Anzeige und Diagnose.

**Bedingungen für Live-Arbeit.** Versuche mit WaveLab brauchen eine schriftliche Freigabe, bestätigten Build und bestätigte Lizenz sowie einen nachgewiesen isolierten Testkontext. Das vorgesehene Windows-Testsystem ist Kandidat, aber noch nicht für Live-Tests freigegeben. G4, G5 und G6 brauchen jeweils eine eigene Freigabe. G6 folgt auf G5.

**Testort für GB.** Transport, Besitz und Journal werden getrennt von Fenster, Tray, Taskleiste und niedriger Integritätsstufe nachgewiesen. Ob eine CI-Umgebung für den zweiten Teil genügt, ist offen. Der Testort ist vor der Umsetzung der Oberfläche festzulegen.

### Rollout

1. **Technische Erprobung nach eigenem Auftrag.** Zuerst GB und der Offline-Teil von G2, danach G0 bis G2 mit isolierten Testdaten. Bei nicht beherrschbarem Fokus- oder Identitätsproblem endet der Umfang bei lokalem Status und sicher geprüften direkten COM-Funktionen.
2. **Lesepilot nach G3 und G4.** Erst die minimale Übersicht freigeben. Cliplisten separat gegen leere, große und mehrdeutige Montagen prüfen. Bei Regression die betroffene Fähigkeit sofort deaktivieren und offene Vorgänge erhalten.
3. **Kontrollierte Bearbeitung nach G5.** Zunächst nur Verschieben in isolierten Kopien. Weitere Änderungen jeweils mit eigenem Vorher-/Nachher-Nachweis. Originale benötigen eine gesonderte Freigabe.
4. **Export nach G6.** Erst eine vollständig spezifizierte Format-/Presetkombination. Für dauerhafte Montageänderungen bleibt ein belastbarer Speicher- und Wiederöffnungsnachweis erforderlich.

## 10. Paket, Wartung und offene Entscheidungen

Vorgesehen ist je Plattform ein lokal installiertes, signiertes Paket mit Bridge-App, STDIO-Adapter, Versionsprofil, geprüften Vorlagen, Testträger und Prüfdaten. Die Zielarchitektur des Prozesses wird mit der gewählten COM-Anbindung validiert. Laufzeit und Sprache sind offen. Vorgeschlagen ist C# auf einer aktuellen .NET-LTS-Version, unter Windows als x64, mit plattformneutralem Kern und getrennten Adaptern. Die Wahl des Oberflächen-Frameworks für beide Plattformen ist gesondert zu prüfen. Installation und Update erfolgen benutzerautorisiert außerhalb einer aktiven Sitzung. Das Paket registriert keine eigenen WaveLab-COM-Klassen und ändert keine Benutzerpresets.

Das Profil verbindet WaveLab-Build, COM-Vertrag, Skriptfunktionen, Rückkanalschema und geprüftes Formatpreset. Das Benutzerpreset ist eine eigene Abhängigkeit. Name allein belegt die Einstellungen nicht. Vor der Freigabe sind Identität und Verhalten mit einer bekannten Datei zu prüfen. Eine Änderung sperrt den betroffenen Kanal bis zum erneuten Selbsttest. Ein späteres Produktpreset braucht einen eindeutig benannten, vom Benutzer freigegebenen Einrichtungsweg.

Bei unbekanntem Build bleibt die Diagnose verfügbar. Neues Profil erst nach Kompatibilitätsprüfung der betroffenen Stufen aktivieren. **WaveLab 14 ist eine eigene Qualifikation.** Weder ProgIDs noch Signaturen oder Markerformat werden hochgezählt oder vorausgesetzt. Bei Rückkehr zu einer früheren Serverversion muss das Journal lesbar bleiben. Ist es inkompatibel, keine Änderungen bis zur Klärung.

| Offene Entscheidung | Benötigter Nachweis |
|---|---|
| Kann die Bridge COM regulär nutzen? | G0 in der tatsächlich gestarteten Bridge |
| Welches Ausweisverfahren und welche Vertrauensgrenze gelten am lokalen Endpunkt? | Entscheidung vor der Umsetzung, danach getrennte positive und negative Nachweise in GB auf beiden Plattformen |
| Woran erkennt die Einrichtung eine Erstinstallation? | Verfahren wählen und in GB nachweisen. Vorschlag: ein vom Journal getrennt abgelegter Einrichtungsnachweis. Ist er vorhanden und fehlt das Journal, gilt die Sperre. Zu entscheiden ist auch, ob die Restgrenze annehmbar ist: Werden Nachweis und Journal zugleich entfernt, ist frühere Nutzung nicht erkennbar. |
| Wie lässt sich eine Sperre nach fehlendem Journal oder ausstehender Aktivierung aufheben? | Belastbarer Nachweis, dass keine frühere Ausführung fortwirkt. Bis dahin bleibt die Sperre. |
| Wie wird der alleinige Besitz unter macOS gesichert? | Mechanismus wählen und in GB mit zwei Bridges nachweisen |
| Wo werden Oberfläche und niedrige Integritätsstufe unter Windows geprüft? | Festlegung eines zugelassenen Testorts |
| Welcher Steuerungsweg ist unter macOS zulässig? | Dokumentierte, autorisierte Schnittstelle nachweisen oder den Auftrag ausdrücklich ändern |
| Gelten vier Warteplätze und die vorgeschlagenen Fristen? | Entscheidung vor Festlegung des Fehlervertrags, danach Messung in G3 |
| Eignet sich der WAV-Kanal für interaktive Nutzung? | G1 mit geöffneten Dokumenten, Fokuswechsel und verifiziertem Aufräumen. Andernfalls Nutzung auf isolierte Tests beschränken. |
| Welche Dokumente können zweifelsfrei gebunden werden? | Vergleich bereits geöffneter, doppelter und ähnlich benannter Dokumente einschließlich geänderter Inhalte im Speicher |
| Welcher Eingriff ist als erster sinnvoll? | Nach G4 die Clipverschiebung gegen einen realistischen Arbeitsablauf auf einer Kopie bewerten. Keine allgemeine Schreibfreigabe. |
| Ist eine native Speicherung der Montage möglich? | Zusätzlicher dokumentierter und geprüfter Zugriff. Bis dahin ausschließlich explizit als ungespeichert gemeldete Änderungen. |

## 11. Quellen und Nachvollziehbarkeit

- **[A] Steinberg, WaveLab Pro ActiveX Scripting**, lokale Installation unter `C:\Program Files\Steinberg\WaveLab 13\Tools\Windows Scripting\WaveLab Pro ActiveX Scripting.html`. Relevant sind die Klassen Application, AudioFile, AudioMontage, BatchProcess, InnerScript, KeyShortcut, Player und Recorder.
- **[I] Steinberg, WaveLab Pro Scripting**, lokal extrahierte Hilfe unter `%LOCALAPPDATA%\Temp\<generiertes Verzeichnis>\scripting_doc.html`. Relevant sind Global Objects, AudioObject, Montage, Wave, Workspace, Preset, die Editoren und MasterSection. Der temporäre Pfad ist kein Bestandteil des künftigen Pakets.
- **[O] OpenAI, [Model Context Protocol](https://learn.chatgpt.com/docs/extend/mcp)**. STDIO-Integration, Zeitlimits, Werkzeugauswahl und Freigabemodi.
- **Lokale Versuche im Verzeichnis `wavelab-probe` (Testartefakte nicht Bestandteil dieses öffentlichen Repositorys)**. Skripte in `com-live-test-20261230-154524` und `json-probe-20261230-170854`, insbesondere `json-com.js`. Testablauf in `load-diagnostic.ps1`. Kurztest in `load-probe-20261230-180106-ef3307bb` mit `serial.csv`, vier Parallelprotokollen, `process.csv` und 50 Ausgabe-WAVs. Kaltstart und Teilversuch in `load-probe-20261230-181024-715e7908` mit `startup.json`, `startup-polls.csv` und zwei seriellen Einträgen.
- **Sitzungsbefunde** zu Integritätsstufen, COM-Signatur, Presetverhalten, Verbindungsverlust und Tastenkürzeln stammen aus der Diagnose auf dem Windows-Testsystem. Sie sind lokal beobachtet und bei der Hostabnahme erneut zu prüfen. Die im Dokument vorgeschlagenen Werkzeugverträge, Grenzwerte und Freigabestufen sind Entwurfsentscheidungen.

## 12. Änderungen gegenüber Fassung 1.0

| Abschnitt | Änderung | Anlass |
|---|---|---|
| §1, §3 ADR 01, 02, 07 | Bridge-App mit STDIO-Adaptern und `127.0.0.1:7730` statt eines STDIO-Prozesses mit Alleinbesitz | Entscheidung zur Bridge-App |
| §3 ADR 04 | Eine gemeinsame Warteschlange, Startwerte als Vorschlag gesenkt | Bridge-App, Architekturreview |
| §3 ADR 06, §8 | Wiederanlaufsperre, Fehlervertrag und Fristen | Architektur-, QA- und Kreuzreview |
| §4 | Ausweis gegenüber der Bridge, Startverbot, Medienisolation, Bedingungen für Schreibfreigaben | Bridge-App, Reviews |
| §5 | Marker nur auf dem geöffneten Objekt statt auf `activeWave` | Architekturreview |
| §2, §9 | macOS-Befunde und eigene Machbarkeitsprüfung, abgebrochener Vorlauf | Kurztest macOS, Testübergabe |
| §6 | Zuständigkeit der Bridge und Bindung des Markers präzisiert | Kreuzreview |
| §7 | `connect` antwortet ohne Warten, `check_ready` als eigener Aufruf, `session_status` um Plattform und Bridge-Version erweitert und auf den Umfang einer Sperre begrenzt. Ergebnisse, auch von `verify_change`, nur über die ursprüngliche Verbindung | Bridge-App, Reviews |
| §9 G5 | Doppelte Operations-ID auch über eine zweite Verbindung | Kreuzreview |
| §9 | Stufe GB, Bedingungen für Live-Arbeit, G0 nach Startart getrennt, Offline-Teil von G2 vor G1 | Bridge-App, Reviews |
| §10 | Pakete je Plattform, Sprachvorschlag, neue offene Entscheidungen | Erweiterter Umfang |

Unverändert sind die Windows-Messwerte, der WAV-Rückkanal, die Dokument- und Clipregeln, die Werkzeugverträge `plan_clip_move` und `apply_clip_move` sowie die Stufen G4 und G6.
