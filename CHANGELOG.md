# Changelog

All notable changes to this project are documented here.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [2.4.0] - 2026-12-17

Fixes from an external code, security and functional review.

### Security
- Windows DLLs are loaded only from System32, and the app folder is searched only when it is a protected folder such as Program Files. A DLL dropped next to BootToOS.exe in Downloads can no longer load into the elevated app.
- The Lock-Screen service is set up only from a protected folder. Enabling it from a portable copy (for example in Downloads) now asks you to use the installer instead of copying that folder to run as SYSTEM. Links inside the copied folder are refused.
- The protected-path check now also checks every folder above the program (owner, rename and permission rights) and rejects files and folders with no access list.
- `C:\ProgramData\BootToOS` is created by the installer; any files or links left there by another account are reset or removed when the app locks the folder down.
- The installer runs `sc.exe`, `taskkill.exe` and helper tools from System32 by full path; the helper `.cmd` scripts call PowerShell by full path.
- The service starts the Lock-Screen listener only when the real `System32\LogonUI.exe`, running as SYSTEM, is on screen. A program that is merely named LogonUI no longer counts.
- Log lines can no longer be faked through line breaks in UEFI entry names or command output.
- PIN checks from several windows at once are serialised, a failed attempt that cannot be recorded still makes you wait, and the wait keeps growing after many failures (up to one hour).

### Fixed
- Settings no longer say "saved" when the Lock-Screen service could not be installed or removed; the switch is turned back off and the reason is shown.
- Saving Settings no longer brings back the list of created entries you just removed on the Compatibility tab, and a failed registry read can no longer overwrite your settings with defaults.
- Enabling the service no longer removes read access to `Program Files\BootToOS` for standard users.
- bcdedit output is read correctly on non-English Windows and when the description comes before the path; the `{fwbootmgr}` block is no longer mistaken for `{bootmgr}`.
- Creating an entry now keeps your firmware default by restoring the UEFI boot order (read from UEFI, so it works in every language).
- PCs with more than one EFI partition: the same loader path on two disks is no longer mixed up, and loaders on a second disk are no longer hidden.
- UEFI paths split into several parts are joined with `\` (`\EFI\ubuntu\grubx64.efi`), and only the first path of a multi-path option is used.
- No entry is created for a loader whose partition is unknown (it would have pointed at the Windows partition).
- BCD backups made in the same second no longer overwrite each other, and backup errors are logged.
- `sc.exe` output is read without the risk of hanging.
- After an update, the installer starts the Lock-Screen service again if it was running.
- The service backs off if the Lock-Screen listener keeps crashing, and its status updates are thread-safe.
- The main window stays responsive while systems are being scanned.
- Double-clicking a system in Legacy BIOS mode does nothing (like the disabled Boot button); the Lock-Screen wait message disappears when the wait is over; clearing the PIN shows an error instead of crashing.
- `\EFI\bazzite\` is recognised as SteamOS/Bazzite.

## [2.3.0] - 2026-12-16

### Changed
- New look for all windows: refreshed dark theme, an icon tile and status badge for every system, status lights in the main window, a cleaner Settings layout and a matching Lock-Screen dialog.
- The app logo now appears in the title bar of every window.

### Added
- Extra entries are hidden by default: the disk default loader (`\EFI\BOOT\BOOTX64.EFI`, which firmware often lists under the disk's model name) and loaders that are not in the UEFI boot menu. **Show extra boot entries** in the main window brings them back. The current Windows and the pinned entry are never hidden, and nothing is hidden if no other system would be left.
- Windows are kept within 90% of the screen height, and mouse-wheel scrolling is gentler.
- Screenshots of the app (English and Arabic) in the README.
- `tools/Screenshots`: renders the real windows with sample data, so the README images can be regenerated after design changes.

## [2.2.0] - 2026-12-15

### Security
- The Lock-Screen switch now always requires a BootToOS PIN. It cannot be enabled without one, and if the PIN is missing or cannot be read the Lock Screen stays locked instead of opening.
- From the Lock Screen only OS entries already registered in UEFI can be chosen. New firmware entries are no longer created there.
- Open app names and window titles on the Lock Screen are shown only after the PIN is entered.
- New PINs need at least 6 characters, and Settings warns against reusing a Windows or bank PIN. Existing shorter PINs keep working.

### Upgrade note
- If you used the Lock-Screen switch without a PIN, it now shows a message instead of the OS list. Open BootToOS Settings, set a PIN and save.

## [2.1.0] - 2026-12-15

### Added
- MIT license, security policy, changelog and GitHub issue templates.
- Arabic README (`README.ar.md`).
- In-app **Report a problem** and **Report a security issue** buttons in Settings.
- GitHub Actions workflow that builds, tests and publishes the installer for each `v*` tag.
- Visual Studio solution file and an xUnit test project.

### Fixed
- `bcdedit` output could be read before it was complete, which could hide boot entries or fail to find the GUID of a newly created entry. Hung `bcdedit` processes are now killed after the timeout.
- BitLocker detection no longer depends on the Windows display language (uses WMI instead of parsing `manage-bde` text).
- A failure to start `shutdown.exe` is now reported instead of being shown as success.
- Saving Settings no longer deletes and re-creates the lock-screen service every time.

### Changed
- The version number now lives in one place (`Directory.Build.props`).

## [2.0.0] - 2026-12-14

- Initial public release.

[Unreleased]: https://github.com/OmarSkaikDeveloper/BootToOS/compare/v2.2.0...HEAD
[2.2.0]: https://github.com/OmarSkaikDeveloper/BootToOS/compare/v2.1.0...v2.2.0
[2.1.0]: https://github.com/OmarSkaikDeveloper/BootToOS/compare/v2.0.0...v2.1.0
[2.0.0]: https://github.com/OmarSkaikDeveloper/BootToOS/releases/tag/v2.0.0
