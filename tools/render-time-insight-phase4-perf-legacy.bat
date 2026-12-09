@echo off
setlocal
set "TIME_INSIGHT_PHASE4_PERF=1"
set "TIME_INSIGHT_LEGACY_SUBVIEW=1"
set "TIME_INSIGHT_PHASE4_DIR=%~dp0..\artifacts\time-insight-phase4\perf-legacy"
call "%~dp0..\test.bat" TimeInsightPhase2Render
endlocal
