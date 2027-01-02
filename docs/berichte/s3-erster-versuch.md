# Erster Versuch mit WaveLab Pro 13.0.40 (S3), 2. Januar 2027, 04:41 bis 04:46 Uhr

**Ergebnis: nicht bestanden.** Die Bridge erreicht ein normal geöffnetes WaveLab nicht. Beim Versuch entstand kurz ein zweiter WaveLab-Prozess.

Teststand `e413e9598b91fbf75173b9e6f695183ae2a24133`, Paket 0.1.8, WaveLab 13.0.40.1355. Es wurden keine Dateien geöffnet und keine Eingaben in WaveLab gemacht. Dieser Bericht dokumentiert den Versuch vor dem Startschutz; er ist kein Test des Startschutzes.

| Schritt | Ergebnis |
|---|---|
| Kopie der Einstellungen | 137 Dateien, keine Abweichung |
| Zehn Verbindungen ohne Starterlaubnis, WaveLab geschlossen | 10 von 10 `start_forbidden`, kein WaveLab-Prozess |
| Erster Start über COM mit dem Testwerkzeug | Prozessnummer oberhalb 65535, IPID 65535, Rückruf gelungen, Bereitschaft und Version belegt |
| Reguläres Beenden | Ein Befehl, Prozess nach spätestens zwei Sekunden beendet |
| Vergleich der Einstellungen | Vier Änderungen, siehe unten |
| Zweiter Start, manuell | Ein WaveLab-Prozess |
| Zehn Verbindungen ohne Starterlaubnis, WaveLab geöffnet | 10 von 10 `start_forbidden`, ein WaveLab-Prozess |
| Erste Verbindung mit Starterlaubnis | Um 04:45:24 zwei WaveLab-Prozesse, spätestens um 04:45:28 wieder einer. Auftrag angenommen, danach `reconciliation_required`, Sitzung gesperrt. Versuch abgebrochen. |

**Nicht ausgeführt:** Neun weitere Verbindungen mit Starterlaubnis, Aufruf aus Claude Code, zweite Bridge, reguläres Beenden nach dem zweiten Start, Vergleich nach dem zweiten Start. `ready` wurde nur mit dem Testwerkzeug erreicht, nicht über die Bridge.

**Belegt:** Der Rückruf konnte bei einem COM-Start eine Prozessnummer oberhalb 65535 nachweisen.

**Nebenwirkung:** Nach dem ersten Start waren Daten zum Projektstand, zu schwebenden Fenstern, zu allgemeinen Einstellungen und zur zuletzt benutzten Fensteranordnung verändert. Die Liste der zuletzt geöffneten Dateien war leer. Möglicherweise speicherte WaveLab beim Beenden den leeren Zustand. Ob die Änderungen beim Start oder beim Beenden entstanden, wurde nicht getrennt gemessen.

**Unbekannt:** Nummer, Startzeit, Startschalter und Endgrund des zusätzlichen Prozesses. Das Windows-Ereignisprotokoll enthielt dazu keinen Eintrag. Der genaue Fehlercode der Aktivierung wurde nicht festgehalten.
