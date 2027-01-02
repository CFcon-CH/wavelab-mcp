# Zweiter Versuch mit WaveLab Pro 13.0.40 (S3), 2. Januar 2027, 13:35 bis 13:46 Uhr

**Ergebnis: nicht bestanden.** Die Bridge öffnete WaveLab, bestätigte die Verbindung aber nicht. Sie meldete `verification_failed` und sperrte die Sitzung. Der zweite geplante Start fand nicht statt.

Teststand `636f731dda26e43ee297213eda5d72105d4e921c`, Paket 0.1.9, WaveLab 13.0.40.1355. Es wurden keine Dateien geöffnet.

| Zeit | Gemessen |
|---|---|
| 13:37:38,417 | Auftrag im Journal |
| 13:37:38,472 | WaveLab startet. Ein Prozess mit dem Namen WaveLab13 |
| 13:37:39 | Letzter Zugriff auf die Programmdatei `WaveLab Startup.exe`, die WaveLab mitbringt |
| 13:37:40,858 | Ergebnis `verification_failed` |
| 13:37:41,076 | Erstes sichtbares Fenster, um 13:37:43,854 das Hauptfenster |
| 13:40:37,484 | Hauptfenster über das X geschlossen |
| 13:40:38,663 | Prozess endet mit Code 0, obwohl die Bridge ihre COM-Referenz noch hält |
| bis 13:42:38 | Kein neuer WaveLab-Prozess |

**Nicht ausgeführt:** weitere Verbindungen, zweite Bridge, Testton und Testmontage, hartes Ende der Bridge.

**Belegt:**
- Ein über COM geöffnetes WaveLab beendet sich nach dem Schliessen des Hauptfensters selbst, gemessen in einem Fall.
- Die Bridge bemerkte das Ende nicht. Ohne Nachweis beim Start beobachtete sie den Prozess nicht. Ihr Hinweis beim Beenden nannte WaveLab weiter offen, und die Sperre liess sich nicht lösen.
- Die Prozesszählung der Bridge zählte jeden Namen, der mit `WaveLab` beginnt, und brach bei mehr als einem sofort ab. Mit dem Hilfsprogramm in der Liste tritt im Test ohne WaveLab derselbe Abbruch auf.

**Vermutung, nicht gemessen:** `WaveLab Startup` lief beim Abbruch noch und wurde als zweites WaveLab gezählt. Der Beobachter erfasste nur den Namen WaveLab13. Andere Ursachen für denselben Fehler sind nicht ausgeschlossen. Ob WaveLab zu diesem Zeitpunkt schon bereit war, ist nicht bekannt.

**Nebenwirkung:** Vier Einstellungsdateien waren danach verändert, von derselben Art wie im ersten Versuch. Sie wurden auf den Stand direkt vor dem Versuch zurückgestellt und verglichen, ohne Abweichung.

**Folgen:**
- Das Hilfsprogramm gilt nach der Aktivierung nicht mehr als zweites WaveLab. Unklare Zwischenstände werden bis zur Startfrist erneut geprüft, ein echter Widerspruch bleibt endgültig (PR 92).
- Jeder gescheiterte Start nennt den Schritt (PR 92 und 94).
- Das Ende von WaveLab wird auch ohne Nachweis erkannt, und eine Sperre ohne Wirkung auf Dokumente lässt sich lösen (PR 93).
- Der Beobachter erfasst beim nächsten Versuch alle Programme, deren Name mit `WaveLab` beginnt.
