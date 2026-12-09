@echo off
setlocal
set "TIME_INSIGHT_PREVIEW_DIR=%~dp0..\artifacts\time-insight-phase1"
if "%~1"=="" (set "TIME_INSIGHT_PHASE=after") else (set "TIME_INSIGHT_PHASE=%~1")
set "TIME_INSIGHT_PERF=1"
set "TIME_INSIGHT_STRESS=1"
call "%~dp0..\test.bat" %2
endlocal
