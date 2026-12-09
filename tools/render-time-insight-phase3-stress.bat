@echo off
setlocal
set "TIME_INSIGHT_PHASE3_STRESS=1"
set "TIME_INSIGHT_PHASE3_DIR=%~dp0..\artifacts\time-insight-phase3"
call "%~dp0..\test.bat" TimeInsightPhase2Render
endlocal
