@echo off
rem Clean edition build: all features, no embedded art assets (uses the csc.exe bundled with Windows)
setlocal
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    exit /b 1
)

rem --verify never overwrites the release executable or stops its running process.
set "OUTPUT=KeyMouseStats.Clean.exe"
if /I "%~1"=="--verify" (
    if not exist "%~dp0artifacts\medal-verify" mkdir "%~dp0artifacts\medal-verify"
    set "OUTPUT=artifacts\medal-verify\KeyMouseStats.Clean.exe"
    goto compile
)
rem Detect if the app is already running (it locks the output file, preventing overwrite).
tasklist /FI "IMAGENAME eq KeyMouseStats.Clean.exe" 2>nul | find /I "KeyMouseStats.Clean.exe" >nul
if not errorlevel 1 (
    echo ERROR: KeyMouseStats.Clean.exe is currently running.
    echo Right-click the tray icon and choose "Quit", then run build.bat again.
    exit /b 1
)

:compile
pushd "%~dp0"
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /warnaserror+ ^
    /win32manifest:"src\V3\App\app.manifest" ^
    /win32icon:"assets\app-icon.ico" ^
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /out:"%OUTPUT%" /define:CLEAN_EDITION @"tools\build\v3-sources.rsp"

if errorlevel 1 (
    popd
    echo BUILD FAILED
    echo If the file is reported as "in use by another process", quit the running KeyMouseStats.Clean.exe and retry.
    exit /b 1
)
popd
echo BUILD OK: %OUTPUT%
endlocal
