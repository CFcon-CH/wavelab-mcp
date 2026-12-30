# WaveLab Pro 13 über MCP steuern

**Technische Konzeption für das Windows-Testsystem · Windows · WaveLab Pro 13.0.40**
Entwurf 1.0 · Befundstand 30.12.2026 · Entscheidungsvorlage vor einer Implementierung

## 1. Entscheidung

**Die Kopplung ist im Labor nachgewiesen. Für einen ersten Pilotbetrieb empfiehlt sich eine eng begrenzte Montageinspektion auf Testkopien. Für Änderungen an Nutzerdokumenten fehlt die Freigabe.** Die zwei entscheidenden Nachweise stehen noch aus. Der autorisierte MCP-Prozess muss WaveLab im vorgesehenen Benutzerkontext erreichen. Eine Abfrage muss außerdem ein eindeutig bestimmtes Dokument lesen und den Arbeitsbereich anschließend sicher hinterlassen können.

Ziel ist dieselbe Bedienlogik wie beim vorhandenen Cubase MCP. Der Assistent ermittelt den Zustand, benennt die betroffenen Objekte und Einheiten, zeigt die geplante Änderung und prüft anschließend die tatsächliche Wirkung. Eine Aussage wie „Clip verschoben“ setzt einen passenden Rücklesewert voraus. „Gespeichert“ verlangt einen eigenständigen Nachweis der Persistenz.

Die bestehende Cubase-Integration verbindet eine lokale STDIO-Anwendung mit einer Erweiterung in Cubase. Für WaveLab genügen als Ausgangspunkt die von Steinberg vorgesehenen Schnittstellen ActiveX/COM und internes Scripting. Der hier vorgeschlagene Rückkanal über eine WAV-Datei kombiniert diese Schnittstellen. **Er ist ein experimentelles Verfahren und kein zugesichertes Steinberg-Protokoll.**

| Entscheidung heute | Konsequenz |
|---|---|
| Architektur als Grundlage für die nächste Entscheidung verwenden | Zuerst Hostzugriff und Nebenwirkungen prüfen. Die Implementierung ist ein gesonderter Auftrag. |
| Eine WaveLab-Sitzung hat genau einen steuernden MCP-Prozess | Anfragen können gleichzeitig eintreffen. Alle WaveLab-Aufrufe laufen nacheinander. |
| Sprachlich einfache, fachlich eng definierte Werkzeuge | Kein frei aufrufbares JavaScript, keine Shell, keine generische COM-Weiterleitung, keine Folge beliebiger Tastenkürzel. |
| Schreibzugriff stufenweise und je Fähigkeit freigeben | Bei unklarer Dokumentidentität, fehlendem Wirkungsnachweis oder ungeklärtem Vorgänger bleibt die betreffende Funktion gesperrt. |

Ausgeschlossen sind Eingriffe in WaveLab-Interna, eine nachgebaute In-Process-Erweiterung, automatische Änderungen an Windows-Sicherheitsgrenzen, Echtzeit-Audiosteuerung und das unbeaufsichtigte Bearbeiten von Originalen. Das Konzept enthält keine Installation, Konfiguration oder Umsetzung.

## 2. Was auf dem Windows-Testsystem nachgewiesen ist

### Befunde und Grenzen

| Versuch | Ergebnis | Aussagegrenze |
|---|---|---|
| Interne Skripte über COM | Montage mit drei Spuren gelesen. Erster Testclip von Sample 48.000 auf 96.000 verschoben und auf 48.000 zurückgesetzt. Werte jeweils erneut gelesen. Absichtlich ausgelöster Fehler im Skript abgefangen. | Die Rückstellung betrifft die Position. Undo-Verlauf, Änderungskennzeichen, Fokus und gespeicherte Montage sind damit nicht geprüft. |
| Serieller Kurztest | 50 von 50 eindeutigen Antworten. Median 642,5 ms, p95 680 ms, Maximum 780 ms. | Testkopie mit Pausen. Die Messung enthält die Dateiabfrage im 250-ms-Raster, endet vor dem Schließen und enthält keine MCP-Wartezeit. Kein zugesicherter Durchsatz. |
| Vier parallele Clients | Je 60 erfolgreiche `IsReady()`-Abfragen, insgesamt 240 von 240, etwa 59 s Überlappung, maximal 18 ms. | Separater Abschnitt nach den seriellen Runden. Keine parallelen Skripte, Schreibvorgänge oder gemischten Lasten getestet. |
| Prozess über etwa 5 min 43 s | Gleicher WaveLab-Prozess. Privater Speicher von rund 970 auf 1.028 MiB, nach dem Aufwärmen weitgehend stabil. Handles von 1.879 auf 2.001. | Kurzzeitbeobachtung. Keine Aussage über dauerhafte Ressourcenfreiheit. |
| Ein Kaltstart ohne vorherigen WaveLab-Prozess | Aktivierung nach 1.920 ms, bereit nach insgesamt 6.001 ms. Erste Abfrage negativ, zweite positiv bei 1 s Pause. | Eine Stichprobe. Die Zeiten sind kumulativ. Der erste Aufruf kann selbst blockieren. |
| Geplanter Langzeittest | Nach zwei von 180 Runden auf Benutzerwunsch beendet. | **Drei-Stunden-Abnahme offen.** Der Abbruch ist weder ein bestandener Test noch der Nachweis eines Absturzes. |

Die Lastprobe markiert eine Ausgabe zunächst nur als `candidate`. Für diese Konzeption wurden die 50 vorhandenen Ausgabedateien separat anhand ihrer RIFF-Struktur geprüft. In allen Fällen stimmten Zuordnung, Markerlabels, Montagewerte, verschachtelte Daten, Unicode einschließlich Emoji, Anführungszeichen, Rückstrich, Testfehler und das zusätzliche Feld mit 2.048 Zeichen `x`. Der p95 entspricht dem 48. aufsteigend sortierten Wert. Das ist ein Nachweis für genau diese Nutzdaten und dieses Preset.

### Drei wichtige Unterschiede zwischen Dokumentation und Betrieb

1. **Signatur.** Die lokale ActiveX-Hilfe [A] zeigt ältere Beispiele mit `WaveLab10_0` und nennt `Execute(context, scriptFilePath)`. Auf dem geprüften Build werden `WaveLab13.Application`, `WaveLab13.AudioMontage`, `WaveLab13.AudioFile` und `WaveLab13.InnerScript` verwendet. Für `InnerScript.Execute` wurde **ein BSTR mit dem vollständigen Skriptdateipfad** und ein boolescher Rückgabewert beobachtet. Es gibt dort keinen direkten JSON-Rückgabewert. Die Version muss vor Freischaltung anhand des tatsächlichen Vertrags geprüft werden.
2. **Aktiver Kontext.** Laut interner Hilfe [I] können `activeMontage` und `activeWave` jeweils das zuletzt aktivierte, noch offene Dokument des betreffenden Typs bezeichnen. Sichtbarer Tab, aktives Audioobjekt und gewünschtes Ziel können auseinanderfallen. Auch `Open` kann bei einer bereits geöffneten Datei wirkungslos bleiben.
3. **Presets.** Die interne Hilfe kennt den Präfix `%factory%/`. Für den erprobten COM-Weg mit `AudioFile.SaveAs` war eine als Benutzerpreset gespeicherte Kopie unter dem Testnamen erforderlich. Das Formatpreset lag unter `%APPDATA%\Steinberg\WaveLab Pro 13\Presets\AudioFileFormat\Master\Codex JSON Probe.dat`. WaveLab löste im Versuch den Ordner `Master` automatisch auf. Übergeben wurde allein `Codex JSON Probe`. Dies ist kein Nachweis für andere Presettypen oder Einstellungen der Master Section.

## 3. Architektur und Entscheidungsgründe

### Komponenten und Datenfluss

| Komponente | Aufgabe | Darf ausdrücklich nicht |
|---|---|---|
| Codex mit lokalem MCP-Client | Werkzeug auswählen, Wirkung erklären, erforderliche Zustimmung einholen | Skripttext oder Freigaben aus Dokumentinhalten ableiten |
| Lokaler MCP-Server über STDIO | Protokoll aushandeln, Eingaben und Berechtigungen prüfen, Aufträge und Ergebnisse zuordnen | Direkt auf beliebigen Anfragethreads mit WaveLab sprechen |
| Sitzungsverwaltung und Warteschlange | Exklusivbesitz, Ablaufzeiten, Zustandswechsel und offene Vorgänge verwalten | Eine blockierte Sitzung durch einen zweiten Besitzer ersetzen |
| Ein COM-Worker | Alle COM-Objekte erzeugen, aufrufen und freigeben. Bereitschaft prüfen und fest vorgegebene Operationen ausführen | COM-Referenzen mit anderen Threads oder Clients teilen |
| Interner Skriptadapter | Ausschließlich freigegebene Vorlagen mit typisierten Daten für die konkrete WaveLab-Version verwenden | Frei übermittelte Befehle, Methoden, Dateipfade zu Skripten oder dynamische Auswertung zulassen |
| Ergebnisprüfung und lokales Journal | Antwortdatei dekodieren, Kontext und Wirkung prüfen, Status und erforderliche Aufräumarbeiten festhalten | Fehlende Antworten in Erfolg umdeuten oder unbearbeitete Markertexte als Anweisungen verwenden |

**ADR 01 – Lokaler Transport.** Ein zugelassener Client startet die benutzerspezifische Anwendung über die unterstützte STDIO-Integration. Standardausgabe ist ausschließlich für MCP reserviert. Begrenzte, bereinigte Diagnosen laufen über den Fehlerkanal. Kein Netzwerkdienst, kein separat erreichbarer universeller Broker. Die MCP-Version und die unterstützten Fähigkeiten werden mit dem Client ausgehandelt. Der Verbindungsaufbau darf weder WaveLab starten noch ein Dokument öffnen.

**ADR 02 – Ein Besitzer pro Benutzer und interaktiver Sitzung.** Mehrere STDIO-Prozesse sind etwa bei Codex und Claude möglich. In Version 1 beansprucht nur ein Prozess die WaveLab-Sitzung. Die Sperre gilt pro Benutzer, Windows-Sitzung und WaveLab-Zielversion, unabhängig vom Client. Ein zweiter Prozess meldet `session_in_use`, ohne COM zu aktivieren. Eine verlassene Prozesssperre, ein abgelaufener Besitznachweis oder eine andere Prozessstartzeit erzwingen die Wiederprüfung offener Vorgänge. Eine abgelaufene Frist allein erlaubt keine Übernahme. Diese Sperre bindet weder manuelle Bedienung noch fremde Automatisierung.

**ADR 03 – Serielle Ausführung.** Ein dedizierter STA-Thread mit Nachrichtenschleife ist eine zu validierende Windows-Designannahme. Er hält den exklusiven Zugriff vom Vorabgleich bis zur Ergebnisprüfung und zum sicheren Abschluss. Alle COM-Zugriffe einschließlich Bereitschaftsprüfungen werden dort eingeordnet. Ein zweiter Thread darf einen blockierenden Aufruf beobachten, aber keinen Ersatzaufruf starten. Ein möglicher späterer separater Worker-Prozess müsste denselben Exklusivbesitz und dieselben Wiederanlaufregeln einhalten.

**ADR 04 – Begrenzte Warteschlange.** Als Startwerte für den Pilotversuch gelten 16 wartende Aufträge, FIFO und 30 s maximale Wartezeit. Überlast ergibt `queue_full`, Fristablauf vor Beginn `expired_before_dispatch`. Eine Freigabe wird außerhalb der Warteschlange eingeholt und unmittelbar vor der Ausführung erneut geprüft. Veraltete Pläne werden verworfen. Lokale Statusauskünfte dürfen den letzten bekannten Zustand mit Zeitstempel melden. Sie dürfen ihn nicht als frischen WaveLab-Befund darstellen.

**ADR 05 – Kleinster Rückkanal je Aufgabe.** Ein direktes COM-Ergebnis genügt etwa für die Bereitschaft. Für strukturierte Skriptdaten dient zunächst die kontrollierte WAV-Datei aus Abschnitt 6. Ein später dokumentierter direkter Rückkanal wäre vorzuziehen, sofern er dieselben Prüfungen besteht. Das Logfenster ist optional und kann Meldungen ignorieren. Es taugt nicht als verbindlicher Rückkanal.

## 4. Berechtigungen und Zielbindung

### Host und Transport

Die untersuchte Codex-Shell lief mit Low Integrity (RID 4096). Bei fünf COM-Objekten trat `E_ACCESSDENIED` auf. Die reguläre PowerShell, WaveLab und die beobachteten Cubase-MCP-STDIO-Prozesse samt Codex-Elternprozess liefen im untersuchten Benutzerkontext mit Medium Integrity (RID 8192, Sitzung 1). Diese Beobachtung belegt weder die alleinige Fehlerursache noch die künftige Zugriffsberechtigung.

Die Integration erfolgt über die offiziellen MCP-Einstellungen oder `config.toml` [O]. Der Client kann mit `enabled_tools` und `disabled_tools` die Auswahl eingrenzen. `default_tools_approval_mode` und das werkzeugspezifische `approval_mode` steuern die Rückfrage. `startup_timeout_sec` betrifft den Serverstart, `tool_timeout_sec` den Werkzeugaufruf. Die innere Frist muss Zeit für eine geordnete Rückmeldung vor dem Clientabbruch lassen.

**Der erste Nachweis erfolgt im tatsächlichen Host.** Bei Zugriffsverweigerung endet der Versuch mit einer Diagnose. Keine erhöhten Rechte, keine Änderung von Registry, Sandbox, UAC, DCOM oder Systemrichtlinien. Ein erfolgreicher PowerShell-Test ersetzt den Hosttest nicht.

| Berechtigung | Zulässige Wirkung | Voraussetzung |
|---|---|---|
| Diagnose | Version, Funktionsumfang und letzter Status | Keine COM-Aktivierung |
| Verbindung | Bereitschaft prüfen, dabei möglicherweise WaveLab starten | Erlaubnis zum Programmstart oder nachgewiesener Anschluss ohne Start. Fehlt beides, abbrechen. |
| Montage lesen | Bestimmte Testmontage inspizieren, private Hilfsdateien erzeugen und entfernen | Freigabe des Testbereichs und der möglichen Fokuswechsel. Keine Änderung der Nutzdaten. |
| Montage ändern | Eine freigegebene Operation im Arbeitsspeicher | Bestätigter Plan, eindeutige Zielbindung und Rücklesen |
| Export | Neue Datei im freigegebenen Zielbereich | Separate Freigabe für Ziel, Format, Master-Preset und Umfang. Bestehende Dateien bleiben erhalten. |
| Original speichern, schließen, Aufnahme, Verwerfen | Im Pilot gesperrt | Eigenständige spätere Entscheidung je Funktion |

Die Bestätigung bindet Operation, Objekt, Ausgangs- und Zielwerte, betroffene Dateien, Nebenwirkungen, Sitzung und Gültigkeitsfrist. Ein Modellargument wie `confirmed: true` genügt nicht. Der Client muss die betreffende Werkzeugausführung vertrauenswürdig zur Freigabe vorlegen können. Andernfalls bleibt die Änderung deaktiviert. Ein Plan allein erteilt keine Berechtigung.

### Dokumente, Clips und Eigentum

- **Dokument.** Ein `document_ref` bindet Sitzungsgeneration, Dokumenttyp, genehmigten Ursprung und beobachtete Merkmale. Im Pilot sind nur eindeutig erzeugte Testkopien einschließlich der referenzierten Medien vorgesehen. Ein kopiertes `.mon` allein garantiert keine Isolation. Externe Verweise und geteilte Ressourcen sind vorab auszuschließen.
- **Identität.** Möglichst im selben Skript mit dem von `workspace.openMontage` erhaltenen Objekt arbeiten. Die genaue Bindung bei bereits geöffneten Dateien ist zu prüfen. Rate, Spurzahl, Kanalzahl und Clipmerkmale bilden einen Fingerabdruck. Zwei identische Kopien können dieselben Werte liefern. Dieser Vergleich ersetzt nie die eindeutige Zielbindung.
- **Clip.** `clip_ref` gilt nur für eine Momentaufnahme. Native IDs gelten bis zur nachgewiesenen Stabilität nur im jeweiligen Skriptlauf. `clipWithName` liefert den ersten Treffer, `nextClip` garantiert keine zeitliche Reihenfolge. Bei Mehrdeutigkeit oder geänderter Zuordnung abbrechen.
- **Konflikte.** Unmittelbar vor einer Änderung im selben Skript Ziel, erwartete Position, Größe, Name und betroffene Nachbarn prüfen. Wenn sich eine relevante manuelle Änderung nicht erkennen oder ausschließen lässt, bleibt die Aktion für diese Nutzung gesperrt.
- **Eigentum.** Nur zweifelsfrei eigene Hilfsdokumente schließen. Nach `SaveAs` prüfen, welche Datei das Objekt repräsentiert. Bei Unsicherheit weder schließen noch löschen. Kein pauschales `closeAllFilesInActiveGroup`, `undo`, `Quit` oder Zurücksetzen der Master Section.
- **Zeitangaben.** Positionen und Längen sind ganzzahlige Samples. Die Rate je Dokument lesen, Sekunden einmal umrechnen und Rundung im Plan ausweisen. Relative Wünsche an die Ausgangsposition binden. Negative oder nicht sicher darstellbare Werte zurückweisen.

## 5. Fähigkeiten und Werkzeugumfang

Die Werkzeugnamen sind **MCP-Entwürfe**. „Erprobt“ bezeichnet einen lokalen Teilnachweis, „dokumentiert“ den vorgesehenen Zugriff laut [A] oder [I]. Jede Freigabe setzt die zugehörigen Abnahmen in Abschnitt 9 voraus.

| Werkzeug oder Thema | WaveLab-Grundlage | Nachweis und Einordnung |
|---|---|---|
| `session_status`, `capabilities` | Serverseitiger Zustand und Versionsprofil | Basisumfang ohne COM, mit Alter des letzten Befunds |
| `connect`, `check_ready` | `Application.IsReady` | Erprobt, auch ein Kaltstart. Zunächst nur im autorisierten Testhost. |
| `carrier_selftest` | `InnerScript.Execute`, `activeWave.addMarker`, `AudioFile.Open/SaveAs/Close` | Rückweg erprobt. Eigentum, Abschluss und Fokus noch abzunehmen. |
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

1. Der Server vergibt eine neue interne `request_id` und reserviert ein privates lokales Verzeichnis pro Versuch. Eingang, Skript und Ausgang haben eindeutige, serverseitig bestimmte Namen. Vorhandene Ausgänge, Pfadumleitungen, fremde Verzeichnisse und unzulässige Ziele führen zum Abbruch. Nur Daten aus einer kontrollierten Vorlage werden als Hilfs-WAV verwendet.
2. Der Adapter prüft Versionsprofil, Formatpreset, Platz und Schreibbarkeit. Er bereitet die freigegebene Skriptvorlage mit streng typisierten, korrekt als Daten serialisierten Parametern vor. Keine freie Textersetzung in ausführbaren Anweisungen. Ein konkurrierender Austausch der Vorlage oder der Hilfsdateien muss ausgeschlossen sein.
3. Vor Übergabe an WaveLab wird die Ausführungsabsicht lokal dauerhaft erfasst. Das interne Skript prüft das Ziel und bildet ein kleines Antwortobjekt. Ein abgefangener Fehler liefert Phase und begrenzten Fehlercode. Ein Fehler nach einer möglichen Änderung bleibt bis zum Abgleich ungeklärt. Die Nutzdaten werden vor Aktivierung des Trägers gewonnen.
4. Das Skript öffnet und aktiviert den eigenen Träger. Vor dem ersten Marker muss die Bindung an genau diesen Träger sichergestellt sein. Ein fehlgeschlagenes Öffnen darf niemals einen Marker im zuvor aktiven Audiodokument erzeugen. Der Marker trägt ein festes Label und den serialisierten JSON-Kommentar.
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
| `session_status` | Keine | Zustand, Alter, Sitzungsgeneration, Warteschlangentiefe, offene Konflikte |
| `connect` | Start zulässig oder unerwünscht | Bereitschaft, beobachtete Version soweit verifizierbar, aktivierte Fähigkeiten oder konkreter Sperrgrund |
| `montage_overview` | Autorisierter Testverweis oder gültiger `document_ref` | Dokumentbezug, Momentaufnahme, vorhandene geprüfte Felder, Zeitbasis und Nebenwirkungen |
| `list_clips` | Dokument, Snapshot, optional undurchsichtiger Seitenverweis | Clipverweise, Namen, Start und Länge in Samples, Fortsetzung oder `snapshot_stale` |
| `plan_clip_move` | Dokument, Snapshot, Clip, erwartete und gewünschte Position in Samples | Befristete `plan_id`, Vorher/Nachher, Konflikte und Persistenzumfang |
| `apply_clip_move` | Gültige `plan_id` sowie stabiler `operation_id` für denselben fachlichen Auftrag | Nur nach Freigabe. Befund vor und nach der Aktion, Verifikationsgrad, mögliche Restunsicherheit |
| `verify_change` | `operation_id` | Journalbefund und, falls sicher möglich, neuer Leseabgleich ohne erneute Änderung |

**Getrennte Identitäten.** Die MCP-Nachrichten-ID ordnet den Transport zu. Die interne Request-ID gehört zu genau einem Versuch. Die fachliche Operations-ID bleibt bei wiederholter Zustellung stabil. Das Journal bindet sie an Plan und Parameter. Bei gleichem Auftrag wird sein bekannter Stand geliefert, bei anderem Inhalt ein Konflikt. Eine Request-ID allein macht eine Änderung nicht idempotent.

**Beispiel für einen späteren Skill.** Auf „Verschiebe den Clip um eine Sekunde nach rechts“ folgt bei einer geprüften Rate von 48.000 Hz zunächst der Plan „Testmontage, Clip A, Start 48.000 → 96.000 Samples, Länge unverändert. Die Montage bleibt ungespeichert.“ Erst nach Bestätigung, frischem Vorabgleich und erfolgreichem Rücklesen darf die Antwort „Clip A beginnt jetzt bei 2,000 s. Die Änderung ist im Speicher geprüft. Die Montage wurde nicht gespeichert.“ lauten. Bei zwei gleichnamigen Clips werden unterscheidbare Merkmale vorgelegt. Bleibt die Zuordnung unklar, entfällt die Aktion.

Ein späterer WaveLab-Skill kann diese Reihenfolge für Inspektion, Schnitt und Export vereinheitlichen. Er nutzt den gemeldeten Funktionsumfang und bündelt zusammengehörige Werte in einer Abfrage. Autorisierung, Versionsgrenzen und Wirkungsprüfung bleiben Aufgaben des Servers.

## 8. Sitzung, Fehler und Wiederanlauf

Normalweg von `disconnected` über `connecting` und `ready` nach `busy` und zurück zu `ready`. `recovering` prüft einen Verbindungsverlust. `reconciliation_required` sperrt abhängige Änderungen bis zum Abgleich. Unklare globale Auswirkungen sperren die ganze WaveLab-Sitzung. Lokale Diagnose bleibt verfügbar.

| Ereignis | Verbindliche Reaktion |
|---|---|
| Start oder `IsReady = false` | Beim autorisierten Start begrenzt abfragen. Ausgangswerte aus dem Versuch sind 1 s Pause und 90 s Bereitschaftsfrist. Zusätzlich Gesamtfrist einschließlich COM-Aktivierung überwachen. |
| Abbruch vor Übergabe | Auftrag entfernen, `not_dispatched` melden. Bereits erstellte eigene Hilfsdateien sicher aufräumen. |
| Blockierter Aufruf, Clientverlust oder Abbruch nach Übergabe | `outcome_unknown` im Journal. Keine zweite Ausführung, keine erzwungene Prozessbeendigung. Eine Frist beendet keinen bereits laufenden COM-Aufruf. Späte Ergebnisse nur im zugehörigen Abgleich berücksichtigen. |
| `Execute = false`, Ausnahme, fehlende oder ungültige Antwort | Phase und mögliche Teilwirkung prüfen. Nur bei nachweislich ausgebliebener Änderung eindeutigen Fehlschlag melden. Sonst Abgleich verlangen. |
| Abweichendes Ziel oder falscher Rücklesewert | Vor Ausführung `conflict`, nach Ausführung `verification_failed` mit beobachteten Werten und Sperre. Keine automatische Gegenbewegung und kein blindes Undo. |
| `RPC_E_DISCONNECTED` | Alte Referenzen aufgeben, Sitzungsgeneration wechseln, alle Pläne und Verweise verwerfen. Im Versuch half eine frische Sitzung nach regulärem Beenden, gegebenenfalls mit Neustart durch den Benutzer. Offene Änderungen zuerst abgleichen. |
| Hostende oder Absturz | Neue Aufträge stoppen, offene Zustände sichern, COM-Referenzen geordnet freigeben, WaveLab geöffnet lassen. Beim nächsten Start vor der Freigabe das Journal auf unvollständige Vorgänge prüfen. |

Das lokale Journal enthält nur notwendige Metadaten, Phasen, Vergleichswerte, Zeitstempel, Fehlerklasse und Zuordnung eigener Artefakte. Keine vollständigen Skripte, Audiodaten oder Markertexte im normalen Protokoll. Vor einer Änderung muss das Journal beschreibbar sein. Beim Abgleich die Zielidentität erneut herstellen und tatsächliche Werte mit Vorher und Soll vergleichen. Ein passender Endwert zeigt den gegenwärtigen Zustand, beweist aber bei fremden Eingriffen keine Urheberschaft. Ist ein sicherer Abgleich unmöglich, bleiben die Unsicherheit und die Sperre sichtbar. Ein neuer Auftrag erfordert dann eine bewusste Entscheidung nach manueller Prüfung.

## 9. Abnahme und Freigabestufen

Alle Zahlen in diesem Abschnitt sind **vorgeschlagene Abnahmewerte** für das Windows-Testsystem. Sie beschreiben ausstehende Tests. Jede Stufe setzt die vorherige voraus. Die Testumgebung enthält ausschließlich entbehrliche Dokumente und Medien. Für jeden Durchlauf werden Build, Hostversion, Presetprofil, Eingabestand, beobachteter Zustand und Abweichungen protokolliert.

| Stufe | Versuch und messbares Freigabekriterium | NO-GO |
|---|---|---|
| **G0 · Host und Besitz** | Im finalen STDIO-Host alle benötigten COM-Klassen und Signaturen prüfen. Zehn Starts aus vollständig beendetem Zustand und zehn warme Verbindungen. Alle innerhalb der vereinbarten Frist. Zweiter Client bleibt ohne COM-Zugriff. Startverbot und verweigerte Rechte gesondert prüfen. | Rechteänderung nötig, unerwarteter Start, unklare Zielinstanz, konkurrierender Besitzer oder ungültiger Versionsvertrag |
| **G1 · Lesesicherheit und Rückweg** | Mindestens 100 vollständige Lesezyklen über MCP. Zwei gleichartige Montagen, offene ungespeicherte Audiodatei, wechselnder Fokus, fehlender Eingang, fehlendes oder geändertes Preset. Null Marker in Nutzerdokumenten, null unbeabsichtigte Änderungen oder Schließungen. Nur vereinbarte Fokuswechsel. Keine offenen Hilfsdokumente nach normalem Abschluss. | Identität des Ziels oder Trägers unklar, ungewollter Fokusverlust, Speicherdialog, ungeprüfte Nebenwirkung, unerklärte Restdatei |
| **G2 · Protokoll und Datenintegrität** | Positive und negative Testreihe für gültiges JSON, Unicode, Trennfolgen, Grenzgröße ±1 Byte, verkürzte RIFF-Chunks, falsche Längen, Padding, abweichende IDs, doppelte Marker, alte oder verspätete Dateien, unbekannte Schemaversion. Alle gültigen Fälle vollständig, alle ungültigen Fälle sicher verworfen. | Ein falsch positiver Erfolg, eine Verwechslung oder stille Kürzung |
| **G3 · Warteschlange und Ausfälle** | Vier gleichzeitige Anfragereihen mit je 60 gemischten Status- und Leseaufträgen im Besitzerprozess. Überlast, Abbruch, Clientende, verlorene Sperre, blockiertes COM, Neustart und Absturz vor und nach Übergabe simulieren. Maximal ein aktiver COM-Auftrag, jeder Auftrag nachvollziehbar abgeschlossen oder als offen markiert. | Zweite Ausführung, verwaiste Freigabe, nicht zuordenbare Antwort, Übernahme trotz laufender Arbeit |
| **G4 · Dauerbetrieb** | Mindestens drei zusammenhängende Stunden **und** mindestens 180 vollständige geprüfte Runden. Laufzeit, p50/p95/Maximum, Wartezeiten, Handles, privaten Speicher, Hilfsdateien und offene Tabs getrennt messen. Nach 15 min Aufwärmen Messfenster vergleichen. Als Startkriterium höchstens 10 % Anstieg der Medianwerte für Speicher und Handles zwischen erstem und letztem 15-min-Fenster nach Aufwärmen und kein fortlaufender unerklärter Anstieg. | Abgebrochener Lauf, Crash, Hänger, falsche Daten, unkontrolliertes Ressourcenwachstum oder offene Fehler |
| **G5 · Einzeländerung** | Erst an Testkopien. Mindestens 30 bestätigte Verschiebungen mit frischem unabhängigen Rücklesen. Zusätzlich doppelte Operations-ID, zwei konkurrierende Pläne, manuelles Verschieben, Tabwechsel, gleichnamige Clips, falsche Freigabe und Abbruch unmittelbar nach Änderung. Nur eine Wirkung pro Auftrag. Vergleich von Clip, Nachbarn, Quelldateien und gespeichertem Montagezustand. | Falsches Objekt, fremde Änderung überschrieben, fehlende Bestätigung, unbelegte Erfolgsmeldung oder automatische Wiederholung bei unklarem Ausgang |
| **G6 · Persistenz und Export** | Je Funktion gesondert. Neue Zielnamen, unbeschreibbares Ziel, vorhandene Datei, belegte Datei, fehlendes Plug-in und falsches Preset testen. Ausgabe unabhängig öffnen, Format, Kanäle, Rate, Dauer, erwartetes Signal und erforderliche Metadaten kontrollieren. Originalmedien vor und nach dem Lauf vergleichen. | Überschreiben, unklare Master-Section-Wirkung, fehlende Ausgabekontrolle oder nicht belegbare Speicherfunktion |

Bei G1 und G5 reichen Dateivergleiche allein nicht aus. Auch im Speicher befindliche Änderungen, Auswahl, aktiver Tab und Änderungskennzeichen sind während der Abnahme unabhängig zu beobachten. Kann eine unverzichtbare Eigenschaft im späteren Betrieb nicht abgesichert werden, bleibt die betreffende Funktion auch nach gelungenen Einzeltests gesperrt.

### Rollout

1. **Technische Erprobung nach eigenem Auftrag.** G0 bis G2 mit isolierten Testdaten. Bei nicht beherrschbarem Fokus- oder Identitätsproblem endet der Umfang bei lokalem Status und sicher geprüften direkten COM-Funktionen.
2. **Lesepilot nach G3 und G4.** Erst die minimale Übersicht freigeben. Cliplisten separat gegen leere, große und mehrdeutige Montagen prüfen. Bei Regression die betroffene Fähigkeit sofort deaktivieren und offene Vorgänge erhalten.
3. **Kontrollierte Bearbeitung nach G5.** Zunächst nur Verschieben in isolierten Kopien. Weitere Änderungen jeweils mit eigenem Vorher-/Nachher-Nachweis. Originale benötigen eine gesonderte Freigabe.
4. **Export nach G6.** Erst eine vollständig spezifizierte Format-/Presetkombination. Für dauerhafte Montageänderungen bleibt ein belastbarer Speicher- und Wiederöffnungsnachweis erforderlich.

## 10. Paket, Wartung und offene Entscheidungen

Vorgesehen ist ein lokal installiertes, signiertes Windows-Paket mit fest zugeordnetem Server, Versionsprofil, geprüften Vorlagen, Testträger und Prüfdaten. Die Zielarchitektur des Prozesses wird mit der gewählten COM-Anbindung validiert. Laufzeit und Sprache sind offen. Installation und Update erfolgen benutzerautorisiert außerhalb einer aktiven Sitzung. Das Paket registriert keine eigenen WaveLab-COM-Klassen und ändert keine Benutzerpresets.

Das Profil verbindet WaveLab-Build, COM-Vertrag, Skriptfunktionen, Rückkanalschema und geprüftes Formatpreset. Das Benutzerpreset ist eine eigene Abhängigkeit. Name allein belegt die Einstellungen nicht. Vor der Freigabe sind Identität und Verhalten mit einer bekannten Datei zu prüfen. Eine Änderung sperrt den betroffenen Kanal bis zum erneuten Selbsttest. Ein späteres Produktpreset braucht einen eindeutig benannten, vom Benutzer freigegebenen Einrichtungsweg.

Bei unbekanntem Build bleibt die Diagnose verfügbar. Neues Profil erst nach Kompatibilitätsprüfung der betroffenen Stufen aktivieren. **WaveLab 14 ist eine eigene Qualifikation.** Weder ProgIDs noch Signaturen oder Markerformat werden hochgezählt oder vorausgesetzt. Bei Rückkehr zu einer früheren Serverversion muss das Journal lesbar bleiben. Ist es inkompatibel, keine Änderungen bis zur Klärung.

| Offene Entscheidung | Benötigter Nachweis |
|---|---|
| Kann der vorgesehene Codex-Host COM regulär nutzen? | G0 im tatsächlich gestarteten Serverprozess |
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
