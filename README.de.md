# Zoom Phone Helper

[English](README.md)

Zoom Phone Helper ordnet Telefonteilnehmende lokalen Kontakten zu. Speichere pro Kontakt den Namen und die letzten drei oder vier Ziffern der Rufnummer. Führende Nullen bleiben erhalten. Sind bei einem Kontakt oder in Zoom nur drei Ziffern verfügbar, vergleicht der Helper diese drei. Für automatische Umbenennungen müssen die Liste vollständig und die Zuordnung eindeutig sein. Zum Umbenennen brauchst du Host- oder Co-Host-Rechte.

Unter **App-Menü → Prüfintervall** stellst du für jedes Profil ein, wie oft der Helper Zoom prüft. Mit dem Schieberegler wählst du 10, 20, 30, 40, 50 oder 60 Sekunden. Der Standardwert beträgt 10 Sekunden. Die Änderung gilt direkt nach dem Speichern.

Profile liegen als `profile - <name>.json` neben der EXE. Der Helper liest das aktuelle Format mit `contacts`, `suffix` und `name`. Frühere Feldnamen werden nicht automatisch übernommen. Version 2.13.0.0 kann Profile mit dreistelligen Endziffern nicht öffnen.

Lade `Zoom-Phone-Helper.exe` von [GitHub Releases](https://github.com/betapp/zoom-phone-helper/releases) herunter und starte die Datei unter Windows. **F1** öffnet die Hilfe.

Führe auf 64-Bit-Windows in Windows PowerShell `.\src\Build.ps1` aus, um `build\Zoom-Phone-Helper.exe` zu erstellen. Mit `-Test` startest du die Tests.

Mit dem [lokalen Teilnehmer-Simulator](ParticipantSimulator/README.md) kannst du lange Listen, neue Anrufer und Umbenennungen ohne Zoom-Meeting testen. `.\ParticipantSimulator\Build.ps1 -Test` baut das separate Testprojekt und prüft das Zusammenspiel mit dem Helper. Mit `.\build\ParticipantSimulator\SimulatorHelper.exe --clipped` startest du die kurze Zoom-7.3-Liste mit Warteraum und einem zunächst verdeckten letzten Anrufer.

Ab v2.11.0.5 gilt für Zoom Phone Helper die [MIT-Lizenz mit Commons Clause](LICENSE). Für Versionen bis einschließlich v2.11.0.4 gilt die MIT-Lizenz.
