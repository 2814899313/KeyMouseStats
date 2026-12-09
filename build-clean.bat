@echo off
rem Clean edition build: all features, no embedded art assets (uses the csc.exe bundled with Windows)
setlocal
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework csc.exe not found.
    exit /b 1
)

rem --verify never overwrites the release executable or stops its running process.
set "OUTPUT=KeyMouseStats.Clean.exe"
if /I "%~1"=="--verify" (
    if not exist "%~dp0artifacts\medal-verify" mkdir "%~dp0artifacts\medal-verify"
    set "OUTPUT=artifacts\medal-verify\KeyMouseStats.Clean.exe"
    goto compile
)
rem Detect if the app is already running (it locks the output file, preventing overwrite).
tasklist /FI "IMAGENAME eq KeyMouseStats.Clean.exe" 2>nul | find /I "KeyMouseStats.Clean.exe" >nul
if not errorlevel 1 (
    echo ERROR: KeyMouseStats.Clean.exe is currently running.
    echo Right-click the tray icon and choose "Quit", then run build.bat again.
    exit /b 1
)

:compile
pushd "%~dp0"
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /warnaserror+ ^
    /win32manifest:"app.manifest" ^
    /win32icon:"assets\app-icon.ico" ^
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /out:"%OUTPUT%" @"hanzi-sources.rsp" @"medal-sources.rsp" @"battery-sources.rsp" ^
    /define:CLEAN_EDITION "KeyMouseWidget.cs" "Dashboard.cs" "MouseDistance.cs" "AppActivity.cs" "AppFlow.cs" "TrendCutoff.cs" "AxisScale.cs" "AppPanel.cs" "ActivityTime.cs" "ShortcutStats.cs" "Insights.cs" "Rhythm.cs" "RhythmLayout.cs" "RhythmSubviewLayout.cs" "RhythmSemantics.cs" "InsightSemanticColors.cs" "Themes.cs" "HourlyTrend.cs" "HourProfile.cs" "ReportDesign.cs" "ReportHabits.cs" "StatisticsReport.cs" "AppTelemetry.cs" "KeyboardHeatmap.cs" "ClickHeatmap.cs" "NikkiTheme.cs" "HaloTheme.cs" "ResidentTheme.cs" "GameHud.cs" "MinecraftTheme.cs" "ReleaseAnalytics.cs" "ReleaseReport.cs" "WuxiaTheme.cs" "EuroTruckTheme.cs" "OriTheme.cs" "GujianTheme.cs" "WeeklyReview.cs" "RangeAnalysis.cs" "RangeReport.cs" "DataManagement.cs" "DataSettingsDialog.cs" "Wellbeing.cs" "WellbeingSettingsDialog.cs" "FocusMonitor.cs" "FocusBreak.cs" "FocusPillForm.cs" "FocusBreakToast.cs" "PeripheralWear.cs" "PeripheralMouseWear.cs" "KeyboardDeviceIdentity.cs" "MouseDeviceIdentity.cs" "PeripheralHealthView.cs" "ClickScreenIdentity.cs" "StorageUsage.cs" "Version.cs" "Motion.cs" "KeyPalette.cs" "PressDuration.cs" "PressReport.cs" "HoldTrendReport.cs" "RimeLog.cs" "TextPanel.cs" "AutoStart.cs" "DailyReport.cs" "DailyReportPanel.cs" "DailyReportPoster.cs" "PeriodReport.cs" "PeriodPoster.cs" "AssemblyInfo.cs" "StatsStore.cs" "NativeBoot.cs" "KmsDb.cs" "UnixTime.cs" "KmsSchema.cs" "EventRing.cs" "DbWriter.cs" "V2Migrator.cs" "CategoryService.cs" "SampleData.cs" "LayoutFrame.cs" "FlowAnalyzer.cs" "ContextCost.cs" "TimelineWindow.cs" "PrivacyMask.cs" "ShellNotification.cs" "AutomationTrigger.cs" "TimelineDrag.cs" "FlowBoard.cs" "InsightsFlow.cs" "KmsPackage.cs" "BattleReport.cs" "DailyReportBattle.cs" "KmsUi.cs" "LayoutFlow.cs" "UiPrimitives.cs" "ChipLedger.cs" "CustomTheme.cs" "IconPack.cs" "SkinPrompt.cs" "CustomThemeDialog.cs" "StatsTimeRangeResolver.cs" "RetentionService.cs" "ThemedContextMenuRenderer.cs" "PreferencesCenter.cs"

if errorlevel 1 (
    popd
    echo BUILD FAILED
    echo If the file is reported as "in use by another process", quit the running KeyMouseStats.Clean.exe and retry.
    exit /b 1
)
popd
echo BUILD OK: %OUTPUT%
endlocal
