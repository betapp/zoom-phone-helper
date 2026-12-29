# Zoom Phone Helper

[Deutsch](README.de.md)

Zoom Phone Helper matches dial-in participants to local contacts. Save each name with the last three or four digits of the phone number. Leading zeros are preserved. When either the contact or Zoom provides only three digits, the helper compares those three. Automatic renaming requires a complete list and a unique match. You need host or co-host rights to rename participants.

Use **App menu → Check interval** to set how often the helper checks Zoom for each profile. The slider lets you choose 10, 20, 30, 40, 50 or 60 seconds. The default is 10 seconds. The change takes effect when you save it.

Profiles are stored as `profile - <name>.json` beside the EXE. The helper reads the current format with `contacts`, `suffix` and `name`. Earlier field names are not migrated automatically. Version 2.13.0.0 cannot open profiles containing three-digit suffixes.

Download `Zoom-Phone-Helper.exe` from [GitHub Releases](https://github.com/betapp/zoom-phone-helper/releases) and run it on Windows. Press **F1** for help.

On 64-bit Windows, run `.\src\Build.ps1` in Windows PowerShell to build `build\Zoom-Phone-Helper.exe`. Add `-Test` to run the tests.

The [local participant simulator](ParticipantSimulator/README.md) lets you test long lists, late callers and renaming without a Zoom meeting. Run `.\ParticipantSimulator\Build.ps1 -Test` to build the separate simulator and run the integration tests. Run `.\build\ParticipantSimulator\SimulatorHelper.exe --clipped` to reproduce the short Zoom 7.3 list with a waiting room and a final caller below the visible area.

Starting with v2.11.0.5, Zoom Phone Helper is available under the [MIT License with the Commons Clause](LICENSE). Versions through v2.11.0.4 are available under the MIT License.
