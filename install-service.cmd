@echo off
set "EXE_RELEASE=%~dp0bin\Release\net8.0-windows\BootToOS.exe"
set "EXE_DEBUG=%~dp0bin\Debug\net8.0-windows\BootToOS.exe"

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
powershell -NoProfile -Command "Start-Process -FilePath $env:TARGET -ArgumentList '--install' -Verb RunAs -Wait"
exit /b %ERRORLEVEL%
