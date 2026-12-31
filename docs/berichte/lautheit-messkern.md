# L1 – Lautheit nach BS.1770 für Mono und Stereo

Issue 37 · Eigenbau in C# · Messung auf einem übergebenen RIFF/WAVE-Datenstrom, ohne WaveLab. Alle Prüfsignale sind selbst erzeugt. Die Tests vergleichen ungerundete Werte; die Zahlen unten sind nur für den Bericht gerundet.

## Referenzfälle

| Prüfung | Soll | Ist / grösste absolute Abweichung |
|---|---|---|
| Tech 3341 Fall 1 | -23 LUFS | -22,99628 bis -22,99270 LUFS; max. 0,00730 |
| Tech 3341 Fall 2 | -33 LUFS | -32,99330 bis -32,99329 LUFS; max. 0,00671 |
| Tech 3341 Fall 3 | -23 LUFS | -23,01685 bis -23,01328 LUFS; max. 0,01685 |
| Tech 3341 Fall 4 | -23 LUFS | -23,01387 LUFS; max. 0,01387 |
| Tech 3341 Fall 5 | -23 LUFS | -22,97866 LUFS; max. 0,02134 |
| Tech 3341 Fall 9 | -23 LUFS | -22,98628 bis -22,98627 LUFS; max. 0,01373 |
| Tech 3341 Fall 10 (je 20 Segmente pro Rate) | -23 LUFS | innerhalb -23,00666 bis -22,99334 LUFS; max. 0,00666 |
| Tech 3341 Fall 12 | -23 LUFS | -22,96044 bis -22,96044 LUFS; max. 0,03956 |
| Tech 3341 Fall 13 (je 20 Segmente pro Rate) | -23 LUFS | innerhalb -23,00699 bis -22,99301 LUFS; max. 0,00699 |
| Tech 3341 Fall 15 | -6 dBTP | -6,02060 dBTP; max. 0,02060 |
| Tech 3341 Fall 16 | -6 dBTP | -6,01995 dBTP; max. 0,01995 |
| Tech 3341 Fall 17 | -6 dBTP | -6,01957 dBTP; max. 0,01957 |
| Tech 3341 Fall 18 | -6 dBTP | -6,01939 dBTP; max. 0,01939 |
| Tech 3341 Fall 19 | 3 dBTP | 2,98503 dBTP; max. 0,01497 |
| Tech 3341 Fall 20 | 0 dBTP | -0,07412 dBTP; max. 0,07412 |
| Tech 3341 Fall 21 | 0 dBTP | -0,07139 dBTP; max. 0,07139 |
| Tech 3341 Fall 22 | 0 dBTP | -0,06542 dBTP; max. 0,06542 |
| Tech 3341 Fall 23 | 0 dBTP | -0,06814 dBTP; max. 0,06814 |
| Tech 3342 Fall 1 | 10 LU | 10,00000 bis 10,00000 LU; max. 0,00000 |
| Tech 3342 Fall 2 | 5 LU | 5,00000 LU; max. 0,00000 |
| Tech 3342 Fall 3 | 20 LU | 20,00000 LU; max. 0,00000 |
| Tech 3342 Fall 4 | 15 LU | 15,00000 LU; max. 0,00000 |
| K-Filter, 20 Hz–10 kHz | 0 dB | Abweichungsbetrag ≤ 0,01569 dB; max. 0,01569 |
| Sinus bis 20 kHz, sechs Raten / vier Phasen | -6,021 dBTP | -6,02506 bis -6,01682 dBTP; max. 0,00446 |

Nicht geprüft: Tech 3341 Fall 6 (Mehrkanal), 7/8 und Tech 3342 Fall 5/6 (Originalprogramm), Tech 3341 Fall 11/14 (laufendes statt dateibasiertes Messgerät).

Die WAV-Tests prüfen die zugelassenen PCM-/Float-Formate und Abtastraten, typisierte Ablehnungen, 1.024/1.025 Chunks, 100.000 Kopfmutationen und Abbruch zwischen Lesezugriffen. Die fünf Ausgabegrössen werden auf Gleichheit bei 1, 479, 480, 481 und 65.536 Frames pro Lesestück geprüft. Die gesonderten Gegenproben (−8 LU, ohne absolutes Gate, Raster 100 ms, ohne Überabtastung) schlugen jeweils an der zugehörigen Testassertion fehl; keine Mutation wurde übernommen.

`SampleEncoding` in `WaveFormat.cs` deklariert nur Enum-Werte und hat keine ausführbaren Zeilen. `LoudnessResult.cs` enthält ausführbare Zeilen, aber keine messbaren Bedingungen. `LoudnessBenchmarks.Run` ist ein opt-in Testhelfer, kein Produktcode.

## Vergleich ausserhalb der CI

Zwei synthetische Stereosignale, Startwerte 37 und 137, 42 s, Sinusbank mit langsamer Hüllkurve und spektralem Abstand zur Grenze von 12 kHz. Beide bei 44,1 und 48 kHz. Aufruf: `ffmpeg -hide_banner -nostats -i <signal.wav> -af 'ebur128=peak=true:framelog=verbose' -f null -`. Das Programm ist ausschliesslich Vergleichswerkzeug im Wegwerfcontainer.

ffmpeg 6.1.1-3ubuntu5, Ubuntu amd64, Build mit `--enable-gpl`, GPL-2.0-or-later. Je Zelle: Soll (ffmpeg) / Ist (L1).

| Rate / Startwert | Integriert (LUFS) | LRA (LU) | True Peak (dBTP) |
|---|---:|---:|---:|
| 44100 / 37 | -26,5 / -26,47317 | 15,6 / 15,14492 | -14,1 / -14,08693 |
| 44100 / 137 | -25,7 / -25,71667 | 17,4 / 17,42627 | -9,9 / -9,84895 |
| 48000 / 37 | -26,5 / -26,47366 | 15,6 / 15,14492 | -14,1 / -14,09194 |
| 48000 / 137 | -25,7 / -25,71716 | 17,4 / 17,42628 | -9,9 / -9,85018 |

Grösste absolute Abweichungen zu den angezeigten ffmpeg-Werten: 0,02683 LU, 0,45508 LU, 0,05105 dB. Auch mit ±0,05 für die ffmpeg-Anzeigerundung bleiben die ungerundeten L1-Ergebnisse innerhalb von ±0,1 LU / ±1 LU / ±0,3 dB.

## 60 Minuten ausserhalb der CI

48 kHz, Stereo, PCM24, 1.036.800.044 Bytes. Linux-Container auf der QNAP (Intel Xeon W-1250), 2 CPUs, 5 GB. Die Timer-Messung umfasst den gesamten Messaufruf, nicht die Erzeugung der Eingabedatei.

Soll: höchstens 30 s und höchstens 64 MB zusätzlich. Ist: **19,640 s**; RSS vor Beginn **32374784 Bytes**, RSS-Spitze **39059456 Bytes**, Zuwachs **6684672 Bytes** (6,68 MB).

Der Prüfstand startet nur explizit: Ein externes .NET-10-Konsolenprojekt referenziert `src/Bridge/Bridge.csproj`, bindet `LoudnessBenchmarks.cs`, `WaveFixture.cs` und `TestSignals.cs` als `Compile` ein und ruft `LoudnessBenchmarks.Run(Console.Out)` per `dotnet run -c Release` auf. Die Routine ist kein xUnit-Test und wird in der normalen CI nicht ausgeführt.
