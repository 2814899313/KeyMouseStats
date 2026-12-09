@echo off
@echo off
rem True CLEAN_EDITION Phase 4 screenshots.
setlocal
pushd "%~dp0.."
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    popd
    exit /b 1
)
set "WORK=%TEMP%\kms_time_insight_phase4_clean"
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
    /out:"%WORK%\TimeInsightPhase4Clean.exe" @"%WORK%\sources.rsp"
if errorlevel 1 goto fail
set "TIME_INSIGHT_PHASE4=1"
set "TIME_INSIGHT_PHASE4_DIR=%CD%\artifacts\time-insight-phase4"
"%WORK%\TimeInsightPhase4Clean.exe"
if errorlevel 1 goto fail
echo PHASE4 CLEAN RENDER OK: artifacts\time-insight-phase4\phase4-clean-hours.png
popd
endlocal
exit /b 0

:fail
echo PHASE4 CLEAN RENDER FAILED
popd
endlocal
exit /b 1
