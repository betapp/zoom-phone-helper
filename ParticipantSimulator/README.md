# Teilnehmer-Simulator

Der Simulator bildet die Windows-Schnittstellen der Zoom-Teilnehmerliste mit Testdaten nach. Er benötigt einen interaktiven Windows-Desktop mit .NET Framework 4.8. Für den direkten Vergleich mit einem Meeting gibt es einen rein lesenden Recorder und eine isolierte Wiedergabe.

## Kurze Teilnehmerliste mit Warteraum in Zoom 7.3

Der Modus `--clipped` bildet die Messung mit fünf Personen nach. Vier sind im Meeting, eine wartet. So startest du den isolierten Test-Helper und seine eigene Liste aus dem Projektordner.

~~~powershell
.\ParticipantSimulator\Build.ps1 -Test
.\build\ParticipantSimulator\SimulatorHelper.exe --clipped
~~~

Öffne **Simulation** und wähle **Zoom prüfen**. Zu den vier Beigetretenen gehören der Host und die drei Anrufer `1001`, `1002` und `9025`. Der letzte ist im mitgelieferten Profil **Testkontakt**. Die Person mit der Endung `1003` erscheint erst nach **Einlassen** in der Zuordnung. **Zurücksetzen** stellt den Warteraum wieder her.

Der Listenbereich misst bei 100 % Skalierung 372 × 194 Pixel. Die beiden Gruppenüberschriften **Warteraum (1)** und **Beigetreten (4)** sind jeweils 40 Pixel hoch, die Personenzeilen 46 Pixel. Windows meldet beide Überschriften als Listeneinträge. Insgesamt gibt es sieben Zeilen.

| Schritte nach unten | Direkt über UI Automation lesbare Zeilen | Beobachtung |
| --- | --- | --- |
| 0 | 5 | Die erste beigetretene Telefonzeile ist unten angeschnitten. |
| 1 | 6 | Die Liste verschiebt sich um 35 Pixel. |
| 2 | 0 | Die erste Überschrift ist aus dem Bild. Auch eine Suche in allen Unterelementen bleibt leer. |
| 3 | 0 | Über die zuvor gelesene sechste Zeile lässt sich die siebte erreichen. |
| 4 | 0 | Die letzte Zeile ist vollständig sichtbar. |

Der Helper prüft die Zahl der Beigetretenen und folgt beim Scrollen der jeweils letzten bekannten Zeile. Nach dem Lesen stellt er die Liste wieder nach oben. **Doppelte Endziffern** verhindert die automatische Zuordnung des betroffenen Kontakts. **Falsche Anzahl** blockiert alle Umbenennungen. Nach **Einlassen** sind fünf beigetretene Personen direkt lesbar. Für das Menü der letzten Person muss die Liste trotzdem noch ein Stück scrollen.

Mit `.\build\ParticipantSimulator\SimulatorTests.exe --clipped` wiederholst du nur diese Prüfungen. `.\build\ParticipantSimulator\ParticipantSimulator.exe --isolated --clipped` öffnet nur das Testfenster. `--english` schaltet die Beschriftung auf Englisch um. Die kurze Liste verwendet ausschließlich `Selection`. Die Variante `--item-container` ist ein eigener Testfall.

## Ein echtes Meeting mit dem Simulator vergleichen

Im Projektordner einmal bauen. Der zweite Befehl überprüft die anonymisierte Messung der Host-Zeile aus Zoom Workplace 7.3.0.55624.

~~~powershell
.\ParticipantSimulator\Build.ps1 -Test
.\build\ParticipantSimulator\SimulatorTests.exe --verify .\build\ParticipantSimulator\Zoom73-Host.json
~~~

Für eine eigene Messung ein Testmeeting mit genau einer sichtbaren Teilnehmerliste öffnen. Den Einzelstart für Helper 2.12 vorher schließen, da auch er sich als Zoom-Prozess meldet. Der folgende Aufruf zeichnet 60 Sekunden lang Änderungen auf. Ohne Sekundenangabe wird einmal gemessen. Der Recorder überschreibt keine vorhandene Datei.

~~~powershell
$aufnahme = Join-Path $PWD ('build\ParticipantSimulator\Zoom-' + (Get-Date -Format yyyyMMdd-HHmmss) + '.json')
.\build\ParticipantSimulator\RecordParticipants.exe $aufnahme 60
~~~

Für den Fehler mit späten Anrufern die Liste zuerst oben stehen lassen. Einen Anrufer beitreten lassen, einige Sekunden warten, dann nach unten scrollen, bis die Nummer sichtbar ist. Nach einigen Sekunden wieder nach oben scrollen. Die Ausgabe nennt für jede Änderung den Messzeitpunkt, die Anzahl der erreichbaren Zeilen, die Überschrift als Zahl, die Größe des Listenbereichs, den Scrollversatz und die Anzahl der erkannten Telefonzeilen.

~~~powershell
.\build\ParticipantSimulator\SimulatorTests.exe --verify $aufnahme
.\build\ParticipantSimulator\SimulatorHelper.exe --replay $aufnahme
~~~

Der Vergleich startet einen eigenen isolierten Prozess, ruft jeden gespeicherten Zustand auf und liest ihn erneut über UI Automation. Er prüft Reihenfolge und Identitäten, Zeilenart, Anzahl, Auswahl, Fokusfähigkeit, Größe, Scrollversatz, Sichtbarkeit, Audio- und Videostatus und das Vorhandensein der Optionsschaltfläche. Die synthetischen Rufnummern erhalten gleiche und konkurrierende Endziffern. Bei Abweichungen endet der Test mit einem Fehler und nennt den betroffenen Schritt.

**Nächster Schritt** wechselt zum nächsten gespeicherten Zustand. **Abspielen** verwendet die gemessenen Zeitabstände. **Zurücksetzen** beginnt erneut bei der ersten Aufnahme. Zum Testen ohne Helper kann man das Fenster separat öffnen.

~~~powershell
.\build\ParticipantSimulator\ParticipantSimulator.exe --isolated --replay $aufnahme
~~~

Der Recorder liest nur öffentliche Windows-UI-Automation-Eigenschaften. Er setzt keinen Fokus, scrollt nicht und sendet keine Eingaben. Die JSON-Datei enthält keine Originalnamen, Telefonnummern, Fenstertitel oder Windows-Laufzeit-IDs. Zeilen erhalten fortlaufende Kennungen. Zeitpunkte sind relativ zum Start der Messung. Die Dateien unter dem Build-Ordner bleiben lokal. Auch anonymisierte Aufnahmen können Teilnehmerzahlen und Beitrittszeiten erkennen lassen.

Die Aufnahme ist für die direkt zugängliche deutsch- oder englischsprachige Liste mit Selection ausgelegt. Pro Aufnahme sind bis zu 300 Sekunden, 600 unterschiedliche Zustände und 2.000 Zeilen je Zustand vorgesehen. Zwischen Abfragen liegen mindestens 500 ms. Kürzere Zwischenzustände können fehlen. Die Abmessungen werden auf 96 DPI umgerechnet. Für einen genauen Vergleich sollte der Simulator auf dem Desktop ausreichend Platz haben.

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
| **Warteraum**, dann **Einlassen** | Der Helper zählt nur Beigetretene. Der wartende Anrufer erscheint erst nach dem Einlassen. |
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

Um den Fensterscanner der veröffentlichten Version 2.12 bei laufendem Zoom zu testen, gibt es einen isolierten Modus. Er ruft den originalen Leser nur für das selbst gestartete Testfenster auf. Die globale Prozesssuche und Maus- und Tastatureingaben bleiben dabei außen vor.

~~~powershell
.\ParticipantSimulator\TestRelease212.ps1 -IsolatedWindow
~~~

## Abgleich und Grenzen

Beim lokalen Vergleich mit Zoom Workplace 7.3.0.55624 unter Windows zeigte das Meetingfenster die Klasse **ConfMultiTabContentWndClass**. Der Messstand vom 26.12.2026 umfasste einen Host. Die Teilnehmerzahl stand in einem separaten Text. Der Listenbereich maß 372 × 703 Pixel, die Host-Zeile 368 × 46 Pixel mit zwei Pixeln Abstand zum Listenrand. Die Liste meldete **Selection** mit erforderlicher Einzelauswahl, zu Beginn jedoch ohne ausgewählte Zeile. Die Host-Zeile bot nur **SelectionItem**. Die zehn darunterliegenden Objekte und die Positionen von Avatar, Mikrofon, Video und **Weitere Optionen** werden im Integrationstest geprüft. Die nachgebauten Schaltflächen bedienen ausschließlich lokale Testdaten. **Einladen** ergänzt einen Testteilnehmer.

**Hochscrollen** hängt von den angebotenen Schnittstellen ab. Im gemessenen Zustand meldete Zoom weder die Liste noch die Host-Zeile als per Tastatur fokussierbar. Der Helper kann den Weg über den Fokus in diesem Fall nicht nutzen. Der Simulator bildet dies im Standardmodus nach und testet den Fokusweg separat mit einer fokussierbaren ersten Zeile. Ob sich diese Eigenschaft im echten Zoom bei langen Listen ändert, ist bislang offen.

Die Fensterklassen **WCN_ModelessWnd** und **zChangeNameWndClass** für Menü und Umbenennungsdialog stammen aus den früheren Messungen. Der Recorder erfasst die Zustände der Liste. Menü, Dialog, Audio und Video sind lokale Simulationen. Es gibt keine Netzverbindung zu einem Meeting. Ein erfolgreicher Vergleich bestätigt die geprüften Eigenschaften der Aufnahme. Er belegt keine vollständige Übereinstimmung aller Zoom-Funktionen.

Der Simulator bildet die für den Helper relevanten Merkmale mit Win32 und WPF nach. Der Modus `--clipped` bildet den beobachteten Warteraum und die eingeschränkte Zeilenabfrage mit synthetischen Rufnummern nach. Das Verhalten bei 100 Teilnehmern und der optionale `ItemContainer` sind synthetische Testfälle. Interne Zoom-Abläufe, Netzwerklatenz, Berechtigungen und die genaue Darstellung anderer Clientversionen werden nicht simuliert. Laufzeiten im Simulator sagen wenig über die Dauer in einem echten Meeting aus.

Der Test-Helper kompiliert dieselben Scan-, Zuordnungs- und Umbenennungsdateien aus `src`. Beim Build ersetzt er ausschließlich für die Prozessauswahl `ZoomProcessFilter.cs` durch einen Filter auf seinen eigenen Kindprozess. Er nutzt ein eigenes Startprogramm ohne Updateprüfung und speichert Testprofile unter `build\ParticipantSimulator\Simulation`. Das Schließen des Test-Helpers beendet seinen Simulator. Der reguläre Build enthält weder den Simulator noch dessen Prozessfilter.
