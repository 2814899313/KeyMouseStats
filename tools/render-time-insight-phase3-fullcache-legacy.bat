@echo off
rem Same-build A/B: Phase 2.1 legacy palette, used only for root-cause comparison.
setlocal
set "TIME_INSIGHT_PREVIEW_DIR=%~dp0..\artifacts\time-insight-phase3\fullcache-legacy"
set "TIME_INSIGHT_PHASE=legacy"
set "TIME_INSIGHT_PERF=1"
set "TIME_INSIGHT_LEGACY_PALETTE=1"
call "%~dp0..\test.bat" TimeInsightPhase1Render
endlocal
