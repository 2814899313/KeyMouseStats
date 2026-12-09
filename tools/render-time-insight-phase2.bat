@echo off
setlocal
set "TIME_INSIGHT_PHASE2_DIR=%~dp0..\artifacts\time-insight-phase2"
call "%~dp0..\test.bat" %*
endlocal
