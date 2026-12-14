# BootToOS — Instant UEFI Dual-Boot Switcher

**BootToOS** lets Windows dual-boot users reboot directly into another UEFI OS (**FydeOS**, **rEFInd**, **Ubuntu/Linux**, **SteamOS/Bazzite**, **OpenCore**, etc.) from inside Windows—or optionally from the Windows Lock Screen via a customizable hotkey (`Ctrl + Shift + Alt + O` by default).

It is especially helpful on restricted BIOS/UEFI laptops (locked BIOS passwords, disabled F12 boot menus, Ultra Fast Boot, tablets/handhelds, or after Windows Updates overwrite the default UEFI boot order).

## Download & Install

Download the latest Windows x64 installer from [GitHub Releases](https://github.com/OmarSkaikDeveloper/BootToOS/releases/latest). Run `BootToOS-Setup-<version>.exe` and approve the administrator prompt. The installer includes the .NET runtime, so a separate .NET installation is not required.

Before changing the next UEFI boot target, make sure you can access your BitLocker recovery key. The optional lock-screen service remains disabled unless you enable it in Settings.

## Key Security & Safety Principles

- **Safe by default:** Opening `BootToOS` never auto-reboots; the countdown closes the app safely when it reaches zero.
- **Lock-Screen Service is opt-in (disabled by default):** No `LocalSystem` background service runs unless you explicitly enable it in Settings.
- **Optional Lock-Screen PIN + Brute-Force Lockout:** Protected in `HKLM\SOFTWARE\BootToOS\Security` (readable/writable only by `SYSTEM` and `Administrators`) using PBKDF2-SHA256 (`120,000` iterations) with persistent lockout after repeated failed attempts.
- **Lock-Screen Privacy:** Open application names and window titles are **hidden by default** on the lock screen unless explicitly enabled in Settings.
- **Multi-Disk & Language-Independent Discovery:** Reads native UEFI `BootOrder`/`BootXXXX` NVRAM structures alongside `bcdedit` and scans fixed non-USB GPT EFI System Partitions (`PE/COFF` validated `EFI_APPLICATION` binaries).
- **Pre-Flight Compatibility Check:** Reports UEFI vs Legacy BIOS, Secure Boot state, BitLocker recovery key warning, Fast Startup, and lets you cleanly remove any UEFI entries created by `BootToOS`.

## Building & Running Tests

```powershell
dotnet build BootToOS.csproj -c Release
dotnet run --project tests/BootToOS.Tests/BootToOS.Tests.csproj
```

To publish a self-contained build for distribution (recommended with `installer/BootToOS.iss`):

```powershell
dotnet publish BootToOS.csproj -c Release -r win-x64 --self-contained true
```

To build the installer after publishing, install Inno Setup 6 and compile `installer/BootToOS.iss` (for example, with `ISCC.exe installer\BootToOS.iss`). The installer output is written to `installer/Output/`.

## CLI Flags

- `--settings` — Open directly on Settings & Compatibility Diagnostics
- `--boot-pinned` (`--yes` optional) — Reboot to the pinned default OS configured in Settings
- `--install` / `--install-in-place` (`--silent`) — Install & enable the Lock-Screen Service (requires Administrator + admin-protected NTFS path)
- `--uninstall` / `--uninstall-service-only` (`--silent`) — Stop and remove `BootToOSService`
