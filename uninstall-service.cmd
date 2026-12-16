@echo off
set "EXE_INSTALLED=%ProgramFiles%\BootToOS\BootToOS.exe"
set "EXE_RELEASE=%~dp0bin\Release\net8.0-windows\BootToOS.exe"
set "EXE_DEBUG=%~dp0bin\Debug\net8.0-windows\BootToOS.exe"

if exist "%EXE_INSTALLED%" (
    set "TARGET=%EXE_INSTALLED%"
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

echo BootToOS.exe not found.
pause
exit /b 1

:elevate
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Start-Process -FilePath $env:TARGET -ArgumentList '--uninstall' -Verb RunAs -Wait"
exit /b %ERRORLEVEL%
