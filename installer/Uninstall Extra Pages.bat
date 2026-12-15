@echo off
title Extra Pages uninstaller
if not exist "%~dp0files\setup.ps1" (
  echo The uninstaller can't run from inside the zip.
  echo Right-click ExtraPages.zip, choose "Extract All...", then run Uninstall Extra Pages.bat from the extracted folder.
  echo.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\setup.ps1" uninstall
echo.
pause
