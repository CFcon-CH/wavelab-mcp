# S2b: Nachweise für Besitz, Journal, Einrichtung und Wiederanlaufsperre

Entwurfsnotiz zu Issue 7, Fassung 6 vom 31.12.2026. Grundlage sind Konzept 1.2 (ADR 02 und ADR 06), Issue 7 und die Schnittstellen aus S0b auf `main` (`69c8de6`). Neu gegenüber Fassung 5 sind die Grenzen der Lesefreigabe und der Weg zu den Systemaufrufen (Abschnitt 7).

**Zuständigkeit:** Die offenen technischen Punkte klären Schreiber und Prüfer gemeinsam. Das ist keine eigene Zustimmung des Auftraggebers zum Umgang mit der Sperre.

**Entscheid des Auftraggebers vom 31.12.2026:** Die Bridge-App darf WaveLab im normalen Windows-Konto nach einmaliger Bestätigung auslesen, „nur zum Lesen“. Angenommen sind dafür zwei Restrisiken: WaveLab kann beim Start die letzte Montage öffnen oder Einstellungen ändern, und eine zurückgespielte Sicherung kann eine Sperre unbemerkt entfernen. Der Entscheid gilt für sein normales Windows-Konto und das Lesen in S3 bis S7, nicht für macOS. Tests mit WaveLab sind damit nicht freigegeben.

**Zielversion:** Gemeint ist die Hauptversion, hier `13`. Sie entspricht den COM-Namen `WaveLab13.*`. Ein Update innerhalb von WaveLab 13 behält Besitzname, Journal und Sperre. Eine spätere Hauptversion bekäme ein eigenes Journal. Das ist kein Weg an einer Sperre vorbei: Ohne belegte Unabhängigkeit bleibt auch sie gesperrt.

**Nachweisstand:** Diese Notiz beschreibt den Entwurf. Was geprüft ist, steht im PR und in seinen CI-Läufen. Abschnitt 8 trennt, was ein Hersteller zusagt, was eine Annahme des Entwurfs ist und was erst ein Test belegen kann. Zahlen in eckigen Klammern verweisen auf Abschnitt 10.

## 1. Ergebnis

| Punkt | Festlegung |
|---|---|
| Erstinstallation | **Für ein bereits bestehendes Benutzerkonto gibt es kein lokales Verfahren, das den Anspruch erfüllt.** Für Änderungen bleibt es deshalb bei der Sperre. |
| Lesefreigabe | Eine einmalige Bestätigung kann höchstens reines Lesen erlauben. Sie ist kein Nachweis und wird nie zu einer Schreibfreigabe. S2b baut die Logik ohne Oberfläche. Solange die Prüfung der Umgebung und der Dialog fehlen (B2), kann das Produkt sie nicht erteilen. |
| Sperre bei verzeichnetem Prozess | Eine bekannte Prozesskennung belegt nur, welcher Prozess es war. Das Ende aller möglichen Aktivierungen ist ein eigener Beleg. Ihn gibt es im Produkt frühestens ab S3. Bis dahin lautet die Antwort immer „nicht belegt“. **Nach unklarem Ausgang führt nur dieser verzeichnete Nachweis zum Abgleich ab S9.** Auch er gibt nie die Sitzung frei. |
| Besitz | Je Benutzer, Anmeldesitzung und Zielversion, wie ADR 02 es verlangt. Windows: Es zählt, wer den benannten Mutex anlegt. macOS: exklusive Sperre mit `flock` auf einer Datei je Anmeldesitzung. |
| Journal | Was sperrt, wird an eine Datei angehängt und sofort gesichert. Ergebnisse und Freigaben werden als fertige Datei durch Umbenennen sichtbar. Meldet das Umbenennen einen Fehler, liest die Bridge zuerst nach, was gilt, und antwortet erst dann. |
| Einrichtung | Je Benutzer und Zielversion läuft höchstens eine, auch über Anmeldesitzungen hinweg. Eine unvollständige Einrichtung wird weder fortgesetzt noch überschrieben. |
| Zurückgespielte Sicherung | Kann eine Sperre unbemerkt entfernen. Für reines Lesen ist das angenommen. **Für Änderungen bleibt es eine offene Entscheidung** (Abschnitt 6). |
| Pakete | keine |
| Schnittstellen aus S0b | reichen für S2b aus. Für S3 ist eine Ergänzung absehbar (Abschnitt 5). |

## 2. Erstinstallation

### Warum lokale Spuren nicht genügen

Eine Spur früherer Nutzung kann beweisen, dass die Bridge schon lief. Ihr Fehlen beweist nicht das Gegenteil, solange sie jemand löschen konnte. Wer Journal und Einrichtungsnachweis löscht, hinterlässt für die Einrichtung denselben Zustand wie vor der ersten Nutzung. Eine Prüfung, die nur diesen Zustand liest, kann beide Fälle nicht unterscheiden.

| Verfahren | Ergebnis | Grund |
|---|---|---|
| Journal und Einrichtungsnachweis fehlen | ungeeignet | Fehlen ist kein Beleg. |
| Bestätigung des Benutzers | als Nachweis ungeeignet | Sie belegt nichts. Sie kann höchstens die Lesefreigabe auslösen. |
| Weitere Marker, Installationsprotokoll, Ereignisprotokoll, Zeitstempel | ungeeignet | Auch hier wäre nur das Fehlen einer Spur auswertbar. |
| Marker, den nur ein Administrator löschen kann | ungeeignet | erschwert das Löschen, macht aus dem Fehlen aber keinen Beleg |
| **Neues Benutzerkonto, bei dessen Entstehung die Einrichtung dabei ist** | Kandidat, außerhalb von S2b | Belegt wird ein beobachtetes Ereignis: Vor diesem Moment gab es das Konto nicht. |
| **Vollständiges Register außerhalb des Rechners** | Kandidat, außerhalb von S2b | Belegt wird eine einmalige, erfolgreiche Reservierung. |

### Weg A: neues Benutzerkonto

1. Eine Einrichtung mit Administratorrechten legt ein neues, zunächst deaktiviertes Konto an. Nur die Erfolgsmeldung des Systems zählt. Besteht das Konto schon, meldet `NetUserAdd` „The user account already exists“ [1], und die Einrichtung bricht ab.
2. Sie liest die Kennung (SID) des neuen Kontos. Microsoft sagt zu: „Security authorities never issue the same SID twice, and they never reuse SIDs for deleted accounts.“ [2]
3. Sie legt das Profil an. Auch `CreateProfile` verlangt Administratorrechte und meldet ein vorhandenes Profil als Fehler [3].
4. Sie schreibt Einrichtungsnachweis und Journal für genau diese SID und aktiviert das Konto erst danach.

Bricht der Ablauf vorher ab, wird das Konto nicht nachträglich verwendet.

**Grenzen:** Die beobachtete Neuanlage belegt nur, dass dieses Konto neu ist. Sie belegt nicht, dass seine Prozesse und Daten von einem ungeklärten Vorgänger in einem anderen Konto unabhängig sind. Sie hebt keine fremde Sperre auf, gibt nie ein bestehendes Konto frei und löst das Problem der zurückgespielten Sicherung nicht. Für macOS fehlt ein entsprechender Herstellerbeleg. Der Ablauf ist nicht erprobt.

**In S2b wird kein Konto angelegt.** Weg A wäre ein eigener Auftrag mit eigener Freigabe.

### Weg B: Register außerhalb des Rechners

Jede Einrichtung reserviert genau einmal die Kombination aus Rechner, Konto und Zielversion. Als Beleg zählt nur die Antwort „neu reserviert“. Das trägt nur, wenn keine Einrichtung am Register vorbeikommt und kein Eintrag verloren geht. Dafür wären ein Dienst, eine Netzverbindung, eine stabile Rechnerkennung und eine Regelung zum Datenschutz nötig. Nichts davon ist vorgesehen.

### Was S2b umsetzt

- Die Einrichtung nimmt den Beleg über eine Schnittstelle in `src/Session/Setup/` entgegen. **Im Produkt gibt es dafür keine Implementierung.** Ohne Beleg legt sie weder Nachweis noch Journal an und meldet `installation_unproven`.
- Den Fall „Erstinstallation positiv belegt“ prüft nur eine Attrappe im Test. Das ist kein qualifizierter Nachweis und wird so ausgewiesen.
- Erneute Einrichtung, Update und Reparatur benutzen denselben Ablauf.

### Lesefreigabe

**Speicherung:** Der Eintrag `setup` trägt ein Pflichtfeld `basis` mit genau zwei Werten: `proven` (Erstinstallation positiv belegt) oder `read_only` (nur bestätigt). Er steht gleich in Nachweis und Journal und ist Teil der Hashkette. Kein anderer Eintrag kann ihn ändern. **Einen Weg von `read_only` zu `proven` gibt es nicht**, auch nicht durch erneute Einrichtung, Update oder Reparatur.

**Wirkung:** `RecordIntent` nimmt bei `read_only` nur Aufträge der Klassen `None` und `HelperDocument` an. `Montage` und `File` werden abgewiesen, bevor etwas geschrieben wird, mit `installation_unproven` und null Aufrufen. Die Sperre nach unklarem Ausgang gilt unverändert, auch für den ersten Start. Dass eine Fähigkeit wirklich nur ein fest eingebautes, geprüftes Leseskript ausführt, kann das Journal nicht erkennen. Das sichern die Slices, die Fähigkeiten eintragen.

**Ablauf:** wie unten, mit drei Schritten anstelle von Schritt 4:

1. Prüfen, dass keine andere Bridge und kein WaveLab läuft, über alle Sitzungen und Versionen hinweg. „Nicht feststellbar“ zählt wie „läuft“.
2. Die Bestätigung einholen. Die Einrichtungssperre bleibt dabei gehalten.
3. Den Leerzustand und die Umgebung **erneut** prüfen. Bei jeder Abweichung endet die Einrichtung ohne Änderung.

**Was S2b dafür liefert:** diese Reihenfolge, die Speicherung, die Abweisung und zwei Schnittstellen in `src/Session/Setup/`, eine für die Umgebungsprüfung und eine für die Bestätigung. **Beide haben im Produkt noch keine Implementierung.** Umgebungsprüfung und Dialog kommen mit B2. Kein MCP-Werkzeug führt zu dieser Einrichtung.

**Grenzen:**

- Die Prüfung ist eine Momentaufnahme. Verspätete Aktivierungen muss S3 beim ersten Start ausschließen.
- **Hat jemand Nachweis und Journal zusammen gelöscht, sieht die Einrichtung einen Leerzustand (R1).** Eine alte Sperre ist dann nicht mehr erkennbar, und eine Bestätigung könnte Lesen erlauben. Das ist eine andere Grenze als die angenommene zurückgespielte Sicherung (R2). **Bevor B2 die Lesefreigabe im Produkt einschaltet, muss der Auftraggeber sie eigens entscheiden, oder sie wird abgesichert.** Solange auch nur eine Datei übrig ist, bleibt gesperrt.
- `HelperDocument` ist hier eine Wirkungsklasse, keine Leseberechtigung. Zulässig ist sie nur für ein fest eingebautes, geprüftes Leseskript mit eigenem Hilfsdokument, das Montage, Dateien und Einstellungen nicht ändert.
- `installation_unproven` weist hier nur den einzelnen Auftrag ab und sperrt die Sitzung nicht. Spätere Slices dürfen den Code deshalb nicht unverändert als Sperre der Sitzung an den Client geben.

**Pflichtfälle:** Bestätigung im Leerzustand, dann Lesen erlaubt und Ändern abgewiesen, auch nach Neustart. Bestätigung verweigert. Umgebung vor oder nach der Bestätigung belegt oder nicht feststellbar. Rest oder Lesefehler im Ordner, auch wenn er erst während der Bestätigung entsteht. Nur eine der beiden Dateien vorhanden. Nachweis und Journal mit verschiedener `basis`. Zweite Einrichtung mit positivem Beleg nach einer Lesefreigabe: keine Änderung.

### Ablauf der Einrichtung

Nachweis und Journal gelten je Benutzer und Zielversion, der Besitz dagegen je Anmeldesitzung. Der Besitz allein verhindert also nicht, dass zwei Sitzungen gleichzeitig einrichten. Dafür gibt es eine **eigene Einrichtungssperre**. Der Besitzschlüssel aus ADR 02 bleibt unverändert.

1. Besitz der eigenen Sitzung erwerben.
2. **Vor der ersten Prüfung** die Einrichtungssperre `setup.lock` erwerben (Ablage in Abschnitt 4). Alle Sitzungen des Benutzers verwenden dieselbe Datei. Windows: Öffnen mit `FileShare.None`. Microsoft: „Prevents subsequent open operations on a file or device if they request delete, read, or write access.“ [28] macOS: `flock` wie beim Besitz (Abschnitt 3). Gelingt das nicht sofort, endet die Einrichtung ohne Änderung mit „nicht erworben“. Sie wartet nicht.
3. Unter dieser Sperre prüfen, dass beide Ordner leer sind. Erlaubt sind nur `setup.lock` und unter macOS der Ordner `ownership`. **Jeder andere Fund und jeder Lesefehler beendet die Einrichtung ohne Änderung.**
4. Erst jetzt den Beleg der Erstinstallation einholen. Er gilt nur für diesen Lauf.
5. Eine zufällige Installationskennung erzeugen und zwei Vorbereitungsdateien anlegen: `setup-<Kennung>.tmp` neben dem künftigen Nachweis und neben dem künftigen Journal. Beide werden mit `FileMode.CreateNew` und `FileShare.None` angelegt, also nie über eine vorhandene Datei. Beide tragen dieselbe Kennung und werden vollständig geschrieben und gesichert.
6. Den Ordner `published` anlegen.
7. Zuerst den Nachweis, dann das Journal umbenennen, ohne etwas zu ersetzen (Verfahren in Abschnitt 4). Nach einem Fehler beim Nachweis wird das Journal nicht mehr umbenannt.
8. Die Einrichtungssperre erst danach freigeben.

**Grenzfälle:**

- **Zweite Sitzung während der Einrichtung:** Ihre Einrichtung scheitert in Schritt 2, bevor sie etwas prüft oder schreibt.
- **Zweite Sitzung danach:** Ihre Einrichtung findet die Dateien in Schritt 3 und ändert nichts.
- **Bridge während der Einrichtung:** Sie legt nie etwas an und bleibt ohne vollständiges, passendes Paar gesperrt. Den fertigen Stand liest sie erst nach ihrem Neustart.
- **Unvollständige Einrichtung:** Reste werden nicht gelöscht, fortgesetzt oder überschrieben. Jede weitere Einrichtung endet an Schritt 3. Das sperrt dauerhaft, auch wenn nur eine Vorbereitungsdatei übrig ist.
- **Absturz:** Das System gibt die Sperre mit dem letzten Handle frei. Die leere `setup.lock` bleibt liegen und wird nie gelöscht oder ersetzt. Sie belegt weder eine Erstinstallation noch eine frühere Nutzung.

## 3. Besitz

### Windows

- **Name:** `Local\CFcon.WaveLabMcp.<SID>.<Zielversion>`. Mit `Local\` liegt er im Namensraum der Anmeldesitzung [5]. Die SID trennt verschiedene Benutzer in derselben Sitzung.
- **Erwerb:** `new Mutex(initiallyOwned: false, name, out bool createdNew)`. Nur `createdNew = true` ist Besitz. Microsoft: „The first process actually creates the mutex, and subsequent processes with sufficient access rights simply open a handle to the existing mutex.“ [6]
- **Abgewiesen:** Auch der Verlierer hält zunächst ein Handle. Er schließt es sofort, noch vor der Meldung `session_in_use`. Jede Ausnahme gilt ebenfalls als nicht erworben.
- **Keine Vererbung:** Dieser Konstruktor übergibt keine Sicherheitsattribute [7]. Microsoft: „If this parameter is NULL, the handle cannot be inherited by child processes.“ [6]
- **Ende:** „The mutex object is destroyed when its last handle has been closed.“ [6] Das System schließt die Handles eines beendeten Prozesses. Hält ein anderer Prozess noch eines, bleibt der Name belegt. Ein Neustart der Bridge wird dann abgewiesen. Das verlängert den Besitz höchstens, es verdoppelt ihn nie.
- **Kein `WaitOne`:** Ein so erworbener Mutex gehört einem Thread und gilt nach dessen Ende als aufgegeben, obwohl die Bridge noch läuft [8].

### macOS

- **Anmeldesitzung:** `SessionGetInfo(callerSecuritySession, …)` liefert die Kennung der Sitzung. Apple: „Each process is in exactly one session, and session membership inherits across fork/exec.“ und „Typically, each successful login (whether graphical or through ssh & friends) creates a separate session.“ [9] Meldet der Aufruf einen Fehler oder die Kennung 0, gilt der Besitz als nicht erworben.
- **Datei:** `ownership/<Sitzungskennung>.lock` im Ordner aus Abschnitt 4, Rechte `0600`. Benutzer und Zielversion stecken im Pfad, die Sitzung im Dateinamen. Der Schlüssel ist damit derselbe wie unter Windows.
- **Erwerb:** Die Bridge öffnet die Datei mit `FileMode.OpenOrCreate` und `FileShare.None` und ruft auf demselben Deskriptor selbst `flock(fd, LOCK_EX | LOCK_NB)` auf. Nur der Erfolg dieses Aufrufs ist Besitz. Ist die Datei gesperrt, kommt sofort `EWOULDBLOCK` [10]. Jeder andere Fehler gilt ebenfalls als nicht erworben. In allen Fällen ohne Besitz wird der Deskriptor sofort geschlossen.
- **Absturz:** „on the last close of a file holding an advisory lock the lock is released“ und „When a process exits, all associated file descriptors are freed“ [11]. Es gibt keine Ablauffrist. Die Datei bleibt liegen und bedeutet ohne Sperre nichts. Deshalb schadet es nicht, wenn eine Sitzungskennung nach einem Neustart erneut vorkommt.
- **Kindprozesse:** Eine Kopie des Deskriptors hält dieselbe Sperre [10]. .NET öffnet mit `O_CLOEXEC` [12]. Ein Test startet ein Kind, das die Bridge überlebt.

| Alternative | Warum nicht |
|---|---|
| `FileStream` mit `FileShare.None` allein | .NET meldet nur `EWOULDBLOCK` und übergeht jeden anderen Fehler der Sperre. `DOTNET_SYSTEM_IO_DISABLEFILELOCKING` schaltet sie ganz ab [12]. |
| Benannter Mutex von .NET | Auf Unix hat laut Microsoft jede Shell eine eigene Sitzung [13]. Das ist nicht die Anmeldesitzung. |
| `fcntl`-Dateisperren | Schließt der Prozess irgendeinen Deskriptor der Datei, gehen seine Sperren verloren. Apple empfiehlt stattdessen `flock` [14]. |
| Datei mit Prozesskennung | bleibt nach einem Absturz liegen und verlangt eine Vermutung über den alten Prozess |

### Stabiler Pfad und Vertrauensgrenze

`flock` schützt die geöffnete Datei, nicht ihren Namen. Deshalb gilt:

- Die Bridge löscht, ersetzt oder verschiebt Sperrdateien nie, auch nicht beim Beenden. Einrichtung, Update und Reparatur ebenso.
- Der Ordner gehört dem Benutzer und hat die Rechte `0700`. Ist er ein symbolischer Link oder hat er andere Rechte, gilt der Besitz als nicht erworben. Unterstützt wird nur ein lokales APFS-Laufwerk.
- Ersetzen kann die Datei damit nur ein Programm mit denselben Benutzerrechten oder ein Administrator. Das liegt außerhalb der Vertrauensgrenze aus Konzept §4.
- **Nach einer solchen Ersetzung ist eindeutiger Besitz nicht mehr belegt.** Weder das Journal noch der Port ersetzen diesen Beleg. Die Bridge erkennt den Fall nicht zuverlässig und behauptet es auch nicht (R5).

### Zweite Anmeldesitzung desselben Benutzers

Das Journal gibt es je Benutzer nur einmal, den Besitz je Sitzung. Die Bridge in der zweiten Sitzung erwirbt also ihren eigenen Besitz. Danach sind zwei Befunde möglich, die nichts übereinander aussagen:

| Befund | Bedeutung | Zuständig |
|---|---|---|
| Die erste Bridge hält das Journal exklusiv geöffnet. | Arbeit gesperrt mit `journal_unwritable`, bis die zweite Bridge selbst neu startet. Über den Port sagt das nichts. | S2b |
| Der Port ist nachgewiesen belegt. | `port_in_use`. Der Code setzt voraus, dass das System „Adresse bereits belegt“ meldet. Jeder andere Fehler beim Binden ist kein Beleg dafür und wird getrennt gemeldet. | nicht S2b |

Beide Befunde können auch einzeln auftreten, etwa wenn die erste Bridge vor dem Binden hängt. In keiner Lage arbeiten zwei Bridges mit demselben Journal, und keine übernimmt etwas von der anderen. **Port und Startablauf baut S2b nicht ein.**

### Reihenfolge

Der Vertrag für den späteren Startablauf lautet: Besitz, Journalprüfung, Port. S2b sichert davon den ersten Teil: Ohne Besitz wird das Journal nicht geöffnet. Der Besitz endet nur mit `Dispose` oder dem Prozess.

## 4. Journal

### Grundsatz

**Was sperrt, wird angehängt. Ergebnisse und Freigaben werden als fertige Datei sichtbar. Gemeldet wird nur, was im Journal nachweislich gilt.**

- Die Absicht muss vor dem ersten Aufruf dauerhaft feststehen. Dafür genügt es, eine bereits geöffnete Datei zu sichern. Kein neuer Verzeichniseintrag ist nötig.
- Eine Veröffentlichung darf nie halb sichtbar sein. Geht sie verloren, gilt der vorige Stand, und der ist vor jeder Veröffentlichung gesperrt.
- Meldet eine Veröffentlichung einen Fehler, kann ihre Datei trotzdem vorhanden sein. Deshalb liest die Bridge vor jeder Antwort nach. Lässt sich der Stand nicht feststellen, nennt sie keinen Ausgang.

### Ablage und Rechte

| | Windows | macOS |
|---|---|---|
| Ordner `<J>` | `%LOCALAPPDATA%\CFcon\WaveLabMcp\<Zielversion>\` | `~/Library/Application Support/CFcon/WaveLabMcp/<Zielversion>/` |
| Sperrende Einträge | `<J>journal.jsonl` | `<J>journal.jsonl` |
| Veröffentlichungen | `<J>published\p-<Nummer, 20 Stellen>.json` | `<J>published/p-<Nummer, 20 Stellen>.json` |
| Einrichtungsnachweis | `%LOCALAPPDATA%\CFcon\WaveLabMcpSetup\<Zielversion>\installation.json` | `~/Library/Application Support/CFcon/WaveLabMcpSetup/<Zielversion>/installation.json` |
| Einrichtungssperre | `setup.lock` neben dem Einrichtungsnachweis | `setup.lock` neben dem Einrichtungsnachweis |
| Rechte | vom Benutzerprofil geerbt, S2b ändert keine Zugriffslisten | Ordner `0700`, Dateien `0600`, beim Anlegen gesetzt |
| Laufwerk | lokal, NTFS, sonst `journal_unwritable` | lokal, APFS, sonst `journal_unwritable` |

- `%LOCALAPPDATA%` statt `%APPDATA%`, weil das Journal zu genau einem Rechner gehört.
- Die Bridge hält `journal.jsonl` vom Start bis zum Ende exklusiv offen, unter macOS mit derselben Sperre wie beim Besitz. Nur sie liest und schreibt, auch die Veröffentlichungen und `publish.tmp`. Adapter und App erhalten den Stand über die Bridge.
- Windows hindert Prozesse mit niedriger Integritätsstufe standardmäßig am Schreiben [15], nicht am Lesen. Das Journal enthält deshalb keine Geheimnisse.

### Format

Beide Dateiarten enthalten dieselbe Art Zeile. In `journal.jsonl` stehen beliebig viele, in einer Veröffentlichung genau eine.

- **Zeile:** 64 Zeichen SHA-256 in Kleinbuchstaben, ein Leerzeichen (`0x20`), ein JSON-Objekt, ein Zeilenende (`0x0A`). Kein `0x0D`, keine Bytefolge-Markierung, höchstens 4.096 Bytes einschließlich Zeilenende.
- **JSON:** UTF-8, feste Reihenfolge der Felder, keine Leerzeichen. Der Leser erzeugt die Zeile aus den gelesenen Werten neu und verlangt gleiche Bytes. So gibt es genau eine Schreibweise.
- **Hash:** SHA-256 über die 32 Bytes des vorigen Hashs, gefolgt von den JSON-Bytes ohne Zeilenende. Für den ersten Eintrag sind die 32 Bytes alle null.
- **Nummer:** Jeder Eintrag trägt `v` (Formatversion 1) und `seq`. `seq` läuft über beide Dateiarten gemeinsam lückenlos ab 1. Auch die Hashkette läuft in dieser Reihenfolge über beide.

| Eintrag | Ablage | Inhalt außer `v`, `seq` und `type` |
|---|---|---|
| `setup` | angehängt, dieselbe Zeile auch als Einrichtungsnachweis | Installationskennung, Zielversion, `basis`, Generation 1 |
| `intent` | angehängt | `request_id`, `operation_id`, Generation, Wirkungsklasse, Zeitpunkt, Kennung und Startzeit **der Bridge** |
| `process` | angehängt | `request_id`, Kennung und Startzeit von WaveLab |
| `result`, `closed`, `proof`, `effect` | veröffentlicht | `request_id`, `execution_ended`, `effect_proven`, `error`, Generation der Sitzung ab diesem Eintrag |

Skripte, Audiodaten, Dokumentnamen und Markertexte haben kein Feld. Zeitstempel dienen nur der Anzeige. Es wird nichts gelöscht oder umgeschrieben. Eine Aufbewahrungsregel ist mit S8 festzulegen.

**Zwischenbefund und endgültiger Ausgang sind zwei verschiedene Dinge:**

| | Zwischenbefund (`result`) | Endgültiger Ausgang (`closed`) |
|---|---|---|
| Aussage | Das ergab die Prüfung **vor** dem Aufräumen. | Das gilt für den ganzen Auftrag einschließlich Aufräumen. |
| `execution_ended` | immer `false` | immer `true` |
| `effect_proven` | `true` oder `false` | **immer `true`** |
| `error = null` | „Prüfung bestanden, Auftrag nicht abgeschlossen“, **kein Erfolg** | „geprüft und erfolgreich“ |
| Gibt etwas frei | nie | ja |

**In den Feldern von S0b:** Das Ergebnis besteht aus `JournalEntry.Evidence.EffectProven` und `JournalEntry.Error`, der Status ist `JournalEntry.Evidence.ExecutionEnded`. Alle drei stehen in derselben veröffentlichten Zeile, die übrigen Felder im zugehörigen `intent`. `IJournal.Publish` erkennt am Wert von `ExecutionEnded`, welche der beiden Arten gemeint ist.

- `error = null` ist nur mit `effect_proven = true` erlaubt.
- Codes, deren Wirkung im Katalog von S0b als möglich oder nicht angegeben gilt, etwa `outcome_unknown` und `verification_failed`, verlangen `effect_proven = false`. **Für sie gibt es deshalb kein `closed`.**
- `closed` mit einem Fehlercode ist möglich, wenn die Wirkung belegt ist, etwa bei `payload_too_large`.
- **Ein unklarer Ausgang wird nicht abgeschlossen, sondern bleibt offen.** `ReadOpen` liefert für jeden Auftrag ohne `closed` und ohne `proof` die Werte `execution_ended = false`, `effect_proven = false` und `outcome_unknown`. Das gilt in der laufenden Bridge und nach jedem Neustart.
- Ein vorhandener Zwischenbefund bleibt lesbar, aber getrennt davon über eine eigene Lesefunktion in `src/Session/Journal/` und als „Prüfung vor dem Aufräumen“ bezeichnet. Nennt die Bridge dem Client daraus zum Beispiel `verification_failed`, widerspricht das dem Journal nicht: Auch dieser Code bedeutet mögliche Wirkung, Sperre und keine Wiederholung.
- Der fachliche Inhalt einer Antwort, etwa gelesene Marker, gehört nicht ins Journal.

### Erlaubte Übergänge

| Zustand | erlaubter nächster Eintrag | Folgezustand |
|---|---|---|
| kein Eintrag | `setup` | frei |
| frei | `intent` mit aktueller Generation, neuer `request_id` und neuer `operation_id` | offen |
| offen, mit oder ohne Zwischenbefund | `process` | unverändert |
| offen, ohne Zwischenbefund | `result` mit `execution_ended = false` | offen, mit Zwischenbefund |
| offen, mit Zwischenbefund und `effect_proven = true` | `closed`: `execution_ended = true`, Ergebnis **unverändert** | frei |
| offen, genau eine Prozesskennung verzeichnet | `proof`: **immer** `execution_ended = true`, `effect_proven = false`, `outcome_unknown`, Generation + 1 | **zum Abgleich berechtigt**, weiter gesperrt |
| zum Abgleich berechtigt | `effect`: `effect_proven = true`, Generation + 1, `error` unverändert `outcome_unknown` | frei |

**Zwei gesperrte Zustände, die nicht verwechselt werden dürfen:**

| | offen | zum Abgleich berechtigt |
|---|---|---|
| Entsteht durch | `intent`, auch nach Rückkehr, Prüfung und Aufräumen | **ausschließlich `proof`** |
| Ausführungsende | nicht belegt | mit allen Bedingungen aus Abschnitt 5 belegt |
| `execution_ended` aus `ReadOpen` | `false` | `true` |
| `OrderEvidence.AllowsReconciliation` | immer `false` | `true`, wenn der Benutzer ihn in der App anfordert und Besitz und Journal gültig sind |
| `effect` | nicht zulässig | zulässig |

- Jeder andere Übergang, eine Lücke in `seq`, ein doppelter Eintrag, ein falscher Hash, ein unbekanntes Feld, eine unvollständige Zeile und eine andere Formatversion ergeben `journal_unreadable`. Das gilt auch für `closed` mit `effect_proven = false` und für `effect` ohne vorangehendes `proof`.
- „Frei“ gibt es nur, wenn der letzte Eintrag `setup`, `closed` oder `effect` ist.
- **Von `proof` führt kein Weg direkt zu „frei“**, gleich was der Zwischenbefund sagte. Er belegt nicht, was ein abgebrochenes Aufräumen noch bewirkt hat.
- **Unklares Aufräumen oder unklare Wirkung:** Ruft jemand `Publish` mit `ExecutionEnded = true` und `EffectProven = false` auf, schreibt das Journal nichts, der Auftrag bleibt offen und die Rückgabe ist `outcome_unknown`. Eine geordnete Rückkehr der Aufrufe ersetzt den Nachweis nie.
- Hat die Bridge dem Client schon `outcome_unknown` gemeldet, etwa nach einer Frist, darf für diesen Auftrag kein `closed` mehr folgen. Ein spätes Ergebnis zählt nur im Abgleich.
- `closed` schreibt nur die Bridge-Instanz, die den Auftrag selbst ausgeführt und `result` selbst erfolgreich veröffentlicht hat. Nach einem Neustart holt es niemand nach.
- `proof` und `effect` schreibt nur der Code in `src/Session/Release/`, nicht `IJournal.Publish`. Er entscheidet anhand des Journals und nie anhand von Werten, die ein Aufrufer mitgibt. Zustandswechsel und Generation stehen in derselben Zeile.

**Schon verzeichnete `operation_id`:** Das Journal nimmt sie nie wieder als neue Absicht an, auch nicht nach einer Freigabe. Das ist eine interne Sperre und **keine Festlegung der Antwort an den Client**. `RecordIntent` gibt dafür intern `result_not_available` zurück. Dieser Code verrät nichts und erlaubt keine Wiederholung, falls ihn jemand versehentlich durchreicht. Welche Antwort der Client erhält, hängt nach Konzept §7 von Verbindung und Inhalt ab: bekannter Stand, `conflict` oder `result_not_available`. Das entscheiden spätere Slices, bevor sie `RecordIntent` aufrufen. Ausgeführt wird in keinem Fall erneut.

### Anhängen und sichern

Ein angehängter Eintrag gilt erst, wenn Schreiben **und** Sichern ohne Fehler zurückgekehrt sind. **Schlägt eines davon bei der Absicht fehl, gibt es keinen einzigen Plattformaufruf.**

| Plattform | Aufruf | Beleg und Grenze |
|---|---|---|
| Windows | `RandomAccess.Write`, dann `RandomAccess.FlushToDisk`, also `FlushFileBuffers` | Zusage: „writes all the buffered information for a specified file to the device“ [16]. Der Aufruf sichert auch Metadaten [17]. Dass dazu die neue Dateilänge gehört, ist eine Annahme. |
| macOS | `RandomAccess.Write`, dann `fcntl(fd, F_FULLFSYNC)` **direkt** | `fsync` allein genügt nicht: „the drive itself may not physically write the data to the platters for quite some time“ [18]. `F_FULLFSYNC` ist auch für APFS dokumentiert [14]. |

**Warum unter macOS nicht über .NET:** `FlushToDisk` weicht in der verwendeten Laufzeit 10.0.16 bei jedem Fehler von `F_FULLFSYNC` auf `fsync` aus und verschluckt danach `ENOTSUP`, `EINVAL` und `EROFS` [19]. Der direkte Aufruf meldet jeden Fehler als `journal_unwritable`.

### Veröffentlichen

1. Die vollständige Zeile in `published/publish.tmp` schreiben. Diese Datei gilt nie als Eintrag und darf überschrieben werden, aber nur von der Bridge, die das Journal exklusiv hält.
2. Sichern wie oben, dann schließen.
3. **Veröffentlichungspunkt:** Umbenennen in `p-<Nummer>.json` im selben Ordner, ohne eine vorhandene Datei zu ersetzen. Windows: `MoveFileExW` nur mit `MOVEFILE_WRITE_THROUGH`, also ohne `MOVEFILE_REPLACE_EXISTING` und ohne `MOVEFILE_COPY_ALLOWED` [20]. macOS: `renamex_np` mit `RENAME_EXCL` [21].
4. Meldet das Umbenennen einen Fehler, nachlesen, was gilt.
5. Erst danach wechselt der Stand im Speicher, und erst danach antwortet die Bridge.

**Lesersicht:** Es gilt der alte oder der neue Stand, nie eine Mischung. Eine übrig gebliebene `publish.tmp` ist kein Schaden, denn sie trägt keinen gültigen Namen. Ein beschädigter Inhalt unter einem gültigen Namen ist dagegen ein Schaden und ergibt `journal_unreadable`.

### Nachlesen nach einem Fehler

| Befund | Bedingung |
|---|---|
| **veröffentlicht** | Das Ziel ist lesbar und Byte für Byte die erwartete Zeile, und `publish.tmp` fehlt nachweislich. |
| **nicht veröffentlicht** | Das Ziel fehlt nachweislich, und `publish.tmp` ist lesbar und unverändert. Oder der Fehler kam schon vor dem Umbenennen. |
| **nicht feststellbar** | alles andere, auch jeder Lesefehler |

„Fehlt nachweislich“ heißt unter Windows genau `ERROR_FILE_NOT_FOUND`, unter macOS genau `ENOENT`. Der Entwurf nimmt an, dass ein mit Fehler zurückgekehrter Aufruf danach nicht mehr wirkt. Nach jedem Fehler schreibt diese Bridge nichts mehr, und `FindBlock` meldet bis zum Neustart `journal_unwritable`. So kann sich der festgestellte Stand nicht mehr ändern.

### Was `IJournal.Publish` zusagt

S0b verlangt: „Publishes result and journal state together. A failure after execution means an unknown outcome.“ Daraus folgt für `closed`:

| Rückgabe | Bedeutung | Was die Bridge antwortet |
|---|---|---|
| `null` | `closed` ist nachweislich veröffentlicht. | den Ausgang aus `closed` |
| `outcome_unknown` | `closed` ist nachweislich **nicht** veröffentlicht und folgt nie mehr. | `outcome_unknown` |
| `journal_unwritable` | Der Stand ist nicht feststellbar. | **keinen Ausgang.** Sie beendet die Verbindung zum Adapter ohne Ergebnis. |

**Alle Fälle bei `closed`:**

| Umbenennen meldet | Nachlesen ergibt | `Publish` | Laufende Bridge | Nach dem Neustart |
|---|---|---|---|---|
| Erfolg | nicht nötig | `null` | frei | Ausgang aus `closed`, frei |
| Fehler | veröffentlicht | `null` | keine neue Arbeit bis zum Neustart | derselbe Ausgang, frei |
| Fehler | nicht veröffentlicht | `outcome_unknown` | gesperrt | offen, `outcome_unknown`, gesperrt |
| Fehler | nicht feststellbar | `journal_unwritable` | gesperrt, App zeigt „Ausgang nicht feststellbar“ | Das Journal entscheidet: Datei vorhanden und gültig ergibt den Ausgang aus `closed`, Datei fehlt ergibt `outcome_unknown`, Datei beschädigt ergibt `journal_unreadable`. |
| Abbruch der Bridge vor der Antwort | entfällt | keine Rückgabe | entfällt | wie vorige Zeile |

**Damit gibt es keinen Widerspruch:** Nennt die Bridge einen Ausgang, dann steht genau dieser im Journal. In den letzten beiden Zeilen nennt sie keinen. Der Adapter meldet dem Client dann von sich aus `outcome_unknown`. Nach Konzept §8 ist das nur seine Sicht, und es gilt das Journal. Die Aussage gilt für Prozessabbrüche. Zum Stromausfall siehe R7.

`journal_unwritable` darf als Rückgabe von `closed` nie an den Client gehen, denn der Text im Katalog sagt „nicht ausgeführt“. Die Bridge-Seite dieser Regel, also das Beenden der Verbindung, bauen spätere Slices. S2b legt nur die Bedeutung der Rückgabe fest und prüft sie.

**Alle anderen Veröffentlichungen:**

| Fehler bei | Meldung | Nach dem Neustart |
|---|---|---|
| `result` | immer `outcome_unknown`. Ein `closed` folgt nicht mehr. | gesperrt, `outcome_unknown`, mit oder ohne Datei. Ist sie da, ist der Zwischenbefund getrennt lesbar. |
| `proof` | „Ausführungsende belegt, aber nicht sicher gespeichert“ | Datei da: zum Abgleich berechtigt. Fehlt sie: offen. Immer gesperrt |
| `effect` | „Wirkung belegt, Freigabe aber nicht sicher gespeichert“ | Datei da: frei. Fehlt sie: weiter zum Abgleich berechtigt und gesperrt. |

`proof` und `effect` werden erst geschrieben, wenn ihr Beleg vorliegt. Ein Fehler beim Speichern macht ihn nicht falsch, deshalb darf die Datei nach dem Neustart gelten. Die Meldung nennt Beleg und Speicherfehler getrennt. Es geht dabei nur um künftige Arbeit. **Der alte Auftrag bleibt in jedem Fall `outcome_unknown`.**

**Wiederholtes Umbenennen, nur unter Windows:** Ein anderes Programm, etwa ein Virenscanner, kann die Datei kurz festhalten. Wiederholt wird dann nur dieser eine lokale Schritt, nie der Auftrag. Vor jedem weiteren Versuch müssen alle Bedingungen gelten:

- Der Fehler war genau `ERROR_SHARING_VIOLATION`.
- Das Nachlesen ergibt „nicht veröffentlicht“.
- Es gab höchstens vier Versuche, und der erste begann vor weniger als zwei Sekunden. Diese Grenze regelt nur den Beginn neuer Versuche. Wie lange ein einzelner Systemaufruf dauert, begrenzt sie nicht.

Gelingt ein weiterer Versuch, gilt das als Erfolg ohne Fehler. Alles andere beendet die Versuche sofort: vorhandenes Ziel, fehlende Rechte, jeder andere Fehler und jeder Stand, der sich nicht sicher lesen lässt. `ERROR_ACCESS_DENIED` wird nicht wiederholt, weil der Code fehlende Rechte bedeuten kann. Dass eine festgehaltene Datei als `ERROR_SHARING_VIOLATION` gemeldet wird, ist eine Annahme. Microsoft beschreibt den Code für `CreateFile` [28], nicht für `MoveFileExW`. Für die beiden Umbenennungen der Einrichtung gelten dieselben Regeln, auch beim Nachlesen, nur mit ihrer jeweiligen Vorbereitungsdatei statt `publish.tmp`. „Eingerichtet“ meldet sie nur, wenn Nachweis und Journal nachweislich veröffentlicht sind. Ist der Stand nicht feststellbar, sagt sie genau das, und die Bridge entscheidet beim nächsten Start allein anhand der beiden Dateien.

**Verworfen:**

| Alternative | Grund |
|---|---|
| Veröffentlichung anhängen (Fassung 1) | Ein Abbruch beim Schreiben ergibt einen dritten Zustand. |
| Eigener Eintrag als Bestätigung nach `closed` (Fassung 3) | Er verschiebt das Problem nur: Auch der letzte Eintrag kann einen Fehler melden und trotzdem vorhanden sein. Dann widersprechen sich Antwort und Journal wieder. |
| `closed` mit unklarer Wirkung (Fassung 3) | Der Auftrag käme ohne den Nachweis aus Abschnitt 5 in den Abgleich. |
| Bei nicht feststellbarem Stand `outcome_unknown` melden | Nach dem Neustart könnte das Journal einen Erfolg zeigen. |
| Ganze Datei ersetzen | Für `ReplaceFile` nennt Microsoft Fehlerfälle, nach denen die Datei unter ihrem Namen fehlt [23]. |
| Halbe letzte Zeile als „nicht veröffentlicht“ deuten | Das wäre die Reparatur, die das Issue ausschließt. |

### Was das Umbenennen belegt und was nicht

**Ein einzelner Systemaufruf ist kein Beleg für Unteilbarkeit.** Zwei Fälle sind zu trennen:

- **Prozessabbruch:** Der Entwurf nimmt an, dass danach der alte oder der neue Name gilt. Microsoft nennt `MoveFileExW` nicht unteilbar. Apple sagt für `RENAME_EXCL` nur zu, dass auf unterstützten Dateisystemen nichts ersetzt wird [21]. Der Beleg muss in Teil 2 auf Windows mit NTFS und auf macOS mit APFS entstehen.
- **Stromausfall:** Für die Haltbarkeit des neuen Namens gibt es keine Zusage. `MOVEFILE_WRITE_THROUGH` sagt das Sichern nur für ein Verschieben durch Kopieren und Löschen zu [20]. Das Protokoll von NTFS stellt die Konsistenz des Dateisystems wieder her [22], belegt aber nicht, dass der letzte Name überlebt. Teil 2 prüft das nicht.

**Was trotzdem gilt, aber nur unter einer Voraussetzung:** Das Journal samt Einrichtungspfaden und die gesicherte Absicht sind dauerhaft vorhanden, und verloren gehen nur Namen von Veröffentlichungen. Dann gilt der vorige, gesperrte Stand. Folgte schon ein weiterer Eintrag, entsteht eine Lücke in `seq`, und es bleibt ebenfalls gesperrt. Das ist ein bedingtes Argument für die Sicherheit und kein Nachweis der Haltbarkeit. Ist die Voraussetzung verletzt, gilt R3.

### Prüfung vor jeder Arbeit

Die erste zutreffende Zeile entscheidet:

| Befund | Code |
|---|---|
| kein Besitz | `session_in_use` |
| Einrichtungsnachweis fehlt, ist ungültig oder gilt für eine andere Zielversion, gleich ob ein Journal da ist | `installation_unproven` |
| Einrichtungsnachweis gültig, `journal.jsonl` fehlt oder ist leer | `journal_missing` |
| Journal nicht exklusiv oder nicht zum Schreiben zu öffnen, falsches Laufwerk oder ein Schreibfehler seit dem Start | `journal_unwritable` |
| Journal oder eine Veröffentlichung nicht vollständig gültig, oder der Ordner `published` fehlt | `journal_unreadable` |
| beide gültig, aber mit verschiedener Installationskennung oder `basis` | `installation_unproven` |
| letzter Auftrag offen oder zum Abgleich berechtigt | `predecessor_unresolved` |

`journal_missing` heißt also: Eine Einrichtung ist belegt, ihr Journal ist verloren. `installation_unproven` heißt: Schon die Einrichtung ist nicht belegt. Beide sperren.

- Prüfung, Vergleich der Generation und Schreiben der Absicht laufen unter derselben Sperre im Prozess wie jede Veröffentlichung. Ein Auftrag mit alter Generation wird mit `not_dispatched` abgewiesen und kann nicht vor einer Freigabe durchrutschen.
- Vor einer Absicht muss mindestens 1 MiB frei sein. Sonst folgt `journal_unwritable`, ohne dass etwas geschrieben wurde. Das senkt nur das Risiko eines halben Eintrags.
- **Es gibt keine Reparatur.** Ein halber Eintrag in `journal.jsonl` wird weder abgeschnitten noch übergangen. Die Diagnose zeigt die gültigen Einträge davor als unvollständig an. Sie werden nie zur Freigabe benutzt.

### Veröffentlichungen je Auftrag

Auch das Aufräumen kann WaveLab noch aufrufen. Deshalb wird `IJournal.Publish` zweimal benutzt:

1. **Nach der Prüfung (`result`):** Zwischenbefund lesbar, Ausführungsende nicht belegt. Die Sitzung bleibt gesperrt.
2. **Nach dem Aufräumen (`closed`):** Der endgültige Ausgang kommt dazu. Voraussetzung ist, dass alle Aufrufe dieses Auftrags geordnet zurückgekehrt sind und die Wirkung belegt ist. Den echten Beleg dafür liefert erst S3. Ist beim Aufräumen etwas Unklares passiert oder kehrt es nicht zurück, gibt es kein `closed`.

Normale Übergaben gibt es erst, wenn `closed` ohne Fehler veröffentlicht ist.

### Prozessabbruch an jeder Grenze

Die Zeilen zum Umbenennen setzen die Annahme „alter oder neuer Name“ voraus. Teil 2 muss sie am echten Zielsystem belegen.

| Abbruch | Zustand nach dem Neustart |
|---|---|
| Einrichtung: Sperre erworben, noch nichts vorbereitet | nichts vorhanden außer `setup.lock`, `installation_unproven`. Eine neue Einrichtung mit eigenem Beleg ist möglich. |
| Einrichtung: während oder nach dem Schreiben der Vorbereitungsdateien, vor dem Umbenennen des Nachweises | `installation_unproven`. Jede weitere Einrichtung endet ohne Änderung. |
| Einrichtung: zwischen Nachweis und Journal | `journal_missing`. Das Journal wird nicht nachgeholt. |
| Einrichtung: nach dem Umbenennen des Journals | vollständig eingerichtet |
| Absicht: vor dem Schreiben | keine neue Sperre, null Aufrufe |
| Absicht: während des Schreibens | null Aufrufe. Alter Stand oder, bei halber Zeile, `journal_unreadable` |
| Absicht: geschrieben, noch nicht gesichert, oder Sichern gescheitert | null Aufrufe, `predecessor_unresolved` |
| nach der Absicht, vor dem Aufruf | `predecessor_unresolved` |
| während des Aufrufs, vor der Kennung | `predecessor_unresolved`, kein Prozess verzeichnet, kein Ausweg |
| `process`: vor dem Schreiben | wie vorige Zeile |
| `process`: während des Schreibens | `predecessor_unresolved` oder, bei halber Zeile, `journal_unreadable` |
| `process`: geschrieben, vor oder nach dem Sichern oder Sichern gescheitert | gesperrt. In der laufenden Bridge folgt nach einem Fehler kein weiterer Aufruf |
| nach der Kennung, vor Ende einer weiteren Aktivierung | `predecessor_unresolved`, Ausführungsende nicht belegt |
| nach Rückkehr, vor oder nach der Prüfung | `predecessor_unresolved` |
| `result`: vor dem Umbenennen, auch mit halber oder ungesicherter `publish.tmp` | alter Stand: gesperrt, kein Zwischenbefund |
| `result`: nach dem Umbenennen | neuer Stand: offen, gesperrt, `outcome_unknown`, Zwischenbefund lesbar |
| vor, während oder nach dem Aufräumen | wie vorige Zeile |
| `closed`: vor dem Umbenennen | wie vorige Zeile |
| `closed`: nach dem Umbenennen, vor der Antwort | abgeschlossen mit dem Ausgang aus `closed`, frei |
| `closed`: Umbenennen meldet Fehler, Abbruch während des Nachlesens | Datei da: wie vorige Zeile. Fehlt sie: offen, `outcome_unknown` |
| `proof`: vor dem Umbenennen | offen, alte Generation |
| `proof`: nach dem Umbenennen | zum Abgleich berechtigt, neue Generation, gesperrt |
| `effect`: vor dem Umbenennen | zum Abgleich berechtigt, gesperrt |
| `effect`: nach dem Umbenennen | frei, neue Generation, alter Auftrag bleibt `outcome_unknown` |

Jede Zeile wird ein eigener Testfall.

### Stromausfall: Annahmen, in Teil 2 nicht belegt

| Was verloren geht | Folge nach dem Entwurf |
|---|---|
| Absicht, deren Sichern noch nicht bestätigt war | null Aufrufe. Alter Stand, `predecessor_unresolved` oder `journal_unreadable` |
| Name der letzten Veröffentlichung | voriger Stand, gesperrt |
| Name einer früheren Veröffentlichung, spätere Einträge vorhanden | Lücke in `seq`, `journal_unreadable` |
| Name von `closed`, nachdem der Client schon den Erfolg erhalten hat | offen, gesperrt, `outcome_unknown`. Das Journal ist dann vorsichtiger als die Antwort (R7). |
| Einrichtungspfad: Name oder Ordner von `journal.jsonl` | `journal_missing` |
| Einrichtungspfad: Name oder Ordner des Nachweises, oder beides | `installation_unproven` |
| **Bestätigt gesicherte Absicht** am Ende von `journal.jsonl` | **Sperre kann unbemerkt fehlen (R3).** Der Entwurf verhindert das nicht. Er setzt voraus, dass die Zusage zum Sichern gilt. |

Auch die Einrichtung sichert die Dateien vor dem Umbenennen. Ob neue Ordner und Namen einen Stromausfall überleben, ist nicht belegt. Ihr Verlust sperrt aber immer.

**Bewusste Folge:** Ein Abbruch oder ein volles Laufwerk kann dauerhaft sperren, obwohl kein Aufruf stattfand oder der Auftrag gelungen war. Betroffen sind halbe Einträge, unvollständige Einrichtungen und die Zeit zwischen Prüfung und `closed`.

## 5. Sperre nach unklarem Ausgang

### Zwei getrennte Aussagen

| Aussage | Wann bekannt | Stand in S2b |
|---|---|---|
| **Welcher Prozess war es?** | sobald die Bridge Kennung und Startzeit kennt, also möglicherweise vor weiteren Aktivierungen | `RecordProcess` schreibt sofort `process`. Mehr sagt der Eintrag nicht. |
| **Sind alle möglichen Aktivierungen dieses Auftrags abgeschlossen?** | erst, wenn die letzte zurückgekehrt ist und keine neue folgen kann | kein Feld in S0b, kein Eintrag im Format, **im Produkt nicht verfügbar** |

Meldet S3 für denselben Auftrag eine zweite, andere Kennung, wird auch sie verzeichnet. Der Abschlussnachweis ist für diesen Auftrag dann ausgeschlossen.

### Bedingungen für den Abschlussnachweis

`ProveExecutionEndedAsync` liefert nur dann `true`, wenn alle Bedingungen gleichzeitig gelten:

| Nr. | Bedingung | Wer belegt sie |
|---|---|---|
| 1 | Besitz und Journal sind gültig, und genau dieser Auftrag ist offen. | S2b |
| 2 | Genau eine Kennung von WaveLab ist verzeichnet. | S2b |
| 3 | Alle möglichen Aktivierungen dieses Auftrags sind nachweislich abgeschlossen, und keine neue kann folgen. | **frühestens S3** |
| 4 | Unter der verzeichneten Kennung von WaveLab gibt es keinen Prozess. | S2b |
| 5 | Unter der verzeichneten Kennung der ausführenden Bridge gibt es keinen Prozess. | S2b |

**So hält S2b Bedingung 3 geschlossen:** Die Prüfung fragt eine Schnittstelle in `src/Session/Release/`. Im Produkt gibt es dafür keine Implementierung, und das Ergebnis ist immer „nicht belegt“. Die Attrappe im Test kann „belegt“ liefern. Damit lassen sich die Folgen prüfen, ohne den Nachweis zu behaupten.

**Folge für S3:** Ein solcher Beleg muss einen Absturz überleben, also ins Journal. Dafür bräuchte es einen neuen Eintrag, die Formatversion 2 und eine Methode in `IJournal`. Das wäre eine Vertragsänderung über einen eigenen Vorab-PR. Eine ältere Bridge würde ein solches Journal als `journal_unreadable` sperren. Jede Klasse, die S3 mit `CoCreateInstance` erzeugt [24], zählt als eigene mögliche Aktivierung. Eine Kennung darf nie aus einer Prozessliste erraten werden.

### Abwesenheit eines Prozesses

Eine Kennung gilt „from the time the process is created until the process has been terminated“ [25]. Gibt es unter ihr keinen Prozess mehr, ist der verzeichnete beendet. Gibt es einen, lautet die Antwort immer „nicht belegt“, auch bei abweichender Startzeit. Die Startzeit wird nur angezeigt.

| | Windows | macOS |
|---|---|---|
| Abfrage | `CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)`, dann `Process32FirstW` und `Process32NextW` | `kill(pid, 0)` |
| Herstellerbeleg | „Includes all processes in the system in the snapshot.“ [26] | „A value of 0, however, will cause error checking to be performed (with no signal being sent).“ [27] |
| **Abwesend nur bei** | Die Liste endet mit `ERROR_NO_MORE_FILES` [4], enthält die eigene Kennung der Bridge, aber nicht die gesuchte. | Rückgabe -1 mit `ESRCH`: „No process or process group can be found corresponding to that specified by pid“ [27] |
| Vorhanden | Kennung steht in der Liste | Rückgabe 0 oder `EPERM` |
| Nicht feststellbar, also „nicht belegt“ | Momentaufnahme gescheitert, anderer Fehlercode, eigene Kennung fehlt | jeder andere Fehler |

- Vor jeder Abfrage muss die Kennung größer als 0 sein. Bei `kill` hätten 0 und negative Werte eine andere Bedeutung [27]. Ein solcher Wert im Journal ergibt `journal_unreadable`.
- `OpenProcess` dient nicht als Beleg. Microsoft ordnet dort der Abwesenheit keinen eindeutigen Fehlercode zu.
- Eigene Negativtests: vorhandener Prozess, wiederverwendete Kennung, abweichende Startzeit, verweigerter Zugriff, abgebrochene Liste, Liste ohne eigene Kennung, unbekannter Fehler sowie 0 und negative Kennung.
- Entsteht der unklare Ausgang in der laufenden Bridge, muss sie zuerst beendet und neu gestartet werden. Das gilt auch, wenn alle Aufrufe geordnet zurückgekehrt sind und nur die Wirkung unklar ist.

### Folge eines gelungenen Nachweises

Der Abschlussnachweis belegt nur, dass nichts mehr läuft. Er sagt nichts darüber, was der Auftrag bewirkt hat.

1. Eine einzige Veröffentlichung `proof` hält Ausführungsende, `outcome_unknown`, unklare Wirkung und neue Generation fest. Das gilt immer, auch wenn ein Zwischenbefund `effect_proven = true` vorliegt.
2. Normale Übergaben bleiben gesperrt, auch nach einem Neustart und einer neuen Generation.
3. Zulässig ist nur der Abgleich, den der Benutzer in der Bridge-App auslöst, ab S9. Vorher meldet er „nicht verfügbar“, und es gibt keinen Aufruf.
4. Frei wird die Sitzung nur durch einen getrennt qualifizierten Beleg der Wirkung über `IReconciliation`. Dann folgt `effect`. Der Zwischenbefund zählt nicht als solcher Beleg.
5. Der alte Auftrag bleibt `outcome_unknown` und wird nie wiederholt.
6. Je Journal läuft höchstens ein Abgleich. Zulassung und Eintritt sind ein Schritt. Solange er läuft, wird ein zweiter abgewiesen, und die Sitzung bleibt gesperrt.

**Es gibt keinen zweiten Weg in den Abgleich.** Die Freigabe ruft `IReconciliation` nur auf, wenn der letzte Eintrag `proof` ist. `AllowsReconciliation` erhält die Werte aus `ReadOpen`, nie vom Aufrufer. Ohne `proof` steht dort `execution_ended = false`.

**Davon getrennt ist der geordnete Abschluss** mit `result` und `closed` in derselben Bridge-Instanz. Dort gibt es keinen unklaren Ausgang, also auch kein `proof`.

**Ohne Ausweg bleiben:** kein verzeichneter Prozess, eine nicht belegte weitere Aktivierung, fehlendes, leeres oder unlesbares Journal und ein fehlender Einrichtungsnachweis.

### Pflichtfälle für Teil 2

Alle Belege für Ausführungsende und Wirkung kommen hier aus Attrappen. **Damit ist weder ein Nachweis aus S3 noch einer aus S9 erbracht.** Normale Übergaben, Abgleiche und Plattformaufrufe werden je getrennt gezählt.

| Fall | Erwartung |
|---|---|
| Kontrollfall: `intent`, `process`, `result` mit belegter Wirkung, `closed` | frei, Erfolg, gleiche Generation, auch nach Neustart |
| Dasselbe bis `result`, dann Abbruch beim Aufräumen und Neustart | gesperrt, `outcome_unknown`, Zwischenbefund getrennt lesbar, null Übergaben |
| wie zuvor, dann `proof` | neue Generation, zum Abgleich berechtigt, `outcome_unknown`, null Übergaben, auch nach weiterem Neustart |
| wie zuvor, Abgleich nicht verfügbar | null Abgleiche, null Plattformaufrufe |
| wie zuvor, Attrappe belegt die Wirkung | nach `effect` frei, alter Auftrag bleibt `outcome_unknown` |
| wie zuvor, zweite Anfrage, solange der erste Abgleich läuft | abgewiesen, genau ein Abgleich, null Übergaben. Frei erst nach dem Ende des ersten |
| **Kein Umweg:** Aufrufe geordnet zurück, `Publish` mit `ExecutionEnded = true` und `EffectProven = false`, Attrappe des Abgleichs verfügbar, Anfrage aus der App | nichts geschrieben, `outcome_unknown`, null Abgleiche, null Plattformaufrufe, null Übergaben, auch nach Neustart |
| derselbe Fall, je einzeln: keine Prozesskennung verzeichnet, zwei Kennungen verzeichnet, nur Bedingung 3 fehlt | kein `proof`, sonst wie vorige Zeile |
| Journal mit `closed` und `effect_proven = false`, mit `effect` ohne `proof` oder mit `proof` und `effect_proven = true` | `journal_unreadable`, null Abgleiche, Plattformaufrufe und Übergaben |
| `closed`: jede Zeile der Fehlertabelle in Abschnitt 4, je mit Neustart | Rückgabe und Journal nach dem Neustart wie in der Tabelle. Nach `outcome_unknown` nie ein Erfolg, nach `null` nie ein unklarer Ausgang |
| `closed` nicht feststellbar, beim Neustart Datei vorhanden, fehlend und beschädigt | `Publish` gibt `journal_unwritable` zurück, der Neustart folgt dem Journal |
| `result` meldet Fehler, Datei vorhanden und Datei fehlt | beide Male `outcome_unknown`, kein `closed` |
| `proof` und `effect` melden Fehler, Datei je vorhanden und fehlend | wie in Abschnitt 4. Die Meldung nennt den Beleg und den Speicherfehler getrennt |
| `closed` nach bereits gemeldetem `outcome_unknown` | abgewiesen, Auftrag bleibt offen |
| `closed` mit besserem Ergebnis als `result` | abgewiesen, beim Lesen `journal_unreadable` |
| Umbenennen: einmal `ERROR_SHARING_VIOLATION`, sonst unverändert | zweiter Versuch gelingt, genau eine Veröffentlichung |
| Umbenennen: `ERROR_ACCESS_DENIED`, Ziel vorhanden, `publish.tmp` verändert oder Stand nicht lesbar | kein weiterer Versuch, gesperrt, nichts überschrieben |
| Umbenennen: Konflikt hält an | höchstens fünf Versuche, danach gesperrt |
| schon verzeichnete `operation_id`, mit gleichem und mit anderem Inhalt, auch nach Freigabe | keine Absicht geschrieben, null Aufrufe |
| Zwei Einrichtungen gleichzeitig, verschiedene Sitzungen, beide mit Beleg aus der Attrappe | genau eine richtet ein, die andere ändert nichts. Nachweis und Journal tragen dieselbe Kennung |
| Zweite Einrichtung nach Ende der ersten | keine Änderung, Dateien Byte für Byte gleich |
| Abbruch der Einrichtung an jeder Grenze, danach erneute Einrichtung mit Beleg | nur bei leerem Ausgangsstand möglich, sonst keine Änderung und weiter gesperrt |
| Nachweis und Journal mit verschiedener Kennung | `installation_unproven`, null Übergaben |
| Bridge startet zwischen Nachweis und Journal | `journal_missing`, legt nichts an |

### Vorbereitet bis S3, nicht entschieden

- **Wirkungsklasse „keine“:** Das Journal speichert die Klasse. Der Abschlussnachweis belegt die Wirkung auch in dieser Klasse nicht. Schon eine Aktivierung bewirkt etwas, nämlich ein laufendes WaveLab.
- **Testkontext:** Zu zeigen wäre, dass der ungeklärte Vorgänger weder Dokumente noch Prozesse des neuen Kontos erreicht. Ein neuer Testkontext hebt nie die Sperre des alten auf.

## 6. Zurückgespielte Sicherung

**Es genügt, nur ein älteres `journal.jsonl` derselben Installation zurückzuspielen.** Beispiel: Nach Auftrag 7 ist alles frei, eine Sicherung entsteht. Auftrag 8 beginnt und endet unklar. Danach wird das Journal aus der Sicherung zurückkopiert. Der Einrichtungsnachweis passt weiterhin, die Hashkette ist gültig, alle Veröffentlichungen bis Auftrag 7 sind vorhanden. Die Sperre von Auftrag 8 fehlt, ohne dass etwas auffällt.

| Was zurückgespielt wird | erkannt? |
|---|---|
| nur `journal.jsonl`, und auf einen verlorenen Eintrag folgte noch eine Veröffentlichung | ja, Lücke in `seq`, `journal_unreadable` |
| nur `journal.jsonl`, und verloren sind nur Absicht und Kennung nach der letzten Veröffentlichung | **nein.** Das ist gerade der Fall mit unklarem Ausgang. |
| nur `published/` | gesperrt: Es entsteht eine Lücke, oder es gilt ein älterer, gesperrter Stand |
| beide zusammen, der ganze Ordner, das Profil oder der Datenträger | **nein** |

Ein in sich stimmiges älteres Gesamtbild ist lokal nicht sicher vom aktuellen zu unterscheiden. Jeder lokale Zähler würde mit zurückgespielt. Die Teilerkennung in Zeile 1 ist ein Nebeneffekt und kein Schutz.

**Folgen:**

- Für reines Lesen hat der Auftraggeber dieses Risiko am 31.12.2026 angenommen.
- **Für Änderungen ist es eine offene Entscheidung.** Entweder wird ein belastbarer externer oder gegen Zurücksetzen gesicherter Beleg verlangt, oder die Datensicherheitsgrenze wird ausdrücklich entschieden. Bis dahin bleibt gesperrt. Diese Notiz beansprucht keine Ausnahme vom NO-GO.
- Ein Hinweis in der Anleitung, diese Ordner nie zurückzuspielen, ist sinnvoll, ersetzt die Entscheidung aber nicht.
- Weg A löst das Problem nicht. Ein externer Beleg müsste jede Absicht vor dem ersten Aufruf erfassen, nicht nur die Einrichtung.

## 7. Pakete, Projektdateien und Tests

- **Kein Paket.** SHA-256, JSON, Mutex und Dateizugriff gehören zu .NET. `flock`, `fcntl`, `renamex_np`, `kill`, `SessionGetInfo`, `MoveFileExW` und die Prozessliste werden über `NativeLibrary` und typisierte Delegates aufgerufen. `DllImport` meldet der Compiler als Hinweis SYSLIB1054, und das Gate verlangt null Hinweise. `LibraryImport` bräuchte eine Änderung der Projektdatei. Das variable Argument von `fcntl` wird bei `F_FULLFSYNC` ignoriert [14], deshalb genügt eine feste Signatur mit zwei Argumenten.
- **SQLite wurde verworfen.** Es brächte ein Paket mit nativen Teilen und würde das Problem der zurückgespielten Sicherung nicht lösen.
- **Vorab-PR:** Nötig sind nur die Verweise von `Session` auf `Contracts` und von `Session.Tests` auf `TestDoubles`. Sie gehören zum gemeinsamen Vorab-PR mit den Slice-Verweisen.
- **Getrennte Prozesse im Test:** Zwei Bridges und harte Abbrüche brauchen echte Kindprozesse. Der Test startet dafür seine eigene Testdatei mit einer Rolle als Kind.
- **Plattformcode:** Windows- und macOS-Teile werden auf dem jeweiligen GitHub-Runner gemessen. Linux prüft den neutralen Teil und meldet für den Besitz „nicht unterstützt“.

## 8. Zusage, Annahme und späterer Beleg

| Punkt | Hersteller sagt zu | Annahme des Entwurfs | Beleg in Teil 2 |
|---|---|---|---|
| Besitz Windows | erster Aufruf legt an, Ende mit dem letzten Handle [6] | keine | zwei echte Prozesse, Absturz, überlebendes Kind |
| Besitz macOS | Sperre endet mit dem letzten Deskriptor [11] | keine | wie Windows |
| Sitzungskennung macOS | ein Prozess gehört zu genau einer Sitzung [9]. Die eigene Sitzung je Anmeldung ist nur mit „typically“ beschrieben. | App und Terminal derselben grafischen Anmeldung haben dieselbe Kennung | Kindprozess hat dieselbe Kennung. Zwei Sitzungen nur mit eingesetzter Kennung. Der echte Fall bleibt für GB offen. |
| Absicht dauerhaft | Schreiben bis zum Gerät [14][16] | neue Dateilänge ist unter Windows eingeschlossen | Fehler beim Sichern wird eingesetzt. Ein Stromausfall wird **nicht** geprüft. |
| Veröffentlichung bei Prozessabbruch | `RENAME_EXCL` ersetzt auf unterstützten Dateisystemen nichts [21]. Zur Unteilbarkeit von `MoveFileExW` fehlt eine Zusage. | Es gilt der alte oder der neue Name. Ein mit Fehler beendeter Aufruf wirkt später nicht mehr. | Abbruch vor, während und nach dem Umbenennen, echte Kindprozesse auf NTFS und APFS. Fehler mit und ohne Zieldatei werden eingesetzt. |
| Einrichtungssperre | Windows: weiteres Öffnen wird verhindert [28]. macOS: Sperre an der geöffneten Datei [10] | Beides wirkt über Anmeldesitzungen hinweg, weil es an der Datei hängt. | zwei echte Prozesse mit eingesetzten verschiedenen Sitzungen. Zwei echte Anmeldesitzungen bleiben für GB offen. |
| Veröffentlichung und Einrichtungspfade bei Stromausfall | NTFS stellt seine Konsistenz wieder her [22]. Zur Haltbarkeit des letzten Namens fehlt eine Zusage, auch bei macOS. | Verloren gehen höchstens Namen. Das sperrt. | **keiner** |
| Kurz festgehaltene Datei unter Windows | `ERROR_SHARING_VIOLATION` ist für `CreateFile` beschrieben [28] | `MoveFileExW` meldet denselben Code | Kindprozess hält die Datei fest |
| Zugriffsrechte | niedrige Integritätsstufe kann nicht schreiben [15] | Das geerbte Profilrecht schließt andere Benutzer aus. | Test liest Rechte unter Windows und macOS aus |
| Abwesenheit eines Prozesses | [26], [27], [4] | keine | Negativtests aus Abschnitt 5 |
| Ehrliches Laufwerk | Apple nennt Laufwerke, die das Sichern bestätigen, ohne es auszuführen [14] | Das Laufwerk sichert wirklich. | nicht prüfbar |

Offen bleiben außerdem der Ablauf von Weg A, Bedingung 3 des Abschlussnachweises (S3), der Beleg der Wirkung (S9) und die Entscheidung aus Abschnitt 6.

## 9. Restgrenzen

| Nr. | Grenze | Folge |
|---|---|---|
| R1 | Einrichtungsnachweis und Journal fehlen beide | bleibt gesperrt, auch bei einer echten Erstinstallation in einem bestehenden Konto. Eine Bestätigung könnte danach höchstens Lesen erlauben. Eine frühere Sperre wäre nicht mehr erkennbar. **Entscheidung oder Absicherung nötig vor B2.** |
| R2 | Zurückgespielte Sicherung, auch nur von `journal.jsonl` | Sperre kann unbemerkt fehlen. Für Lesen angenommen, **Entscheidung nötig vor jeder Änderung** (Abschnitt 6) |
| R3 | Das Ende von `journal.jsonl` geht genau an einer Zeilengrenze verloren, obwohl das Sichern bestätigt war | wie R2: Die Sperre kann unbemerkt fehlen. Das Argument in Abschnitt 4 setzt voraus, dass dies nicht eintritt. |
| R4 | Ein Programm mit denselben Benutzerrechten fälscht Journal oder Nachweis | nicht abgewehrt, Vertrauensgrenze in Konzept §4. Der Hash erkennt Schäden, keine Fälschung. |
| R5 | Ein solches Programm ersetzt unter macOS die Sperrdatei | eindeutiger Besitz nicht mehr belegt, nicht zuverlässig erkannt |
| R6 | Prozesse, die WaveLab selbst gestartet hat, laufen nach dessen Ende weiter | vor S3 zu klären, sonst ist Bedingung 3 nicht erfüllt |
| R7 | Stromausfall löscht den Namen von `closed`, nachdem der Client den Erfolg erhalten hat | Das Journal zeigt `outcome_unknown` und sperrt. Es ist dann vorsichtiger als die Antwort, nie umgekehrt. Ausschließen lässt sich das ohne Herstellerzusage nicht. |

## 10. Quellen

Abgerufen am 31.12.2026. Zitate sind wörtlich. Zeilenumbrüche, Trennungen und Auszeichnungen sind entfernt. Quelltext von Apple steht am Commit `f6217f8` (xnu) und `db15acb` (Security), .NET am Tag `v10.0.16`. Diese Laufzeit gehört laut Microsoft zum SDK 10.0.405 aus `global.json`.

1. Microsoft, [NetUserAdd](https://learn.microsoft.com/en-us/windows/win32/api/lmaccess/nf-lmaccess-netuseradd), `NERR_UserExists` und erforderliche Rechte
2. Microsoft, [Security identifiers](https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/manage/understand-security-identifiers)
3. Microsoft, [CreateProfile](https://learn.microsoft.com/en-us/windows/win32/api/userenv/nf-userenv-createprofile)
4. Microsoft, [Process32NextW](https://learn.microsoft.com/en-us/windows/win32/api/tlhelp32/nf-tlhelp32-process32nextw)
5. Microsoft, [Kernel object namespaces](https://learn.microsoft.com/en-us/windows/win32/termserv/kernel-object-namespaces)
6. Microsoft, [CreateMutexW](https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createmutexw)
7. .NET-Laufzeit, [Mutex.Windows.cs](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/System.Private.CoreLib/src/System/Threading/Mutex.Windows.cs), `CreateMutexCore` ohne `NamedWaitHandleOptions`
8. Microsoft, [Mutex](https://learn.microsoft.com/en-us/dotnet/api/system.threading.mutex?view=net-10.0), Abschnitt zu aufgegebenen Mutexen
9. Apple, [AuthSession.h](https://github.com/apple-oss-distributions/Security/blob/db15acbe6a7f257a859ad9a3bb86097bfe0679d9/OSX/libsecurity_authorization/lib/AuthSession.h)
10. Apple, [flock(2)](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/man/man2/flock.2)
11. Apple, [close(2)](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/man/man2/close.2)
12. .NET-Laufzeit, [SafeFileHandle.Unix.cs](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/System.Private.CoreLib/src/Microsoft/Win32/SafeHandles/SafeFileHandle.Unix.cs)
13. Microsoft, [NamedWaitHandleOptions](https://learn.microsoft.com/en-us/dotnet/api/system.threading.namedwaithandleoptions?view=net-10.0)
14. Apple, [fcntl(2)](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/man/man2/fcntl.2)
15. Microsoft, [Mandatory Integrity Control](https://learn.microsoft.com/en-us/windows/win32/secauthz/mandatory-integrity-control)
16. Microsoft, [FlushFileBuffers](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-flushfilebuffers)
17. Microsoft, [File Caching](https://learn.microsoft.com/en-us/windows/win32/fileio/file-caching)
18. Apple, [fsync(2)](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/man/man2/fsync.2)
19. .NET-Laufzeit, [pal_io.c](https://github.com/dotnet/runtime/blob/v10.0.16/src/native/libs/System.Native/pal_io.c) und [FileStreamHelpers.Unix.cs](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/System.Private.CoreLib/src/System/IO/Strategies/FileStreamHelpers.Unix.cs)
20. Microsoft, [MoveFileExW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-movefileexw)
21. Apple, [rename(2)](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/man/man2/rename.2), `renamex_np`
22. Microsoft, [NTFS overview](https://learn.microsoft.com/en-us/windows-server/storage/file-server/ntfs-overview)
23. Microsoft, [ReplaceFileW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-replacefilew), Fehler 1176 und 1177
24. Microsoft, [CoCreateInstance](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-cocreateinstance)
25. Microsoft, [Process Handles and Identifiers](https://learn.microsoft.com/en-us/windows/win32/procthread/process-handles-and-identifiers)
26. Microsoft, [CreateToolhelp32Snapshot](https://learn.microsoft.com/en-us/windows/win32/api/tlhelp32/nf-tlhelp32-createtoolhelp32snapshot)
27. Apple, [kill(2)](https://github.com/apple-oss-distributions/xnu/blob/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/man/man2/kill.2)
28. Microsoft, [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew), Abschnitt zu `dwShareMode`
