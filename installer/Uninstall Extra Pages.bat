@echo off
title Extra Pages uninstaller
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\setup.ps1" uninstall
echo.
pause
