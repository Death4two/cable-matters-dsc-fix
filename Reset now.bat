@echo off
if not exist "%~dp0DscReset.exe" call "%~dp0Build.bat" /q || (pause & exit /b 1)
echo Resetting the adapter, the screen will go black for a few seconds...
start "" /wait "%~dp0DscReset.exe"
echo.
powershell -NoProfile -Command "Get-Content -LiteralPath '%~dp0reset.log' -Tail 7"
pause
