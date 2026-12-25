# Teilnehmer-Simulator

Der Simulator stellt die Windows-Schnittstellen der Zoom-Teilnehmerliste mit erfundenen Testdaten bereit. Er benötigt einen interaktiven Windows-Desktop mit .NET Framework 4.8.

## Mit der veröffentlichten Version 2.12 testen

Aus dem Stammverzeichnis des Repositorys in Windows PowerShell bauen und das Teilnehmerfenster öffnen.

```powershell
.\ParticipantSimulator\Build.ps1
.\build\ParticipantSimulator\ParticipantSimulator.exe
```

Anschließend die veröffentlichte **2.12** aus `build\v2.12.0.0\Zoom-Phone-Helper.exe` öffnen und **Zoom prüfen** wählen. Sie sollte einen Anrufer mit den Endziffern `9025` erkennen. Die EXE direkt unter `build\` kann trotz gleicher Versionsnummer einen anderen Entwicklungsstand enthalten.

2.12 sucht anhand des Prozessnamens. Der Einzelstart öffnet deshalb die identische Testkopie `Helper-2.12\Zoom.exe` im Simulatorordner. Die Titelleiste kennzeichnet das Fenster als Teilnehmer-Simulator für Helper 2.12. Die installierte Zoom-Anwendung bleibt unverändert. Beim Verschieben den Unterordner mitnehmen.

**Für Tests mit dem regulären Helper echte Meetings schließen und den Autopiloten zunächst ausschalten.** Der reguläre Helper kann gleichzeitig echte und simulierte Teilnehmerlisten sehen. Für Tests parallel zu einem Meeting den isolierten Test-Helper verwenden.

## Späte Anrufer bei langen Listen

1. **Zurücksetzen** und **Später Anrufer (5 s)** wählen. Die Liste wächst auf 100 Teilnehmer. Der erste Anrufer `9025` bleibt oben sichtbar.
2. Nach fünf Sekunden kommt `1001` an Position 101 hinzu. Die Liste bleibt oben stehen. Jetzt im Helper **Zoom prüfen** oder **Erneut prüfen** wählen.
3. Im Simulator **Zur letzten Zeile** wählen. Die Nummer mit den Endziffern `1001` ist jetzt zu sehen. Auch nach **Erneut prüfen** fehlt sie im Ergebnis von 2.12.

| Scan ohne Autopilot | Im Simulator sichtbar | Von 2.12 erkannt |
| --- | --- | --- |
| Vor dem Beitritt | `9025` | `9025` |
| Nach dem Beitritt, oben | `9025` | `9025` |
| Nach dem Scrollen, unten | `1001` | keine Nummer |

Für den Fall mit nur einem Anrufer nach **Zurücksetzen** zuerst **Anrufer entfernen** wählen. 2.12 erkennt dann vor und nach dem Scrollen keine Nummer.

Im Standardmodus meldet der Simulator alle Zeilen an Windows UI Automation. Für Telefonteilnehmer, die unterhalb des sichtbaren Bereichs hinzukommen, bleibt die Eigenschaft `IsOffscreen` beim Scrollen auf `true`. 2.12 überspringt solche Zeilen. Das bildet das beobachtete Ergebnis nach. Ob Zoom intern dieselbe Ursache hat, ist offen. Der alternative Modus `--item-container` simuliert diesen Fehler nicht.

Für einen manuellen Zeitpunkt **100 Teilnehmer** wählen, den ersten Scan abschließen und danach **Anrufer hinzufügen** wählen. **Zurücksetzen** bricht einen laufenden Countdown ab.

## Mit dem isolierten Test-Helper testen

```powershell
.\build\ParticipantSimulator\SimulatorHelper.exe
```

Der Test-Helper startet sein eigenes Teilnehmerfenster. Profil **Simulation** öffnen und **Zoom prüfen** wählen. Die Endziffern `9025` gehören zu **Testkontakt**. Mit **Umbenennen (1)** läuft der geprüfte Ablauf über Menü und Dialog. Dabei verwendet der Helper kurz Maus und Tastatur. **Zurücksetzen** stellt den Anfangszustand der Liste wieder her.

`SimulatorHelper.exe` startet seine eigene Liste mit `--isolated`. Diese Liste ignoriert der reguläre Helper. Beide Programme akzeptieren `--english` für die englische Liste und `--item-container` für einen alternativen virtualisierten Anbieter.

## Szenarien

| Bedienung im Simulator | Erwartetes Verhalten |
| --- | --- |
| **Später Anrufer (5 s)** | Füllt die laufende Liste auf mindestens 100 Personen auf und fügt nach fünf Sekunden einen neuen Anrufer an. Im Ausgangszustand passt er zu Sam Winter. |
| **100 Teilnehmer** | Ergänzt Gäste und erhält die bisherigen Teilnehmer sowie die Scrollposition. |
| **Zur letzten Zeile** | Die letzte Zeile wird sichtbar. 2.12 übersieht den spät beigetretenen Anrufer weiterhin. |
| **Doppelte Endziffern** | Ein weiterer Anrufer mit denselben vier Endziffern verhindert die automatische Zuordnung. |
| **Drei Endziffern** | Die verdeckte Nummer endet auf `007`. Das Testprofil enthält dazu Mia Sommer mit `0007`. Im Dialog steht die vollständige Testnummer. |
| **Warteraum**, dann **Einlassen** | Zusätzliche Gruppenzeilen verhindern eine verlässliche Zählung. Nach dem Einlassen darf der Helper wieder zuordnen. |
| **Falsche Anzahl** | Der Zähler meldet einen Teilnehmer zu viel. Der Helper blockiert Umbenennungen. |
| **Falsche Nummer im Dialog** | Der Dialog enthält eine abweichende Vorwahl bei gleichen Endziffern. Der Helper muss die Änderung vor der Eingabe abbrechen. |
| **Tastatur erforderlich** | Wie im beobachteten Zoom-Menü schließt ein UIA-Aufruf von `Invoke` das Menü ohne Dialog. Ein Klick öffnet den Dialog. Der Wert des Eingabefelds steht im zugänglichen Namen und `SetValue` bleibt wirkungslos. Ohne Haken funktionieren `Invoke` und `SetValue` direkt. |
| **Anrufer entfernen**, **Liste ausblenden** | Abgang und Verlust des Listenzugriffs lassen sich unabhängig vom Meetingfenster prüfen. |

## Integrationstests

Vor dem Neubau laufende Simulatorfenster schließen. Die folgenden Befehle kompilieren auch den Testläufer. Dieser steuert jeweils einen selbst gestarteten Prozess per Windows UI Automation.

```powershell
.\ParticipantSimulator\Build.ps1 -Test
.\ParticipantSimulator\Build.ps1 -TestInput
```

`-Test` öffnet Testfenster und prüft die Liste, Wechsel der Teilnehmer, Konflikte, Menü und offenen Dialog per UI Automation. `-TestInput` prüft zusätzlich mit Maus und Tastatur, ob sich in beiden Listenmodi der Anrufer in Zeile 101 ohne manuelles Scrollen umbenennen lässt. Der erste Anrufer hat in diesem Test keinen passenden Kontakt und muss unverändert bleiben. Dafür den Desktop entsperrt lassen und während des Laufs nicht bedienen.

Für einen separaten Test der veröffentlichten Version alle Teilnehmerfenster und den regulären Helper schließen. Der Test lädt die per SHA-256 geprüfte Originalversion aus `build\v2.12.0.0\Zoom-Phone-Helper.exe` direkt im Speicher. Er prüft anhand der Bildschirmkoordinaten, dass Zeile 101 vollständig im Listenbereich liegt und auch bei einer zweiten Abfrage unerkannt bleibt. Mit `-Helper` lässt sich ein anderer Pfad zu derselben EXE angeben. Der Aufruf öffnet keine Profile und startet keine Updates.

```powershell
.\ParticipantSimulator\TestRelease212.ps1
.\ParticipantSimulator\TestRelease212.ps1 -TestInput
```

## Abgleich und Grenzen

Beim lokalen Vergleich mit Zoom Workplace 7.3.0.55624 unter Windows zeigte das Meetingfenster die Klasse `ConfMultiTabContentWndClass`. Die Teilnehmerzahl stand in einem separaten Text. Die 372 Pixel breite Liste lieferte `Selection`, die 46 Pixel hohen Zeilen `SelectionItem`. Die Schaltfläche für weitere Optionen war ein verschachtelter `SplitButton`. Das Menü und der Umbenennungsdialog nutzen die Fensterklassen `WCN_ModelessWnd` und `zChangeNameWndClass`.

Der Simulator bildet die für den Helper relevanten Merkmale mit Win32 und WPF nach. Die Zusatzzeilen beim Beitritt sind als Warteraum modelliert. Das Verhalten bei 100 Teilnehmern und der optionale `ItemContainer` sind synthetische Testfälle. Interne Zoom-Abläufe, Netzwerklatenz, Berechtigungen und die genaue Darstellung anderer Clientversionen werden nicht simuliert. Laufzeiten im Simulator sagen wenig über die Dauer in einem echten Meeting aus.

Der Test-Helper kompiliert dieselben Scan-, Zuordnungs- und Umbenennungsdateien aus `src`. Beim Build ersetzt er ausschließlich für die Prozessauswahl `ZoomProcessFilter.cs` durch einen Filter auf seinen eigenen Kindprozess. Er nutzt ein eigenes Startprogramm ohne Updateprüfung und speichert Testprofile unter `build\ParticipantSimulator\Simulation`. Das Schließen des Test-Helpers beendet seinen Simulator. Der reguläre Build enthält weder den Simulator noch dessen Prozessfilter.
