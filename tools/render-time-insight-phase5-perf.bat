@echo off
setlocal
set "TIME_INSIGHT_PHASE5_PERF=1"
set "TIME_INSIGHT_PHASE5_DIR=%~dp0..\artifacts\time-insight-phase5"
call "%~dp0..\test.bat" --rebuild TimeInsightPhase2Render
endlocal
