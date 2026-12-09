@echo off
setlocal
set "TIME_INSIGHT_PHASE3=1"
set "TIME_INSIGHT_PHASE3_DIR=%~dp0..\artifacts\time-insight-phase3"
call "%~dp0..\test.bat" --rebuild TimeInsightPhase2Render
endlocal
