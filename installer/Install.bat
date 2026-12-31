@echo off
title Birds Hunting Guns - Install
if not exist "%~dp0mod files\setup.ps1" goto unzip
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0mod files\setup.ps1"
if errorlevel 9000 goto noshell
exit /b
:unzip
echo.
echo   Almost there! The zip file has to be unpacked first.
echo.
echo   1. Close this window.
echo   2. Right-click the zip file you downloaded and choose "Extract All...".
echo   3. Click "Extract". A new folder opens.
echo   4. Double-click "Install" in that new folder.
echo.
pause
exit /b
:noshell
echo.
echo   Windows did not let the installer start.
echo   READ ME.txt explains how to copy the files by hand.
echo.
pause
