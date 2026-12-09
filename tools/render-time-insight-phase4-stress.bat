@echo off
setlocal
set "TIME_INSIGHT_PHASE3_STRESS=1"
set "TIME_INSIGHT_PHASE3_DIR=%~dp0..\artifacts\time-insight-phase4"
call "%~dp0..\test.bat" TimeInsightPhase2Render
if exist "%~dp0..\artifacts\time-insight-phase4\phase3-stress.txt" (
    copy /Y "%~dp0..\artifacts\time-insight-phase4\phase3-stress.txt" "%~dp0..\artifacts\time-insight-phase4\phase4-stress.txt" >nul
)
endlocal
