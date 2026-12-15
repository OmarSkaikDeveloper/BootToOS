# Changelog

All notable changes to this project are documented here.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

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

[Unreleased]: https://github.com/OmarSkaikDeveloper/BootToOS/compare/v2.1.0...HEAD
[2.1.0]: https://github.com/OmarSkaikDeveloper/BootToOS/compare/v2.0.0...v2.1.0
[2.0.0]: https://github.com/OmarSkaikDeveloper/BootToOS/releases/tag/v2.0.0
