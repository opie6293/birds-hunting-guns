@echo off
title Birds Hunting Guns - Uninstall
if not exist "%~dp0mod files\setup.ps1" goto unzip
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0mod files\setup.ps1" -Uninstall
exit /b
:unzip
echo.
echo   The zip file has to be unpacked first:
echo   right-click it, choose "Extract All...", then double-click "Uninstall" in the new folder.
echo.
pause
