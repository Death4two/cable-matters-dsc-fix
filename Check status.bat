@echo off
if not exist "%~dp0DscReset.exe" call "%~dp0Build.bat" /q || (pause & exit /b 1)
start "" /wait "%~dp0DscReset.exe" --status
echo.
powershell -NoProfile -Command "Get-Content -LiteralPath '%~dp0reset.log' -Tail 3"
pause
