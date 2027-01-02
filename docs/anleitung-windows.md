# WaveLab MCP Bridge unter Windows einrichten

Für Windows mit x64-Prozessor. Administratorrechte sind nicht nötig, installiert wird nur für den angemeldeten Benutzer. Die .NET-Laufzeit ist enthalten. Kein Produkt von Steinberg.

## Installieren

1. Prüfsumme vergleichen: `Get-FileHash .\WaveLabMcpBridge-<Version>-win-x64.exe` in PowerShell muss den Wert aus `SHA256SUMS.txt` ergeben.
2. Die Datei starten. Das Paket hat keine Signatur, deshalb warnt Windows voraussichtlich. Stimmt die Prüfsumme, geht es über „Weitere Informationen“ und „Trotzdem ausführen“ weiter. Ist Smart App Control eingeschaltet, blockiert Windows das Paket ganz.
3. Die Bridge starten. Sie muss laufen, solange ein Client sie braucht. Schliessen versteckt nur das Fenster, beendet wird sie mit „Bridge beenden“.

Das Installieren startet WaveLab nicht und erlaubt kein Lesen aus WaveLab.

## Anbinden

Im Fenster der Bridge „Clients anbinden“ wählen. Der Dialog zeigt für Claude Code und Codex den Befehl und die Datei, die dieser Befehl ändert. Vorher legt die Bridge neben der Datei eine Sicherung an. Sie kann Geheimnisse aus den Einstellungen enthalten und lässt sich löschen, sobald alles läuft.

| Client | Gilt für |
|---|---|
| Claude Desktop | Chat und lokale Code-Sitzungen der Desktop-App |
| Claude Code | Terminal und lokale Code-Sitzungen der Desktop-App |
| Codex | Codex, ChatGPT-Desktop-App und IDE-Erweiterung auf diesem Computer |

- **Claude Desktop oder Claude Code:** Bitte nur einen der beiden Wege wählen. Lokale Code-Sitzungen laden die Server aus beiden, WaveLab würde dort doppelt erscheinen.
- **Vor jedem Eintragen bei Claude** in den Einstellungen von Claude Desktop beide Listen ansehen und die Fragen im Dialog beantworten. Steht WaveLab schon dort oder bei Claude Code, oder ist es unklar, trägt die Bridge nichts ein.
- Für Claude Code und Codex müssen die Befehle `claude` und `codex` installiert sein. Die Desktop-App allein genügt dafür nicht.
- Einen vorhandenen Eintrag `wavelab` überschreibt die Bridge nicht.
- Sind `CLAUDE_CONFIG_DIR` oder `CODEX_HOME` gesetzt, ändert die Bridge bei diesem Client nichts.

### Claude Desktop

Die Bridge ändert in Claude Desktop nichts. Sie bereitet eine Erweiterung vor, installiert wird sie von Hand:

1. Beide Listen ansehen und am besten als Bildschirmfoto festhalten, dann die Fragen im Dialog beantworten.
2. „Erweiterung vorbereiten“ wählen. Die Bridge erzeugt eine Datei und öffnet sie. Der Name enthält eine zufällige Kennung, zum Beispiel „WaveLab MCP 4F7A21C9“. Öffnet Windows die Datei nicht, in Claude Desktop in den Einstellungen unter „Extensions“ die Datei installieren, die der Dialog nennt.
3. Die Erweiterung in Claude Desktop installieren.
4. Im Dialog „Installation bestätigen“ wählen. Erst damit hält die Bridge fest, dass die Erweiterung von ihr stammt. Fehlt die vorbereitete Datei oder wurde sie ersetzt, hält sie nichts fest.

„Erweiterung prüfen“ startet den Adapter, wenn der Befehl in der Datei zum installierten Adapter gehört. Die Datei enthält den Ordner der Installation und damit meist den Benutzernamen, bitte nicht weitergeben. Nach einem Update der Bridge braucht es keine neue Erweiterung.

### Danach

Danach den Client neu starten. „Verbindung prüfen“ zeigt, ob Adapter und Bridge antworten. Ob der Client sie benutzt, zeigt ein Aufruf von `wavelab_status` im Client.

## Lautheit messen

Ein Client kann mit `measure_loudness` die Lautheit einer gespeicherten WAV-Datei messen. WaveLab braucht es dafür nicht. Am Anfang ist das Messen ausgeschaltet.

1. Im Fenster der Bridge unter „Lautheit messen“ auf „Ordner wählen …“ klicken.
2. Einen Ordner wählen. Seine Unterordner gehören dazu. Das Fenster zeigt danach „Eingeschaltet“ und den Ordner.
3. Dem Client den vollständigen Pfad der Datei nennen. Bietet er das Werkzeug noch nicht an, hilft eine neue Sitzung.

- Die Bridge liest nur und ändert keine Datei. Ein Client kann den Ordner nicht ändern und erfährt ihn nicht.
- Es geht nur ein Ordner auf einer lokalen Platte, kein ganzes Laufwerk. Ordner auf einem NAS oder Netzlaufwerk gehen nicht, egal wie das Laufwerk verbunden ist. Bitte die Datei auf eine lokale Platte kopieren. Auch Verknüpfungen zu anderen Ordnern, mit `subst` zugeordnete Laufwerke und Ordner aus einer Cloud lehnt die Bridge ab. Die bisherige Auswahl bleibt dann bestehen.
- „Ausschalten“ und ein neuer Ordner gelten sofort. Das Ergebnis einer laufenden Messung wird verworfen.
- Die Auswahl gilt auch nach einem Neustart, wenn es noch derselbe Ordner ist. Sonst ist das Messen aus, und das Fenster sagt es. Gespeichert ist sie in `%LOCALAPPDATA%\CFcon\WaveLabMcpMeasuring\folder.txt`. „Ausschalten“ löscht diese Datei, das Deinstallieren nicht. Gelingt das Löschen nicht, sagt es das Fenster. Dann bitte nochmals ausschalten, sonst kann die Auswahl nach einem Neustart wieder gelten.

## Lesefreigabe

**Das Lesen aus WaveLab geht in dieser Fassung noch nicht, auch nicht mit der Lesefreigabe.** Die Bridge startet WaveLab nicht und verbindet sich nicht damit. Die Freigabe ist nur die Vorbereitung dafür.

Mit der Lesefreigabe darf die Bridge in diesem Windows-Konto verbinden und lesen, aber nichts ändern. Erteilt wird sie nur im Fenster der Bridge, ein Client kann das nicht.

1. WaveLab und jede andere Bridge beenden, auch in anderen Anmeldesitzungen. Die Bridge prüft das vor und nach der Bestätigung und ändert nichts, wenn noch etwas läuft.
2. Im Fenster der Bridge „Lesen einrichten“ wählen. Der Dialog nennt die Risiken, die bleiben.
3. Nur bestätigen, wenn in diesem Konto kein alter Auftrag an WaveLab mehr läuft. Das kann die Bridge nicht selbst feststellen. Dann „Lesen erlauben“ wählen.
4. Die Bridge beenden und neu starten. Erst danach gilt die Freigabe.

## Aktualisieren

1. Die Bridge beenden, ebenso Claude und Codex, auch im Infobereich. Solange ein Adapter läuft, wartet das Setup.
2. Das neue Paket starten.

Bridge und Adapter kommen zusammen mit dem Paket; danach den Client neu starten.

Einträge bei den Clients, Journal, Einrichtungsnachweis, Lesefreigabe und eine bestehende Sperre bleiben erhalten. Die Rückkehr zu einer älteren Fassung geht gleich. Eine ältere Bridge kennt die neuen Ablehnungscodes des Startschutzes im Journal nicht. Kann sie das Journal deshalb nicht lesen, bleibt die Steuerung gesperrt. In diesem Fall wieder die neuere Fassung mit ihrem passenden Adapter verwenden; das Journal weder löschen noch bearbeiten.

## Entfernen

Nur die Anbindung: im Dialog „Bei … entfernen“. Die Bridge entfernt nur einen Eintrag, den sie selbst angelegt hat und der unverändert ist. Sonst nennt sie den Befehl zum Entfernen von Hand:

```
claude mcp remove --scope user wavelab
codex mcp remove wavelab
```

In Claude Desktop entfernt der Benutzer die Erweiterung selbst:

1. „Herkunft anzeigen“ nennt Name, Kennung und Version der eigenen Erweiterung.
2. In Claude Desktop unter „Extensions“ den passenden Eintrag entfernen, wenn es genau einen gibt. Ist die Kennung dort nicht sichtbar, genügt genau ein Eintrag „WaveLab MCP“. Erteilte Freigaben für Werkzeuge hindern das nicht, sie können aber verloren gehen.
3. Noch einmal beide Listen ansehen, die Fragen beantworten und „Entfernen bestätigen“ wählen. Erst dann löscht die Bridge die erzeugte Datei und den Nachweis.

Kann die Bridge die Herkunft nicht bestätigen, etwa weil die Installation nie bestätigt wurde, sagt sie das. Die Erweiterung lässt sich in Claude Desktop trotzdem selbst entfernen.

Das ganze Programm: zuerst die Erweiterung in Claude Desktop entfernen, falls sie dort steht. Dann Bridge, Claude und Codex beenden, dann in den Windows-Einstellungen unter „Installierte Apps“ die „WaveLab MCP Bridge“ deinstallieren. Dabei werden auch die eigenen, unveränderten Einträge bei Claude Code und Codex entfernt. In Claude Desktop entfernt das Deinstallieren nichts. Liegen die erzeugte Datei oder ihr Nachweis noch da, fragt es, ob die Erweiterung dort schon entfernt ist, und löscht beide nur bei „Ja“. Ein stilles Deinstallieren fragt nicht und lässt sie liegen.

Journal und Einrichtungsnachweis bleiben auf dem Computer. Sonst wäre eine alte Sperre nach einer neuen Installation nicht mehr erkennbar. Auch die Sicherungen neben den Einstellungen der Clients bleiben liegen.
