@echo off
title Extra Pages installer
if not exist "%~dp0files\setup.ps1" (
  echo The installer can't run from inside the zip.
  echo Right-click ExtraPages.zip, choose "Extract All...", then run Install Extra Pages.bat from the extracted folder.
  echo.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\setup.ps1" install
echo.
pause
