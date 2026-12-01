@echo off
rem Start a 24h v3/v4 side-by-side count comparison.
rem Usage: tools\start-24h-compare.bat [evidence-directory]
rem Stop: close both tray icons normally; do not kill while saving.
setlocal
pushd "%~dp0.."

if not exist "KeyMouseStats.exe" (
    echo [compare] v3 KeyMouseStats.exe not found. Run build.bat first.
    popd
    exit /b 1
)
set "V4=artifacts\publish-v4\Kms.App.exe"
if not exist "%V4%" set "V4=artifacts\publish-next\Kms.App.exe"
if not exist "%V4%" (
    echo [compare] v4 exe not found. Run publish-v4.bat or publish-dual.bat.
    popd
    exit /b 1
)

set "ORACLE=src\Kms.Oracle\bin\Release\net10.0\Kms.Oracle.dll"
if not exist "%ORACLE%" (
    echo [compare] Kms.Oracle not found. Run: dotnet build KeyMouseStats.slnx -c Release
    popd
    exit /b 1
)

for /f %%D in ('powershell -NoProfile -Command "(Get-Date).ToString('yyyy-MM-dd')"') do set "DAY=%%D"
set "RUN=%~1"
if "%RUN%"=="" set "RUN=%TEMP%\kms-v3-v4-compare-%DAY%-%RANDOM%"
if not exist "%RUN%" mkdir "%RUN%"
if errorlevel 1 (
    echo [compare] cannot create evidence directory: %RUN%
    popd
    exit /b 1
)

echo [compare] start v3
start "" "KeyMouseStats.exe"
timeout /t 2 /nobreak >nul
echo [compare] start v4
start "" "%V4%"

timeout /t 3 /nobreak >nul
if not exist "%LOCALAPPDATA%\KeyMouseStats\kmstats.db" (
    echo [compare] v3 database not found: %LOCALAPPDATA%\KeyMouseStats\kmstats.db
    echo [compare] keep both programs running, then snapshot manually after the database appears.
    popd
    exit /b 1
)
if not exist "%LOCALAPPDATA%\KeyMouseStats4\kmstats.db" (
    echo [compare] v4 database not found: %LOCALAPPDATA%\KeyMouseStats4\kmstats.db
    echo [compare] keep both programs running, then snapshot manually after the database appears.
    popd
    exit /b 1
)

dotnet "%ORACLE%" snapshot-day "%LOCALAPPDATA%\KeyMouseStats\kmstats.db" "%DAY%" "%RUN%\v3-start.txt"
if errorlevel 1 goto snapshot_failed
dotnet "%ORACLE%" snapshot-day "%LOCALAPPDATA%\KeyMouseStats4\kmstats.db" "%DAY%" "%RUN%\v4-start.txt"
if errorlevel 1 goto snapshot_failed
>"%RUN%\run.ini" echo day=%DAY%& echo v3_db=%LOCALAPPDATA%\KeyMouseStats\kmstats.db>>"%RUN%\run.ini"& echo v4_db=%LOCALAPPDATA%\KeyMouseStats4\kmstats.db>>"%RUN%\run.ini"

echo [compare] started. Evidence directory: %RUN%
echo [compare] Keep both running for at least 24h.
echo [compare] Then close both programs normally and run:
echo [compare]   tools\finish-24h-compare.bat "%RUN%"
popd
endlocal
exit /b 0

:snapshot_failed
echo [compare] failed to write the start snapshot; both programs are still running.
popd
endlocal
exit /b 1
