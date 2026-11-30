@echo off
rem Finish and compare a v3/v4 side-by-side run created by start-24h-compare.bat.
rem Usage: tools\finish-24h-compare.bat <evidence-directory>
setlocal
pushd "%~dp0.."

set "RUN=%~1"
if "%RUN%"=="" (
    echo Usage: tools\finish-24h-compare.bat ^<evidence-directory^>
    popd
    exit /b 2
)
if not exist "%RUN%\run.ini" (
    echo [compare] run.ini not found: %RUN%
    popd
    exit /b 1
)
if not exist "%RUN%\v3-start.txt" if not exist "%RUN%\v4-start.txt" (
    echo [compare] start snapshots not found: %RUN%
    popd
    exit /b 1
)

for /f "tokens=1,* delims==" %%A in ('findstr /b "day=" "%RUN%\run.ini"') do set "DAY=%%B"
set "ORACLE=src\Kms.Oracle\bin\Release\net10.0\Kms.Oracle.dll"
if not exist "%ORACLE%" (
    echo [compare] Kms.Oracle not found. Run: dotnet build KeyMouseStats.slnx -c Release
    popd
    exit /b 1
)
if not exist "%LOCALAPPDATA%\KeyMouseStats\kmstats.db" (
    echo [compare] v3 database not found.
    popd
    exit /b 1
)
if not exist "%LOCALAPPDATA%\KeyMouseStats4\kmstats.db" (
    echo [compare] v4 database not found.
    popd
    exit /b 1
)

dotnet "%ORACLE%" snapshot-day "%LOCALAPPDATA%\KeyMouseStats\kmstats.db" "%DAY%" "%RUN%\v3-end.txt"
if errorlevel 1 goto snapshot_failed
dotnet "%ORACLE%" snapshot-day "%LOCALAPPDATA%\KeyMouseStats4\kmstats.db" "%DAY%" "%RUN%\v4-end.txt"
if errorlevel 1 goto snapshot_failed
dotnet "%ORACLE%" compare-day "%RUN%\v3-start.txt" "%RUN%\v3-end.txt" "%RUN%\v4-start.txt" "%RUN%\v4-end.txt" "%RUN%\report.txt"
set "RESULT=%ERRORLEVEL%"
echo [compare] report: %RUN%\report.txt
popd
endlocal & exit /b %RESULT%

:snapshot_failed
echo [compare] failed to write the end snapshot.
popd
endlocal & exit /b 1
