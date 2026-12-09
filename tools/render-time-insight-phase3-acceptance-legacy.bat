@echo off
rem Same-build A/B: Phase 2.1 legacy palette for interaction comparison only.
setlocal
set "TIME_INSIGHT_PHASE2_DIR=%~dp0..\artifacts\time-insight-phase3\legacy-acceptance"
set "TIME_INSIGHT_PHASE21_DIR=%~dp0..\artifacts\time-insight-phase3\legacy-acceptance\phase21"
set "TIME_INSIGHT_LEGACY_PALETTE=1"
set "TIME_INSIGHT_PERF=1"
set "TIME_INSIGHT_STAGES=1"
set "TIME_INSIGHT_STRESS=1"
call "%~dp0..\test.bat" TimeInsightPhase2Render
endlocal
