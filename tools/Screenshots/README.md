# Screenshot renderer

Renders the real BootToOS windows to PNG files with sample data, for the README.
It reads nothing private, changes nothing on the machine and does not need administrator rights.

```powershell
dotnet run --project tools/Screenshots -- docs/screenshots
```

It writes, in English and Arabic:

- `main-<lang>.png`: the main window
- `settings-<lang>.png` and `compatibility-<lang>.png`: the two Settings tabs
- `lockscreen-pin-<lang>.png` and `lockscreen-list-<lang>.png`: the Lock-Screen dialog, before and after the PIN

The Lock-Screen images are the real dialog drawn on a plain background. The tool cannot open the real
Windows sign-in screen, so the background is not a picture of it.
