@echo off
setlocal
title Model Probe
cd /d "%~dp0"

where node >nul 2>nul
if errorlevel 1 (
  echo [ERROR] Node.js 18 or newer is required.
  echo Download: https://nodejs.org/
  pause
  exit /b 1
)

node server.js --open
if errorlevel 1 pause
endlocal
