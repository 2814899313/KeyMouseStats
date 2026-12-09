@echo off
setlocal
set "TIME_INSIGHT_PREVIEW_DIR=%~dp0..\artifacts\time-insight-phase2\fullcache"
set "TIME_INSIGHT_PHASE=fullcache"
set "TIME_INSIGHT_PERF=1"
call "%~dp0..\test.bat" TimeInsightPhase1Render
if exist "%~dp0..\artifacts\time-insight-phase2\fullcache" del /q "%~dp0..\artifacts\time-insight-phase2\fullcache\*.png" 2>nul
endlocal
