@echo off
rem Builds DscReset.exe with the C# compiler that ships with Windows (.NET Framework 4).
rem Option /q: do not wait for a key at the end.
setlocal
set "RESULT=0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /out:"%~dp0DscReset.exe" "%~dp0DscReset.cs"
if errorlevel 1 set "RESULT=1"
if "%RESULT%"=="0" (echo Built DscReset.exe) else (echo Build failed.)
if not "%~1"=="/q" pause
exit /b %RESULT%
