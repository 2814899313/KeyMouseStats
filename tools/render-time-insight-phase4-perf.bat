@echo off
setlocal
set "TIME_INSIGHT_PHASE4_PERF=1"
set "TIME_INSIGHT_PHASE4_DIR=%~dp0..\artifacts\time-insight-phase4"
call "%~dp0..\test.bat" --rebuild TimeInsightPhase2Render
endlocal
