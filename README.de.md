# Zoom Phone Helper

[English](README.md)

Zoom Phone Helper ordnet Telefonteilnehmende lokalen Kontakten zu. Speichere pro Kontakt den Namen und die letzten vier Ziffern der Rufnummer. Zeigt Zoom nur drei Ziffern, prüft der Helper damit die Zuordnung. Für automatische Umbenennungen müssen die Liste vollständig und die Zuordnung eindeutig sein. Zum Umbenennen brauchst du Host- oder Co-Host-Rechte.

Profile liegen als `profile - <name>.json` neben der EXE. Der Helper liest das aktuelle Format mit `contacts`, `suffix` und `name`. Profile mit dreistelligen Kontaktendungen oder früheren Feldnamen werden nicht automatisch übernommen.

Lade `Zoom-Phone-Helper.exe` von [GitHub Releases](https://github.com/betapp/zoom-phone-helper/releases) herunter und starte die Datei unter Windows. **F1** öffnet die Hilfe.

Führe auf 64-Bit-Windows in Windows PowerShell `.\src\Build.ps1` aus, um `build\Zoom-Phone-Helper.exe` zu erstellen. Mit `-Test` startest du die Tests.

Mit dem [lokalen Teilnehmer-Simulator](ParticipantSimulator/README.md) kannst du lange Listen, neue Anrufer und Umbenennungen ohne Zoom-Meeting testen. `.\ParticipantSimulator\Build.ps1 -Test` baut das separate Testprojekt und prüft das Zusammenspiel mit dem Helper.

Ab v2.11.0.5 gilt für Zoom Phone Helper die [MIT-Lizenz mit Commons Clause](LICENSE). Für Versionen bis einschließlich v2.11.0.4 gilt die MIT-Lizenz.
