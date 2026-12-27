@echo off
rem Menu for DscReset. Can also be run as: DscFix.bat install ^| remove ^| reset ^| status
setlocal
set "SELF=%~f0"
set "DIR=%~dp0"
set "EXE=%~dp0DscReset.exe"
set "TASK=Reset DSC adapter at sign-in"
set "DO=%~1"
set "ONCE=%~1"
rem The administrator window is started with "menu" so it also returns to the menu.
if /i "%~2"=="menu" set "ONCE="
if defined DO goto run

:menu
echo.
echo   1  Install: check the adapter at every sign-in
echo   2  Remove from startup
echo   3  Reset the adapter now
echo   4  Check status
echo   5  Exit
echo.
choice /c 12345 /n /m "Choose 1-5: "
if errorlevel 5 exit /b 0
if errorlevel 4 set "DO=status" & goto run
if errorlevel 3 set "DO=reset" & goto run
if errorlevel 2 set "DO=remove" & goto run
if errorlevel 1 set "DO=install" & goto run
exit /b 1

:run
for %%A in (install remove reset status) do if /i "%DO%"=="%%A" goto %%A
echo Unknown option. Use install, remove, reset or status.
exit /b 2

:install
call :admin || goto elevate
call :build || goto end
set "PS=$ErrorActionPreference='Stop'; $me=[Security.Principal.WindowsIdentity]::GetCurrent().Name;"
set "PS=%PS% $a=New-ScheduledTaskAction -Execute $env:EXE -Argument '--if-needed' -WorkingDirectory $env:DIR;"
set "PS=%PS% $t=New-ScheduledTaskTrigger -AtLogOn -User $me; $t.Delay='PT10S';"
set "PS=%PS% $p=New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Highest;"
set "PS=%PS% $s=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 3) -MultipleInstances IgnoreNew -Priority 4;"
set "PS=%PS% $null=Register-ScheduledTask -TaskName $env:TASK -Action $a -Trigger $t -Principal $p -Settings $s -Force;"
powershell -NoProfile -Command "%PS%"
if errorlevel 1 (echo Install failed.) else (echo Installed. It runs 10 seconds after sign-in. Keep this folder where it is.)
goto end

:remove
call :admin || goto elevate
schtasks /delete /tn "%TASK%" /f
goto end

:reset
call :build || goto end
echo Resetting the adapter, the screen will go black for a few seconds...
start "" /wait "%EXE%"
call :log 6
goto end

:status
call :build || goto end
start "" /wait "%EXE%" --status
call :log 3
goto end

:end
if defined ONCE exit /b
goto menu

:elevate
powershell -NoProfile -Command "$q=[char]34; Start-Process cmd.exe -Verb RunAs -ArgumentList ('/c '+$q+$q+$env:SELF+$q+' '+$env:DO+' menu'+$q)"
exit /b

:admin
net session >nul 2>&1
exit /b

rem Builds DscReset.exe with the C# compiler that ships with Windows, if it is not there yet.
:build
if exist "%EXE%" exit /b 0
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /out:"%EXE%" "%DIR%DscReset.cs"
if errorlevel 1 (echo Build failed.& exit /b 1)
echo Built DscReset.exe
exit /b 0

:log
echo.
powershell -NoProfile -Command "Get-Content -LiteralPath (Join-Path $env:DIR 'reset.log') -Tail %1"
exit /b
