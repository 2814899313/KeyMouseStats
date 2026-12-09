@echo off
rem True clean-edition acceptance render:
rem   1) build-clean.bat --verify must pass;
rem   2) the same clean source path is compiled with CLEAN_EDITION for the offscreen harness;
rem   3) clean-midnight-1600x954.png is produced by that binary, not by the standard build.
setlocal
pushd "%~dp0.."
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    popd
    exit /b 1
)
set "WORK=%TEMP%\kms_time_insight_clean"
if exist "%WORK%" rmdir /s /q "%WORK%"
mkdir "%WORK%"
> "%WORK%\sources.rsp" (
    for %%F in (*.cs) do echo "%%F"
    echo "tests\TimeInsightPhase1Render.cs"
)
call build-clean.bat --verify
if errorlevel 1 goto fail
"%CSC%" /nologo /target:exe /platform:anycpu /optimize+ /warn:4 /warnaserror+ ^
    /define:CLEAN_EDITION /main:TimeInsightPhase1Render ^
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /out:"%WORK%\TimeInsightCleanRender.exe" @"%WORK%\sources.rsp"
if errorlevel 1 goto fail
set "TIME_INSIGHT_PREVIEW_DIR=%CD%\artifacts\time-insight-phase1"
set "TIME_INSIGHT_PHASE=clean"
"%WORK%\TimeInsightCleanRender.exe"
if errorlevel 1 goto fail
copy /Y "artifacts\time-insight-phase1\clean-midnight-1600x954.png" "artifacts\time-insight-phase1\clean-flow-clean-edition.png" >nul
echo CLEAN RENDER OK: artifacts\time-insight-phase1\clean-midnight-1600x954.png
popd
endlocal
exit /b 0

:fail
echo CLEAN RENDER FAILED
popd
endlocal
exit /b 1
