@echo off
rem True CLEAN_EDITION Phase 3 screenshot. Builds the real clean product first,
rem then compiles the shared render harness with the same CLEAN_EDITION define.
setlocal
pushd "%~dp0.."
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    popd
    exit /b 1
)
set "WORK=%TEMP%\kms_time_insight_phase3_clean"
if exist "%WORK%" rmdir /s /q "%WORK%"
mkdir "%WORK%"
> "%WORK%\sources.rsp" (
    for %%F in (*.cs) do echo "%%F"
    echo "tests\TimeInsightPhase2Render.cs"
)
call build-clean.bat --verify
if errorlevel 1 goto fail
"%CSC%" /nologo /target:exe /platform:anycpu /optimize+ /warn:4 /warnaserror+ ^
    /define:CLEAN_EDITION /main:TimeInsightPhase2Render ^
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /out:"%WORK%\TimeInsightPhase3Clean.exe" @"%WORK%\sources.rsp"
if errorlevel 1 goto fail
set "TIME_INSIGHT_PHASE3=1"
set "TIME_INSIGHT_PHASE3_DIR=%CD%\artifacts\time-insight-phase3"
"%WORK%\TimeInsightPhase3Clean.exe"
if errorlevel 1 goto fail
echo PHASE3 CLEAN RENDER OK: artifacts\time-insight-phase3\phase3-clean-edition.png
popd
endlocal
exit /b 0

:fail
echo PHASE3 CLEAN RENDER FAILED
popd
endlocal
exit /b 1
