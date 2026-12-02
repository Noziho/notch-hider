@echo off
rem Builds NotchHider.exe from NotchHider.cs with the C# compiler included in Windows.
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo C# compiler not found: %CSC%
    echo Install .NET Framework 4.8, then try again.
    set "RESULT=1"
    goto end
)

rem A running copy would lock the file.
if exist NotchHider.exe start "" /wait "%~dp0NotchHider.exe" --stop

"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:NotchHider.ico /r:System.Drawing.dll /out:NotchHider.exe NotchHider.cs
set "RESULT=%ERRORLEVEL%"
if "%RESULT%"=="0" (echo OK: NotchHider.exe) else (echo Build failed.)

:end
if /i not "%~1"=="--no-pause" pause
exit /b %RESULT%
