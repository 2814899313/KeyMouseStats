@echo off
rem True CLEAN_EDITION Phase 2 screenshot. Builds the real clean product first,
rem then compiles the Phase 2 harness with the same CLEAN_EDITION define.
setlocal
pushd "%~dp0.."
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    popd
    exit /b 1
)
set "WORK=%TEMP%\kms_time_insight_phase2_clean"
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
    /out:"%WORK%\TimeInsightPhase2Clean.exe" @"%WORK%\sources.rsp"
if errorlevel 1 goto fail
set "TIME_INSIGHT_PHASE2_DIR=%CD%\artifacts\time-insight-phase2-clean"
set "TIME_INSIGHT_PHASE=clean"
"%WORK%\TimeInsightPhase2Clean.exe"
if errorlevel 1 goto fail
if not exist "artifacts\time-insight-phase2" mkdir "artifacts\time-insight-phase2"
copy /Y "artifacts\time-insight-phase2-clean\phase2-clean-edition.png" "artifacts\time-insight-phase2\phase2-clean-edition.png" >nul
if not exist "artifacts\time-insight-phase2.1" mkdir "artifacts\time-insight-phase2.1"
copy /Y "artifacts\time-insight-phase2\phase2-clean-edition.png" "artifacts\time-insight-phase2.1\phase2.1-clean-edition.png" >nul
rmdir /s /q "artifacts\time-insight-phase2-clean"
echo PHASE2 CLEAN RENDER OK: artifacts\time-insight-phase2\phase2-clean-edition.png
popd
endlocal
exit /b 0

:fail
echo PHASE2 CLEAN RENDER FAILED
popd
endlocal
exit /b 1
