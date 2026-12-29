# Portable updates

Zoom Phone Helper checks the latest stable release from the configured [GitHub project](https://github.com/betapp/zoom-phone-helper) in the background on startup. A major or minor upgrade opens the update dialog. A patch shows a notice that opens the same dialog when selected. **Check for updates** opens the dialog whenever an update is available. The release notes control the priority of a newer version.

- Add `<!-- zoom-helper:important -->` to open the regular important update dialog for a patch.
- Add `<!-- zoom-helper:urgent -->` on its own line for an urgent release. Starting with 2.15.0, the helper highlights the dialog and recommends **Update now**. **Later** keeps a highlighted reminder in the main window. The user must confirm installation.
- The reminder is shared across profiles. The helper keeps only the version in `.zoom-helper-update/Urgent.txt` beside the EXE. After an offline restart, selecting the reminder checks GitHub again. A successful check clears the reminder when the urgent update no longer applies. In a read-only folder, the reminder lasts for the current session.
- If both flags appear, urgent takes precedence. Version 2.14.0 only understands the important flag. Keep the markers out of ordinary release notes, including code examples.

The dialog shows the available version and release notes. Choose **Update** to download and verify the EXE. An animated progress bar stays visible while the helper downloads the file and prepares to restart. The download has a 45-second total limit, and the helper waits up to 30 seconds for an active Zoom rename. If either step times out, the app stays open so you can retry the update. After preparation, the helper saves the window size and closes normally. A separate process installs the update and restarts the helper. [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)

About displays the installed version and the latest release notes. Update `EmbeddedReleaseNotes` in the language catalogs before building a release so the notes remain readable offline.

## Versioning

Use `MAJOR.MINOR.PATCH`. For a release with new features, increment the minor version and reset the patch to zero. For bug fixes alone, increment the patch. From `2.16.0`, the next feature release is `2.17.0` and the next bugfix release is `2.16.1`.

Use the three-part version in `src/Program.cs`, the release title and the Git tag, for example `v2.16.1`. The Win32 manifest requires a fourth component, which stays at zero. The updater treats a trailing Windows zero as the same version.

Release 2.14.0 uses the transition tag `v2.14.0.0` so clients through 2.13 can find it. Those clients only recognize four-part tags. Anyone who skips the transition release can download the latest EXE manually and resume automatic updates.

## Release files and verification

- Publish exactly one asset named `Zoom-Phone-Helper.exe`. Verify that the tag matches the EXE's file version.
- The configured GitHub repository is the update source. It must allow public access for the helper to retrieve updates without GitHub credentials. The helper uses HTTPS, checks the download against the asset size and SHA-256 digest from GitHub, and verifies the EXE version before replacing the app. [GitHub release asset metadata](https://docs.github.com/en/rest/releases/assets#get-a-release-asset)
- The installer waits for the old process and uses the existing single-instance lock before replacing the EXE. The previous executable is saved as `.zoom-helper-update/Previous.exe` in the program folder. If the new process exits before its window is ready, the installer restores and restarts the previous EXE. If startup stalls with the new process still open, it displays the backup path.
- Profile files live beside the EXE and are outside the replacement process. Keep profile formats readable by the previous version so rollback can reuse the same data.

## Release tests

Use an isolated folder and test profiles. Check an up-to-date install, a newer release, a failed download, a hash mismatch, an EXE locked by another process, and a failed restart. Verify that profiles and the previous EXE are available after recovery.
