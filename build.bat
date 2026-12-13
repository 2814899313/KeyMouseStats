@echo off
rem Build script for KeyMouseWidget (uses the csc.exe bundled with Windows)
setlocal
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    exit /b 1
)

rem --verify builds an isolated executable while an older release remains running.
set "OUTPUT=KeyMouseStats.exe"
if /I "%~1"=="--verify" (
    if not exist "%~dp0artifacts\medal-verify" mkdir "%~dp0artifacts\medal-verify"
    set "OUTPUT=artifacts\medal-verify\KeyMouseStats.exe"
    goto compile
)
rem Detect if the app is already running (it locks the output file, preventing overwrite).
tasklist /FI "IMAGENAME eq KeyMouseStats.exe" 2>nul | find /I "KeyMouseStats.exe" >nul
if not errorlevel 1 (
    echo ERROR: KeyMouseStats.exe is currently running.
    echo Right-click the tray icon and choose "Quit", then run build.bat again.
    exit /b 1
)

:compile
pushd "%~dp0"

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /warnaserror+ ^
    /win32manifest:"src\V3\App\app.manifest" ^
    /win32icon:"assets\app-icon.ico" ^
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /out:"%OUTPUT%" @"tools\build\v3-sources.rsp" @"tools\build\v3-resources.rsp"

if errorlevel 1 (
    popd
    echo BUILD FAILED
    echo If the file is reported as "in use by another process", quit the running KeyMouseStats.exe and retry.
    exit /b 1
)
popd
echo BUILD OK: %OUTPUT%
endlocal



