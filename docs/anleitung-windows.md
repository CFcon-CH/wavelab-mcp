# WaveLab MCP Bridge unter Windows einrichten

Für Windows mit x64-Prozessor. Administratorrechte sind nicht nötig, installiert wird nur für den angemeldeten Benutzer. Die .NET-Laufzeit ist enthalten. Kein Produkt von Steinberg.

## Installieren

1. Prüfsumme vergleichen: `Get-FileHash .\WaveLabMcpBridge-<Version>-win-x64.exe` in PowerShell muss den Wert aus `SHA256SUMS.txt` ergeben.
2. Die Datei starten. Das Paket hat keine Signatur, deshalb warnt Windows voraussichtlich. Stimmt die Prüfsumme, geht es über „Weitere Informationen“ und „Trotzdem ausführen“ weiter. Ist Smart App Control eingeschaltet, blockiert Windows das Paket ganz.
3. Die Bridge starten. Sie muss laufen, solange ein Client sie braucht. Schliessen versteckt nur das Fenster, beendet wird sie mit „Bridge beenden“.

Die Einrichtung startet WaveLab nicht und erlaubt kein Lesen aus WaveLab.

## Anbinden

Im Fenster der Bridge „Clients anbinden“ wählen. Der Dialog zeigt für jeden Client den Befehl und die Datei, die dieser Befehl ändert. Vorher legt die Bridge neben der Datei eine Sicherung an. Sie kann Geheimnisse aus den Einstellungen enthalten und lässt sich löschen, sobald alles läuft.

| Client | Gilt für |
|---|---|
| Claude Code | Terminal und lokale Code-Sitzungen der Desktop-App |
| Codex | Codex, ChatGPT-Desktop-App und IDE-Erweiterung auf diesem Computer |

- **Claude Code:** Lokale Code-Sitzungen laden auch die Server aus Claude Desktop. Bitte deshalb zuerst dort beide Listen ansehen und die Fragen im Dialog beantworten. Steht WaveLab schon dort, oder ist es unklar, trägt die Bridge nichts ein.
- Die Befehle `claude` und `codex` müssen installiert sein. Die Desktop-App allein genügt nicht.
- Einen vorhandenen Eintrag `wavelab` überschreibt die Bridge nicht.
- Sind `CLAUDE_CONFIG_DIR` oder `CODEX_HOME` gesetzt, ändert die Bridge bei diesem Client nichts.

Danach den Client neu starten. „Verbindung prüfen“ zeigt, ob Adapter und Bridge antworten. Ob der Client sie benutzt, zeigt ein Aufruf von `wavelab_status` im Client.

## Aktualisieren

1. Die Bridge beenden, ebenso Claude und Codex, auch im Infobereich. Solange ein Adapter läuft, wartet das Setup.
2. Das neue Paket starten.

Einträge bei den Clients, Journal, Einrichtungsnachweis, Lesefreigabe und eine bestehende Sperre bleiben erhalten. Die Rückkehr zu einer älteren Fassung geht gleich. Kann sie das Journal nicht lesen, bleibt die Steuerung gesperrt.

## Entfernen

Nur die Anbindung: im Dialog „Bei … entfernen“. Die Bridge entfernt nur einen Eintrag, den sie selbst angelegt hat und der unverändert ist. Sonst nennt sie den Befehl zum Entfernen von Hand:

```
claude mcp remove --scope user wavelab
codex mcp remove wavelab
```

Das ganze Programm: Bridge, Claude und Codex beenden, dann in den Windows-Einstellungen unter „Installierte Apps“ die „WaveLab MCP Bridge“ deinstallieren. Dabei werden auch die eigenen, unveränderten Einträge entfernt.

Journal und Einrichtungsnachweis bleiben auf dem Computer. Sonst wäre eine alte Sperre nach einer neuen Installation nicht mehr erkennbar. Auch die Sicherungen neben den Einstellungen der Clients bleiben liegen.
