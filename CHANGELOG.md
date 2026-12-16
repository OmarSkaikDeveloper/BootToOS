# Changelog

All notable changes to this project are documented here.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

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
