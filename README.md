# Zoom Phone Helper

[Deutsch](README.de.md)

Zoom Phone Helper matches dial-in participants to local contacts. Save each name with the last four digits of the phone number. When Zoom shows only three digits, the helper uses those digits for matching. Automatic renaming requires a complete list and a unique match. You need host or co-host rights to rename participants.

Profiles are stored as `profile - <name>.json` beside the EXE. The helper reads the current format with `contacts`, `suffix` and `name`. Profiles with three-digit contact suffixes or earlier field names are not migrated automatically.

Download `Zoom-Phone-Helper.exe` from [GitHub Releases](https://github.com/betapp/zoom-phone-helper/releases) and run it on Windows. Press **F1** for help.

On 64-bit Windows, run `.\src\Build.ps1` in Windows PowerShell to build `build\Zoom-Phone-Helper.exe`. Add `-Test` to run the tests.

The [local participant simulator](ParticipantSimulator/README.md) lets you test long lists, late callers and renaming without a Zoom meeting. Run `.\ParticipantSimulator\Build.ps1 -Test` to build the separate simulator and run the integration tests.

Starting with v2.11.0.5, Zoom Phone Helper is available under the [MIT License with the Commons Clause](LICENSE). Versions through v2.11.0.4 are available under the MIT License.
