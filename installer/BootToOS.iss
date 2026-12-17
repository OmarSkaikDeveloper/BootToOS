; Inno Setup Script for BootToOS — Instant UEFI Dual-Boot Switcher

#define MyAppName "BootToOS"
#define MyAppPublishDir "..\bin\Release\net8.0-windows\win-x64\publish"
; The version comes from the published BootToOS.exe (set in Directory.Build.props).
; It can be overridden from the command line: ISCC.exe /DMyAppVersion=1.2.3 BootToOS.iss
#ifndef MyAppVersion
  #define MyAppVersion GetStringFileInfo(MyAppPublishDir + "\BootToOS.exe", "ProductVersion")
#endif
#if MyAppVersion == ""
  #error Could not read the version from BootToOS.exe. Run "dotnet publish" first.
#endif
#define MyAppPublisher "omar skaik"
#define MyAppExeName "BootToOS.exe"

[Setup]
AppId={{8E9F4A12-3C77-4B9E-9A1D-6C2A8E4F2001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
SetupIconFile=..\BootToOS.ico
LicenseFile=..\LICENSE
AppPublisherURL=https://github.com/OmarSkaikDeveloper/BootToOS
AppSupportURL=https://github.com/OmarSkaikDeveloper/BootToOS/issues
AppUpdatesURL=https://github.com/OmarSkaikDeveloper/BootToOS/releases
UninstallDisplayIcon={app}\{#MyAppExeName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputBaseFilename=BootToOS-Setup-{#MyAppVersion}
SolidCompression=yes
WizardStyle=modern dynamic windows11

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Dirs]
; Create the data folder at install time, owned by the installer (an administrator), so a standard user
; cannot create it first and keep control of it. The app then locks it down to SYSTEM and Administrators.
Name: "{commonappdata}\BootToOS"; Permissions: admins-full system-full

[Files]
Source: "{#MyAppPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--uninstall-service-only --silent"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveBootToOSService"

[Code]
var
  ServiceWasRunning: Boolean;

// System tools are always started from System32 by full path, never found through the search path:
// the installer may be started from Downloads, where another program could have dropped a fake sc.exe.
function SysTool(Name: String): String;
begin
  Result := ExpandConstant('{sys}\') + Name;
end;

function IsBootToOSServiceRunning(): Boolean;
var
  ResultCode: Integer;
begin
  // "sc query" returns 0 when the service exists; findstr returns 0 when it reports RUNNING.
  Result := Exec(SysTool('cmd.exe'),
    '/C ""' + SysTool('sc.exe') + '" query BootToOSService | "' + SysTool('findstr.exe') + '" /C:"RUNNING""',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  ServiceWasRunning := IsBootToOSServiceRunning();
  Exec(SysTool('sc.exe'), 'stop BootToOSService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(SysTool('sc.exe'), 'stop FydeOSBootService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(600);
  Exec(SysTool('taskkill.exe'), '/F /IM BootToOS.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(SysTool('taskkill.exe'), '/F /IM FydeOSBoot.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(SysTool('sc.exe'), 'delete FydeOSBootService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  // An update stops the Lock-Screen service to replace its files; start it again afterwards.
  if (CurStep = ssPostInstall) and ServiceWasRunning then
    Exec(SysTool('sc.exe'), 'start BootToOSService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
