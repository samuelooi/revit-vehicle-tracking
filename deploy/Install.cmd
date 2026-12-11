@echo off
REM Double-click to install Vehicle Tracking for your Revit versions (no admin rights needed).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
echo.
pause
