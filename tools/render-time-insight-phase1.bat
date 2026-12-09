@echo off
setlocal
set "TIME_INSIGHT_PREVIEW_DIR=%~dp0..\artifacts\time-insight-phase1"
set "CLICKHEAT_PREVIEW_DIR=%~dp0..\artifacts\time-insight-phase1\regression"
if "%~1"=="" (set "TIME_INSIGHT_PHASE=after") else (set "TIME_INSIGHT_PHASE=%~1")
call "%~dp0..\test.bat" %2
endlocal
