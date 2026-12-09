@echo off
setlocal
for %%R in (2 3) do (
    echo === performance repetition %%R ===
    call "%~dp0render-time-insight-phase5-perf.bat"
    if errorlevel 1 exit /b 1
    copy /Y "%~dp0..\artifacts\time-insight-phase5\phase5-performance.txt" "%~dp0..\artifacts\time-insight-phase5\phase5-performance-rep%%R.txt" >nul
    copy /Y "%~dp0..\artifacts\time-insight-phase5\phase5-ab.txt" "%~dp0..\artifacts\time-insight-phase5\phase5-ab-rep%%R.txt" >nul
)
endlocal
