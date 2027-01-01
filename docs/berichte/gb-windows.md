# Abnahme GB Windows

Abnahme der Bridge-App ohne WaveLab nach Issue 10, am 01.01.2027, Nachprüfung der Lesefreigabe in der Nacht zum 02.01.2027.

**Ergebnis:** Der Punkt Lesefreigabe ist für reines Lesen unter Windows (S3 bis S7) erfüllt, die Abnahme GB Windows nach Issue 10 bleibt offen. Die Lesefreigabe ist im Produkt eingeschaltet und im Testrechner wie vorgesehen erteilt. Eine belegte Erstinstallation ist das nicht, Änderungen an WaveLab bleiben gesperrt. Auf `main` gibt es noch kein zugelassenes WaveLab-Profil, deshalb endet ein gültiger Aufruf von `connect` nach der Lesefreigabe mit `profile_mismatch`. Status und Diagnose über den Adapter sind davon nicht betroffen. Zwei Punkte sind nicht vollständig am Testrechner, sondern nur in den automatischen Tests belegt, echte Aufrufe von Claude und Codex stehen aus. Beides steht unter „Offen“. Zwei Fehler wurden gefunden und behoben.

## Stand und Testort

| Punkt | Wert |
|---|---|
| Quellstand | `c973873` auf `main` |
| Pakete | 0.1.0 und 0.1.1 aus diesem Stand, im Testrechner gebaut. Unterschied ist nur die Versionsnummer |
| Teststand | 0.1.2 aus `cc7cdc82`, Branch `test/gb-windows`. Er beruht auf `90d18f0` und schaltet die Lesefreigabe ein. Ihm fehlt gegenüber `c973873` nur Verbindungscode, den die App dort noch nicht benutzt. Der Branch wird nicht gemergt |
| Nachprüfung | 0.1.3 und 0.1.4 aus den Zwischenständen `92ecd72` und `ea2f48d` von PR 73: Symbol, Fenstergrösse, Ziehen und Entfernen mit Antwort „Ja“. 0.1.5 aus `f8311e6` auf `main`: Update über 0.1.4, beide Fenster bei 100 %, Symbol, Messung, stilles Entfernen |
| Lesefreigabe im Produkt | 0.1.7 aus `a46f0de` auf `main`, im Testrechner gebaut |
| Testort | Virtueller PC auf einem NAS, Windows 11 Enterprise Evaluation, Bildschirm 1280x800 |
| Konten | Ein Administrator und zwei normale Konten, ohne Passwort. Geprüft wurde in den normalen Konten |
| WaveLab | nicht installiert |

Prüfsummen (SHA-256):

- 0.1.0: `e92451eebc24941215863b757388b1846f8335798b4144d6b3449faf63a53d32`
- 0.1.1: `8ffeb265e2b57ca341b71b7ad706446c1fbbc841497fa086712bb71bf8292df0`
- 0.1.2: `6701caa992275cdbf8c9379936eb48b34e84c66b6c2757dd9d69829a64fae2d7`
- 0.1.3: `f614911dbd56f49711c945a4a3bb6bfd0e2c1622c4f557634c00e5c2a34fbfa9`
- 0.1.4: `3635fe203fbfe8cd3454820d1d7e63907ce77b3bc36bed9b8d3266ec5295c887`
- 0.1.5: `581d5a73ad17662eaaaaa8b7cd10021f432623ecd4ddf6c84e54b2d399984813`
- 0.1.7: `9bc9b923247885aa36a1e379bcf86d78a380f6ac32d4db18d6d8d26e303dd1e5`

Als Client diente ein Prüfskript, das den installierten Adapter startet und MCP über die Standardkanäle spricht. Für `claude` und `codex` standen Attrappen bereit, die ihre Aufrufe aufzeichnen. WaveLab ersetzte ein harmloses Programm unter dem Namen `WaveLab13.exe`.

## Transport, Besitz und Journal

| Fall | Beobachtung | Ergebnis |
|---|---|---|
| Bindung | nur `127.0.0.1:7730` | bestanden |
| Client im selben Konto und in derselben Sitzung | angenommen, Status und Diagnose kommen an | bestanden |
| Zweite Bridge in derselben Sitzung | „läuft bereits eine Bridge“, kein Port | bestanden |
| Bridge in anderer Anmeldesitzung | „Port belegt“, die erste Bridge läuft weiter | bestanden |
| Adapter aus anderem Konto | keine geprüfte Verbindung, kein Auftrag gesendet | bestanden |
| Fremdes Programm auf dem Port | Bridge meldet „Port belegt“, der Adapter sendet keinen Auftrag, das fremde Programm läuft weiter | bestanden |
| Niedrige Integritätsstufe, eingeschränktes Token | `client_not_authorized` | bestanden |
| AppContainer | keine Verbindung | bestanden |
| 17 Clients zugleich | 16 verbunden, der 17. wartet und kommt nach, sobald einer geht | bestanden |
| Reconnect | Bridge hart beendet: klare Meldung. Nach dem Neustart arbeitet derselbe Client ohne eigenen Neustart weiter | bestanden |
| Journal fehlt oder ist leer | gesperrt, Grund genannt | bestanden |
| Nachweis fehlt | gesperrt, „Erstinstallation nicht belegt“ | bestanden |
| Journal und Nachweis fehlen | gesperrt, „Erstinstallation nicht belegt“ | bestanden |
| Offener Auftrag im Journal (Testjournal) | gesperrt. „Sperre prüfen“: Ende nicht belegt, Sperre bleibt | bestanden |
| Ende belegt, Wirkung unklar (Testjournal) | „Abgleich noch nicht verfügbar“, Sperre bleibt | bestanden |
| WaveLab-Aktivierungen | WaveLab ist nicht installiert und nicht registriert, es gab keine | bestanden |

Der bewusst akzeptierte Restfall bleibt: Gehen Journal und Nachweis zugleich verloren, fällt eine alte Sperre nach einer neuen Lesefreigabe nicht auf. Der Dialog nennt das.

## Lesefreigabe

Geprüft am Paket 0.1.7 aus `main`, in einem normalen Konto. Journal und Nachweis früherer Tests waren vorher weggelegt. Die Fälle „WaveLab“ läuft, Abbrechen und Erlauben waren zuvor schon am Teststand 0.1.2 bestanden.

| Fall | Beobachtung | Ergebnis |
|---|---|---|
| Erster Start | „Gesperrt: noch nicht eingerichtet“, `connect` endet mit `installation_unproven` | bestanden |
| „WaveLab“ läuft | abgelehnt mit „WaveLab läuft“, kein Dialog | bestanden |
| Abbrechen | weder Journal noch Nachweis. Es bleiben nur leere Ordner und eine leere Sperrdatei | bestanden |
| Erlauben | erst nach dem Häkchen möglich, gilt erst nach dem Neustart der Bridge | bestanden |
| Nach dem Neustart | keine Sperre mehr, „Nicht mit WaveLab verbunden“ | bestanden |
| `connect` mit und ohne Starterlaubnis | `profile_mismatch`, kein Prozess namens WaveLab | bestanden |
| Umgebung | nur `127.0.0.1:7730`, Port 7720 frei, Firewall und Defender eingeschaltet, keine Regel für die App | bestanden |
| Stilles Entfernen | Programm weg, Journal und Nachweis bleiben | bestanden |

Die Pakete bis 0.1.5 ausser dem Teststand 0.1.2 bieten die Lesefreigabe nicht an.

## Fenster, Infobereich und Symbol

| Fall | Beobachtung | Ergebnis |
|---|---|---|
| Start ohne Client | alle Angaben sichtbar, Zustand mit Grund | bestanden |
| Schliessen, Öffnen aus dem Infobereich, Beenden | wie beschrieben | bestanden |
| Symbol in Fenster und Infobereich | neutral. Das Symbol von WaveLab ist im Code nicht freigegeben, deshalb bleibt es mit vorhandener, unlesbarer, beschädigter und fehlender Datei beim neutralen | bestanden |
| Symbol in Setup, Startmenü und Taskleiste | Befund 1, nach der Behebung richtig | bestanden |
| Grösse der Fenster bei 100, 150 und 175 % | Befund 2, nach der Behebung passen beide Fenster samt Knöpfen in den Arbeitsbereich | bestanden |
| Ziehen mit der Maus | Das Fenster bleibt, wo man es loslässt. Geprüft mit einem Bildschirm | bestanden |

## Lautheit messen

| Fall | Beobachtung | Ergebnis |
|---|---|---|
| Testton in einem Ordner mit Umlaut und Leerzeichen | -20,0 LUFS und -20,0 dBTP, wie berechnet | bestanden |
| Datei ausserhalb des Ordners | `path_not_allowed` | bestanden |
| Ganzes Laufwerk, `subst`-Laufwerk, Verknüpfung, Netzwerkpfad, CD | abgelehnt mit Grund, die bisherige Wahl bleibt | bestanden |
| Ausschalten | Die Wahl ist gelöscht | bestanden |

## Einrichten, Anbinden und Entfernen

| Fall | Beobachtung | Ergebnis |
|---|---|---|
| Installation | ohne Administratorrechte, Warnung von Windows wie in der Anleitung | bestanden |
| Codex und Claude Code eintragen und entfernen (Attrappen) | richtige Aufrufe, Sicherung vorher, ein vorhandener Eintrag bleibt | bestanden |
| Erweiterung für Claude Desktop vorbereiten | Lokale Erweiterungsdatei und Eintrag zur Vorbereitung angelegt. Das belegt keine Installation in Claude Desktop. Kein doppelter Weg neben Claude Code | bestanden |
| Update bei laufender Bridge oder laufendem Adapter | Das Setup wartet. Einträge, Ordner und Nachweise bleiben | bestanden |
| Zurück auf die ältere Version | möglich, Daten bleiben | bestanden |
| Stilles Entfernen bei laufender Bridge | entfernt nichts | bestanden |
| Entfernen | Programm und Startmenü weg, eigener Eintrag entfernt. Journal, Nachweis und Sicherungen bleiben | bestanden |
| Frage zu Claude Desktop, Antwort „Nein“ | Lokale Erweiterungsdatei und ihr Eintrag bleiben | bestanden |
| Frage zu Claude Desktop, Antwort „Ja“ | Lokale Erweiterungsdatei und ihr Eintrag gelöscht, Journal und Einrichtungsnachweis bleiben. In Claude Desktop selbst ändert das Setup nichts | bestanden |
| Firewall, Defender, Port 7720 | Firewall und Defender bleiben eingeschaltet, keine Regel verweist auf die App, Port 7720 frei | bestanden |

Die Zahl der Firewall-Regeln stieg während der Prüfung mit den Anmeldungen der Konten. Keine der Regeln nennt die App, weder im Namen noch im Programmpfad.

## Befunde

1. **Kein Programmsymbol.** Startmenü und Taskleiste zeigten das allgemeine Windows-Symbol. Behoben mit PR 73.
2. **Fenster höher als der Bildschirm.** Bei 1280x800 waren im Dialog „Clients anbinden“ die Meldung und „Schliessen“ nicht erreichbar, im Hauptfenster rutschte „Bridge beenden“ unter die Taskleiste. Behoben mit PR 73: Beide Fenster bleiben samt Rahmen im Arbeitsbereich, der Inhalt lässt sich blättern.

Beobachtung ohne Fehler: Ist das Fenster geschlossen und startet man die App noch einmal, erscheint ein zweites Fenster mit dem Hinweis auf die laufende Bridge. Das erste kommt nicht von selbst nach vorn.

## Offen

- Versuch mit Claude Desktop sowie echte Aufrufe von Claude Code und Codex. Der Client in dieser Abnahme war ein Skript, das den ausgelieferten Adapter benutzt.
- Beenden mit gefüllter Warteschlange oder laufendem Auftrag und die Fälle der Verbindungsgrenze aus S8. Ohne zugelassenes WaveLab-Profil nimmt die Bridge keinen Auftrag in die Warteschlange. Diese Fälle sind nur in den automatischen Tests an der zusammengesetzten Bridge mit einer Attrappe belegt (`BridgeHostTests`, `MessageDispatchTests`).
- Messordner auf einem NAS über NFS. Dafür wäre eine zusätzliche Windows-Funktion nötig.
- Qualifizierter Nachweis der Erstinstallation. Für reines Lesen unter Windows ersetzt ihn die Lesefreigabe, für Änderungen bleibt er nötig.
- Ziehen zwischen zwei Bildschirmen mit verschiedener Skalierung. Der Testrechner hat nur einen, geprüft ist das nur in den automatischen Tests.
- Die letzte Korrektur aus PR 73 (Inhalt wächst während des Ziehens). Belegt nur in den automatischen Tests.
- macOS.

## Lizenz des Testrechners

- Die Evaluierungsversion von Windows darf in einer virtuellen Maschine laufen, als eine Instanz und ohne Kosten (Ziffern 2.b und 2.d.iv).
- Erlaubt sind nur Test, Bewertung und Vorführung, kein echter Betrieb und keine Nutzung nach dem Ablauf von 90 Tagen (Ziffer 14.d).
- Ziffer 2.b nimmt Geräte aus, auf die ausschliesslich über ein Netzwerk zugegriffen wird. Ob die Konsole des NAS darunter fällt, ist offen.
- Aktivierung und Updates laufen automatisch. Bei der Einrichtung sind die sparsamsten Datenschutzangaben gewählt.

Der Testrechner ist ausgeschaltet und dient nur weiteren Tests dieser App.
