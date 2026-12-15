# Security Policy

BootToOS changes UEFI boot settings and can optionally run a `LocalSystem` service that shows a dialog on the Windows lock screen. Security reports are taken seriously.

## Supported versions

Only the latest release receives security fixes.

| Version | Supported |
|---------|-----------|
| 2.x     | Yes       |
| < 2.0   | No        |

## Reporting a vulnerability

**Please do not open a public issue for security problems.**

Preferred: report privately through GitHub:
<https://github.com/OmarSkaikDeveloper/BootToOS/security/advisories/new>

(You can also reach this from inside the app: **Settings → Report a security issue**.)

Reports sent this way are visible only to the maintainer. A free GitHub account is required.

Please include:

- BootToOS version and Windows version/build
- What an attacker could do and what access they need (local user, physical access at the lock screen, admin, …)
- Steps to reproduce or a proof of concept

## What to expect

- Acknowledgement within 7 days.
- A fix or mitigation plan as soon as possible; you will be credited in the release notes unless you prefer otherwise.

## Scope

Especially interesting areas:

- The lock-screen listener (`--winlogon-listener`) running on the `winsta0\winlogon` desktop
- The `BootToOSService` service and its install/uninstall paths
- PIN storage and brute-force lockout
- Anything that lets a non-administrator change boot settings
