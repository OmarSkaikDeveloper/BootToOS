@echo off
rem Developer helper: registers the Lock-Screen service from a local build.
rem Prefer the self-contained publish output (what the installer ships), then plain builds.
set "EXE_PUBLISH=%~dp0bin\Release\net8.0-windows\win-x64\publish\BootToOS.exe"
set "EXE_RELEASE=%~dp0bin\Release\net8.0-windows\BootToOS.exe"
set "EXE_DEBUG=%~dp0bin\Debug\net8.0-windows\BootToOS.exe"
set "POWERSHELL=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"

if exist "%EXE_PUBLISH%" (
    set "TARGET=%EXE_PUBLISH%"
    goto elevate
)
if exist "%EXE_RELEASE%" (
    set "TARGET=%EXE_RELEASE%"
    goto elevate
)
if exist "%EXE_DEBUG%" (
    set "TARGET=%EXE_DEBUG%"
    goto elevate
)

echo BootToOS.exe not found. Please build the project first.
pause
exit /b 1

:elevate
"%POWERSHELL%" -NoProfile -Command "Start-Process -FilePath $env:TARGET -ArgumentList '--install' -Verb RunAs -Wait"
exit /b %ERRORLEVEL%
