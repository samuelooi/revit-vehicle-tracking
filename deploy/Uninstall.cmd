@echo off
REM Double-click to remove Vehicle Tracking for your user account.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Uninstall %*
echo.
pause
