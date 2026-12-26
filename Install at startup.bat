@echo off
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
if not exist "%~dp0DscReset.exe" call "%~dp0Build.bat" /q || (pause & exit /b 1)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Setup.ps1"
pause
