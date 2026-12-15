@echo off
title Extra Pages installer
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\setup.ps1" install
echo.
pause
