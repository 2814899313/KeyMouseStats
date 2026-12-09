@echo off
setlocal
set "TIME_INSIGHT_PHASE2_DIR=%~dp0..\artifacts\time-insight-phase2"
set "TIME_INSIGHT_PERF=1"
set "TIME_INSIGHT_STAGES=1"
set "TIME_INSIGHT_STRESS=1"
call "%~dp0..\test.bat" TimeInsightPhase2Render
endlocal
