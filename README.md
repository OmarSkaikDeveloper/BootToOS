# BootToOS — Instant UEFI Dual-Boot Switcher

[![Build](https://github.com/OmarSkaikDeveloper/BootToOS/actions/workflows/build.yml/badge.svg)](https://github.com/OmarSkaikDeveloper/BootToOS/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/OmarSkaikDeveloper/BootToOS)](https://github.com/OmarSkaikDeveloper/BootToOS/releases/latest)

**English** | [العربية](README.ar.md)

**BootToOS** lets Windows dual-boot users reboot directly into another UEFI OS (**FydeOS**, **rEFInd**, **Ubuntu/Linux**, **SteamOS/Bazzite**, **OpenCore**, etc.) from inside Windows—or optionally from the Windows Lock Screen via a customizable hotkey (`Ctrl + Shift + Alt + O` by default).

It is especially helpful on restricted BIOS/UEFI laptops (locked BIOS passwords, disabled F12 boot menus, Ultra Fast Boot, tablets/handhelds, or after Windows Updates overwrite the default UEFI boot order).

<p align="center">
  <img src="docs/screenshots/main-en.png" alt="BootToOS main window" width="560">
</p>

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/lockscreen-pin-en.png" alt="Lock-Screen switch asking for the BootToOS PIN"></td>
    <td width="50%"><img src="docs/screenshots/lockscreen-list-en.png" alt="Lock-Screen switch after the PIN, showing registered systems only"></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/settings-en.png" alt="Settings"></td>
    <td width="50%"><img src="docs/screenshots/compatibility-en.png" alt="Compatibility and recovery checks"></td>
  </tr>
</table>

<sub>The windows are rendered from the real app with sample data by [tools/Screenshots](tools/Screenshots). The Lock-Screen images show the dialog on a plain background, because Windows does not allow capturing the real sign-in screen.</sub>

> [!WARNING]
> BootToOS changes your UEFI boot configuration. It is provided **as is, without any warranty** (see [LICENSE](LICENSE)).
> Before using it, make sure you have your **BitLocker recovery key** and a way to boot Windows again (for example a Windows installation USB).

## Download & Install

Download the latest Windows x64 installer from [GitHub Releases](https://github.com/OmarSkaikDeveloper/BootToOS/releases/latest). Run `BootToOS-Setup-<version>.exe` and approve the administrator prompt. The installer includes the .NET runtime, so a separate .NET installation is not required.

Requirements: Windows 10/11 x64 booted in **UEFI** mode (Legacy BIOS is not supported).

> Windows SmartScreen may warn about the installer because it is not code-signed yet. Choose **More info → Run anyway** if you downloaded it from this repository's Releases page.

## How it works

1. BootToOS lists boot targets from three sources: the UEFI `BootOrder`/`BootXXXX` NVRAM variables, `bcdedit /enum firmware`, and `.efi` loaders found on fixed (non-USB) EFI System Partitions.
2. When you pick a target, it backs up your BCD store (the newest 3 backups are kept in `C:\ProgramData\BootToOS\Backups`) and sets a **one-time** boot entry (`bcdedit /set {fwbootmgr} bootsequence …`, or UEFI `BootNext` as a fallback).
3. Windows restarts into the selected OS **once**. The next restart goes back to your normal default, so nothing is changed permanently.
4. If a loader was found on disk but has no UEFI entry yet, BootToOS creates one (named after the OS). You can remove all entries it created from **Settings → Compatibility & Recovery**.

## Limitations

- **Secure Boot:** if Secure Boot is on, the firmware will refuse loaders that are not signed with a trusted key (e.g. many custom rEFInd/OpenCore builds). This is a firmware rule; BootToOS cannot bypass it.
- Some firmware ignores `BootNext`/`bootsequence`. In that case the PC will simply boot into your normal default.
- Only x64 Windows is supported.

## Key Security & Safety Principles

- **Safe by default:** Opening `BootToOS` never auto-reboots; the countdown closes the app safely when it reaches zero.
- **Lock-Screen Service is opt-in (disabled by default):** No `LocalSystem` background service runs unless you explicitly enable it in Settings. It can only be enabled when BootToOS is installed with its installer (in Program Files), never from a portable copy in a folder like Downloads.
- **Mandatory Lock-Screen PIN + Brute-Force Lockout:** The lock-screen switch cannot be enabled without a BootToOS PIN (at least 6 characters). It is stored in `HKLM\SOFTWARE\BootToOS\Security` (readable/writable only by `SYSTEM` and `Administrators`) using PBKDF2-SHA256 (`120,000` iterations), with persistent lockout after repeated failed attempts. If the PIN is missing or cannot be read, the lock-screen switch stays locked.
- **Lock-Screen Limits:** From the lock screen you can only choose OS entries that are already registered in UEFI. New firmware entries can only be created from the app while signed in to Windows.
- **Lock-Screen Privacy:** Open application names and window titles are **hidden by default**, and even when enabled they appear only after the PIN is entered.
- **Multi-Disk & Language-Independent Discovery:** Reads native UEFI `BootOrder`/`BootXXXX` NVRAM structures alongside `bcdedit` and scans fixed non-USB GPT EFI System Partitions (`PE/COFF` validated `EFI_APPLICATION` binaries).
- **Pre-Flight Compatibility Check:** Reports UEFI vs Legacy BIOS, Secure Boot state, BitLocker recovery key warning, Fast Startup, and lets you cleanly remove any UEFI entries created by `BootToOS`.

> [!IMPORTANT]
> Use a new PIN for BootToOS. Do not reuse your Windows password, Windows PIN or bank card PIN.

## Uninstall

1. (Optional) Open **BootToOS → Settings → Compatibility & Recovery** and click **Remove BootToOS Created Entries**.
2. Uninstall from **Windows Settings → Apps → Installed apps → BootToOS**. This also stops and removes the lock-screen service.
3. (Optional) Delete the leftover settings and logs:
   - `C:\ProgramData\BootToOS`
   - Registry key `HKEY_LOCAL_MACHINE\SOFTWARE\BootToOS`

## Reporting problems

- **Bugs and ideas:** use **Settings → Report a problem** inside the app (it fills in your system details), or [open an issue](https://github.com/OmarSkaikDeveloper/BootToOS/issues/new/choose).
- **Security vulnerabilities:** please report privately — see [SECURITY.md](SECURITY.md).

## Building & Running Tests

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build BootToOS.sln -c Release
dotnet test BootToOS.sln
```

To publish a self-contained build for distribution (recommended with `installer/BootToOS.iss`):

```powershell
dotnet publish BootToOS.csproj -c Release -r win-x64 --self-contained true
```

To build the installer after publishing, install Inno Setup 6 and compile `installer/BootToOS.iss` (for example, with `ISCC.exe installer\BootToOS.iss`). The installer output is written to `installer/Output/`.

The version number is set in one place: [`Directory.Build.props`](Directory.Build.props).

After changing the look of a window, regenerate the README screenshots (English and Arabic):

```powershell
dotnet run --project tools/Screenshots -- docs/screenshots
```

### Making a release

1. Update the version in `Directory.Build.props` and move the `[Unreleased]` notes in [CHANGELOG.md](CHANGELOG.md) under the new version.
2. Commit, then push a tag such as `v2.1.0`:
   ```powershell
   git tag v2.1.0
   git push origin v2.1.0
   ```
3. GitHub Actions builds, tests and publishes the installer to a new GitHub Release automatically.

## CLI Flags

- `--settings` — Open directly on Settings & Compatibility Diagnostics
- `--boot-pinned` (`--yes` optional) — Reboot to the pinned default OS configured in Settings
- `--install` / `--install-in-place` (`--silent`) — Install & enable the Lock-Screen Service (requires Administrator + admin-protected NTFS path)
- `--uninstall` / `--uninstall-service-only` (`--silent`) — Stop and remove `BootToOSService`

## License

[MIT](LICENSE) © Omar Skaik
