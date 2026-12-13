<#
.SYNOPSIS
Build and check V3 in a new, disposable source copy; never launch the product EXE.
.DESCRIPTION
Default: build.bat --verify, build-clean.bat --verify, test.bat --logic-only --rebuild.
Optional render checks and informational benchmarks use the same isolated test copy.
Every run keeps logs, source hashes, summary.json and unfilled desktop acceptance records.
Requires Windows PowerShell 5.1+ and the Windows .NET Framework C# compiler.
.PARAMETER OutputDirectory
New run directory (must not exist). Default: LOCALAPPDATA\Temp\opencode\kms-v3-preflight-<id>.
Repository output is allowed only below artifacts\v3-preflight. Existing runs are never reused.
.PARAMETER IncludeRender
Also run test.bat Render (offscreen rendering; requires a usable Windows desktop).
.PARAMETER IncludeBenchmarks
Compile and run ThemePerf, PerfBaselineBench and its --fullscreen replay, checking their exit codes.
Timings are informational and do not constitute a performance budget or desktop acceptance pass.
.PARAMETER PrepareOnly
Prepare the isolated test copy and records without compiling or running any checks.
.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File tools\v3-preflight.ps1
.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File tools\v3-preflight.ps1 -IncludeRender -IncludeBenchmarks
.NOTES
Exit codes: 0 requested work completed; 2 preparation/isolation/dependency failure;
10 standard build; 11 clean build; 20 logic; 30 render; 40 benchmark; 50 compiler diagnostics.
PowerShell parameter binding errors use its own nonzero exit code before records can be created.
Exit 0 never approves the manual acceptance items. No soak or input injection is invoked.
#>
[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [switch]$IncludeRender,
    [switch]$IncludeBenchmarks,
    [switch]$PrepareOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exitCode = 2
$report = $null
$savedEnvironment = @{}
$locationPushed = $false
$runDirectoryCreated = $false

function Test-WithinPath([string]$Path, [string]$Parent) {
    $prefix = $Parent.TrimEnd('\', '/')
    return $Path.Equals($prefix, [StringComparison]::OrdinalIgnoreCase) -or
        $Path.StartsWith($prefix + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-NoReparsePoint([string]$Path) {
    $candidate = $Path
    while ($candidate) {
        if (Test-Path -LiteralPath $candidate) {
            $item = Get-Item -LiteralPath $candidate -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a linked/junction path: $candidate"
            }
        }
        $candidate = Split-Path -Parent $candidate
    }
}

function Write-Utf8([string]$Path, [string]$Text) {
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($true))
}

function Save-Report {
    $report.updatedUtc = [DateTime]::UtcNow.ToString('o')
    Write-Utf8 (Join-Path $OutputDirectory 'summary.json') ($report | ConvertTo-Json -Depth 8)
}

function Set-RunEnvironment([string]$Name, [AllowNull()][string]$Value) {
    if (-not $savedEnvironment.ContainsKey($Name)) {
        $savedEnvironment[$Name] = [Environment]::GetEnvironmentVariable($Name, 'Process')
    }
    [Environment]::SetEnvironmentVariable($Name, $Value, 'Process')
}

function Invoke-Check([string]$Name, [int]$FailureCode, [string]$File, [string[]]$Arguments) {
    $script:exitCode = $FailureCode
    $phase = switch ($FailureCode) { 20 { 'logic' }; 30 { 'render' }; 40 { 'benchmarks' } }
    if ($phase) { $report[$phase] = 'RUNNING' }
    $log = Join-Path $OutputDirectory ('logs\' + $Name + '.log')
    $step = [ordered]@{
        name = $Name; status = 'RUNNING'; file = $File; arguments = $Arguments
        startedUtc = [DateTime]::UtcNow.ToString('o'); finishedUtc = $null
        exitCode = $null; log = $log
    }
    $report.steps += $step
    Save-Report
    Write-Output ("[{0}] {1} {2}" -f $Name, $File, ($Arguments -join ' '))
    # Write native output directly to disk. A PowerShell native-output pipeline can
    # keep waiting for EOF after test.bat's parallel compiler processes have exited.
    # Pass values through the child environment, quoted with delayed expansion off;
    # no user path is interpolated as batch syntax and CALL never reparses it.
    $runner = Join-Path $work 'v3-preflight-step.cmd'
    $argumentTokens = for ($index = 0; $index -lt $Arguments.Count; $index++) {
        '"%V3_PREFLIGHT_ARG_' + $index + '%"'
    }
    $commandLine = if ($File -eq $cmd) {
        # The batch commands below are fixed script literals. Avoid a second cmd
        # parser around /c, which has special handling for an initial quote.
        $Arguments[2] + ' >"%V3_PREFLIGHT_LOG%" 2>&1'
    }
    else { '"%V3_PREFLIGHT_EXECUTABLE%" ' + ($argumentTokens -join ' ') + ' >"%V3_PREFLIGHT_LOG%" 2>&1' }
    [IO.File]::WriteAllLines($runner, @('@echo off', 'setlocal DisableDelayedExpansion', $commandLine,
        'exit /b %errorlevel%'), [Text.Encoding]::ASCII)
    $process = [Diagnostics.Process]::new()
    $process.StartInfo.FileName = $cmd
    $process.StartInfo.Arguments = '/d /c v3-preflight-step.cmd'
    $process.StartInfo.WorkingDirectory = $work
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.EnvironmentVariables['V3_PREFLIGHT_EXECUTABLE'] = $File
    $process.StartInfo.EnvironmentVariables['V3_PREFLIGHT_LOG'] = $log
    for ($index = 0; $index -lt $Arguments.Count; $index++) {
        $process.StartInfo.EnvironmentVariables['V3_PREFLIGHT_ARG_' + $index] = $Arguments[$index]
    }
    try {
        if (-not $process.Start()) { throw "Cannot start $Name" }
        $process.WaitForExit()
        $nativeExitCode = $process.ExitCode
    }
    finally { $process.Dispose() }
    Get-Content -LiteralPath $log -Encoding Oem | Out-Host
    $step.exitCode = $nativeExitCode
    $step.finishedUtc = [DateTime]::UtcNow.ToString('o')
    $step.status = if ($nativeExitCode -eq 0) { 'PASS' } else { 'FAIL' }
    if ($phase) { $report[$phase] = $step.status }
    Save-Report
    if ($nativeExitCode -ne 0) { throw "$Name failed (process exit $nativeExitCode). See $log" }
}

try {
    if ($PSVersionTable.PSVersion -lt [Version]'5.1' -or $env:OS -ne 'Windows_NT') {
        throw 'Windows PowerShell 5.1+ on Windows is required.'
    }
    if ($PrepareOnly -and ($IncludeRender -or $IncludeBenchmarks)) {
        throw 'PrepareOnly cannot be combined with IncludeRender or IncludeBenchmarks.'
    }
    $runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
        $OutputDirectory = Join-Path $env:LOCALAPPDATA ('Temp\opencode\kms-v3-preflight-' + $runId)
    }
    $OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
    if (Test-Path -LiteralPath $OutputDirectory) { throw "OutputDirectory already exists: $OutputDirectory" }
    if ((Test-WithinPath $OutputDirectory $root) -and
        -not (Test-WithinPath $OutputDirectory (Join-Path $root 'artifacts\v3-preflight'))) {
        throw 'Repository output must be below artifacts\v3-preflight.'
    }
    foreach ($personalRoot in @(
        [Environment]::GetFolderPath('ApplicationData'),
        [Environment]::GetFolderPath('Desktop'),
        (Join-Path $env:LOCALAPPDATA 'KeyMouseStats'),
        (Join-Path $env:LOCALAPPDATA 'Rime')
    )) {
        if ($personalRoot -and (Test-WithinPath $OutputDirectory $personalRoot)) {
            throw "OutputDirectory must be outside user data: $personalRoot"
        }
    }
    Assert-NoReparsePoint $OutputDirectory
    foreach ($required in @('build.bat', 'build-clean.bat', 'test.bat', 'src\V3\App\KeyMouseWidget.cs',
        'src\V3\Storage\NativeBoot.cs', 'src\V3\Storage\RimeLog.cs', 'src\V3\App\app.manifest',
        'tools\build\v3-sources.rsp', 'tools\build\v3-resources.rsp',
        'assets', 'tests\PersistenceGuardTests.cs', 'tests\TestProcessRunner.cs',
        'docs\planning\v3-real-environment-record.md')) {
        if (-not (Test-Path -LiteralPath (Join-Path $root $required))) { throw "Missing source input: $required" }
    }
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) {
        $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework csc.exe not found.' }
    $cmd = (Get-Command cmd.exe -CommandType Application -ErrorAction Stop).Source
    $work = Join-Path $OutputDirectory 'source'
    $temp = Join-Path $OutputDirectory 'temp'
    $preview = Join-Path $OutputDirectory 'previews'
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
    $runDirectoryCreated = $true
    foreach ($directory in @($work, $temp, $preview, (Join-Path $OutputDirectory 'logs'),
        (Join-Path $OutputDirectory 'evidence'), (Join-Path $work 'tests'))) {
        New-Item -ItemType Directory -Path $directory | Out-Null
    }
    $report = [ordered]@{
        schemaVersion = 1; runId = $runId; status = 'RUNNING'; exitCode = $null
        startedUtc = [DateTime]::UtcNow.ToString('o'); updatedUtc = $null; finishedUtc = $null
        sourceRoot = $root; outputDirectory = $OutputDirectory; sourceCommit = 'unknown'
        sourceChanges = @(); powershellVersion = $PSVersionTable.PSVersion.ToString()
        osVersion = [Environment]::OSVersion.VersionString; process64Bit = [Environment]::Is64BitProcess
        processorCount = [Environment]::ProcessorCount; compiler = $compiler
        compilerVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($compiler).FileVersion
        requested = @{ prepareOnly = [bool]$PrepareOnly; render = [bool]$IncludeRender; benchmarks = [bool]$IncludeBenchmarks }
        logic = 'NOT RUN'; render = 'NOT RUN'; benchmarks = 'NOT RUN'; manualAcceptance = 'NOT RUN'
        steps = @(); error = $null
        note = 'Original-source build EXEs are never launched. Tests use redirected source copies. Manual acceptance remains separate.'
    }
    Save-Report
    Write-Output ('V3 preflight output: ' + $OutputDirectory)
    $git = Get-Command git.exe -CommandType Application -ErrorAction SilentlyContinue
    if ($git) {
        $previousPreference = $ErrorActionPreference
        try {
            $ErrorActionPreference = 'Continue'
            $revision = & $git.Source -C $root rev-parse HEAD 2>$null
            if ($LASTEXITCODE -eq 0) {
                $report.sourceCommit = [string]$revision
                $report.sourceChanges = @(& $git.Source -C $root status --short 2>$null)
            }
        }
        finally { $ErrorActionPreference = $previousPreference }
    }

    # Whitelist V3 source/build inputs and repository assets, not EXEs, V4, user
    # archives, previews, fixture caches or existing artifacts. Copy working files,
    # including uncommitted edits, rather than silently testing a clean Git revision.
    $inputs = @(Get-ChildItem -LiteralPath $root -File -Filter '*.bat')
    $inputs += @(Get-ChildItem -LiteralPath (Join-Path $root 'src\V3') -Recurse -File | Where-Object {
        $_.Extension -in @('.cs', '.manifest')
    })
    $inputs += @(Get-ChildItem -LiteralPath (Join-Path $root 'tools\build') -File -Filter '*.rsp')
    $assetRoot = Join-Path $root 'assets'
    Assert-NoReparsePoint $assetRoot
    $assetItems = @(Get-ChildItem -LiteralPath $assetRoot -Recurse -Force)
    if (@($assetItems | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) {
        throw 'Linked assets are not allowed in the validation copy.'
    }
    $inputs += @($assetItems | Where-Object { -not $_.PSIsContainer })
    $testRoot = Join-Path $root 'tests'
    Assert-NoReparsePoint $testRoot
    $inputs += @(Get-ChildItem -LiteralPath $testRoot -File -Filter '*.cs')
    $manifest = foreach ($inputFile in ($inputs | Sort-Object FullName)) {
        Assert-NoReparsePoint $inputFile.FullName
        $relative = $inputFile.FullName.Substring($root.Length + 1)
        $destination = Join-Path $work $relative
        [IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
        Copy-Item -LiteralPath $inputFile.FullName -Destination $destination
        [pscustomobject]@{
            path = $relative; sha256 = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
            bytes = $inputFile.Length
        }
    }
    $manifest | Export-Csv -LiteralPath (Join-Path $OutputDirectory 'source-manifest.csv') -NoTypeInformation -Encoding UTF8
    Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $OutputDirectory 'v3-preflight.ps1')
    $record = [IO.File]::ReadAllText((Join-Path $root 'docs\planning\v3-real-environment-record.md'), [Text.Encoding]::UTF8)
    $record = $record.Replace('__RUN_ID__', $runId).Replace('__SOURCE_COMMIT__', $report.sourceCommit)
    $record = $record.Replace('__OUTPUT_DIRECTORY__', $OutputDirectory)
    Write-Utf8 (Join-Path $OutputDirectory 'manual-record.md') $record
    $manualCases = @(
        @('DPI-100', '100% / 96 DPI'), @('DPI-125', '125% / 120 DPI'),
        @('DPI-150', '150% / 144 DPI'), @('DPI-200', '200% / 192 DPI'),
        @('NARROW-53W', '911x485 logical pixels / 53-week calendar'),
        @('MONITOR-MIXED', 'Mixed DPI / cross-screen / negative coordinates'),
        @('SNAP-FULLSCREEN', 'Maximize / fullscreen / Aero Snap / restore'),
        @('DISPLAY-CHANGE', 'Reconnect display / change primary display / resume'),
        @('KEYBOARD', 'Keyboard navigation / focus / tooltip hit targets'),
        @('SOAK-IDLE-30', '30 minutes idle in background'),
        @('SOAK-INPUT-30', '30 minutes controlled continuous input'),
        @('SOAK-MIXED-120', '120 minutes mixed interaction'),
        @('FULL-CLEAN', 'Standard vs clean: 5 minutes idle + 5 minutes interaction each'),
        @('DST-MIDNIGHT', 'VM-only DST / midnight / persistence roundtrip')
    )
    $manualCases | ForEach-Object {
        [pscustomobject]@{
            caseId = $_[0]; scenario = $_[1]; edition = ''; status = 'NOT RUN'; tester = ''
            startedUtc = ''; finishedUtc = ''; environmentId = ''; evidence = ''; notes = ''
        }
    } | Export-Csv -LiteralPath (Join-Path $OutputDirectory 'manual-checks.csv') -NoTypeInformation -Encoding UTF8

    # Clear inherited experiment switches, so a render invocation cannot silently
    # become an old stress run, legacy palette comparison or write to another run.
    foreach ($variable in @(Get-ChildItem Env: | Where-Object { $_.Name -match '^(TIME_INSIGHT_|CLICKHEAT_|KMS_TEST_)' })) {
        Set-RunEnvironment $variable.Name $null
    }
    Set-RunEnvironment 'TEMP' $temp
    Set-RunEnvironment 'TMP' $temp
    foreach ($leaf in @('Roaming', 'Local', 'Desktop')) {
        [IO.Directory]::CreateDirectory((Join-Path $temp ('v3-preflight-profile\' + $leaf))) | Out-Null
    }
    Set-RunEnvironment 'APPDATA' (Join-Path $temp 'v3-preflight-profile\Roaming')
    Set-RunEnvironment 'LOCALAPPDATA' (Join-Path $temp 'v3-preflight-profile\Local')
    foreach ($name in @('CLICKHEAT_PREVIEW_DIR', 'TIME_INSIGHT_PREVIEW_DIR', 'TIME_INSIGHT_PHASE21_DIR',
        'TIME_INSIGHT_PHASE2_DIR', 'TIME_INSIGHT_PHASE3_DIR', 'TIME_INSIGHT_PHASE4_DIR', 'TIME_INSIGHT_PHASE5_DIR')) {
        Set-RunEnvironment $name $preview
    }
    Push-Location $work
    $locationPushed = $true
    if (-not $PrepareOnly) {
        Invoke-Check 'build-verify' 10 $cmd @('/d', '/c', 'build.bat --verify')
        Invoke-Check 'build-clean-verify' 11 $cmd @('/d', '/c', 'build-clean.bat --verify')
        $exitCode = 2
        # DbBootTests checks the clean assembly at the source root. This copy is
        # inspected as bytes only, never started; keep the gate from silently skipping.
        Copy-Item -LiteralPath (Join-Path $work 'artifacts\medal-verify\KeyMouseStats.Clean.exe') -Destination $work
        Get-ChildItem -LiteralPath (Join-Path $work 'artifacts\medal-verify') -File -Filter '*.exe' |
            Get-FileHash -Algorithm SHA256 |
            Export-Csv -LiteralPath (Join-Path $OutputDirectory 'build-sha256.csv') -NoTypeInformation -Encoding UTF8
    }

    $exitCode = 2
    # GetFolderPath uses Windows known folders, so changing APPDATA alone is not
    # isolation. Replace only personal-folder lookups in the disposable test copy
    # (including PersistenceGuardTests' expected default). _redirected stays false.
    # Production builds above use unmodified source. No repository C# is written.
    $folderPattern = 'Environment\.GetFolderPath\(\s*Environment\.SpecialFolder\.(ApplicationData|LocalApplicationData|Desktop|DesktopDirectory)\s*\)'
    $patches = @(foreach ($sourceFile in @(Get-ChildItem -LiteralPath (Join-Path $work 'src\V3') -Recurse -File -Filter '*.cs') +
        @(Get-ChildItem -LiteralPath (Join-Path $work 'tests') -File -Filter '*.cs')) {
        $text = [IO.File]::ReadAllText($sourceFile.FullName)
        $matchCount = [regex]::Matches($text, $folderPattern).Count
        if ($matchCount -eq 0) { continue }
        $isolated = [regex]::Replace($text, $folderPattern, [Text.RegularExpressions.MatchEvaluator]{
            param($match)
            $leaf = switch ($match.Groups[1].Value) {
                'ApplicationData' { 'Roaming' }
                'LocalApplicationData' { 'Local' }
                default { 'Desktop' }
            }
            'System.IO.Path.Combine(System.IO.Path.GetTempPath(), "v3-preflight-profile", "' + $leaf + '")'
        })
        Write-Utf8 $sourceFile.FullName $isolated
        [pscustomobject]@{
            path = $sourceFile.FullName.Substring($work.Length + 1); replacements = $matchCount
            sha256 = (Get-FileHash -LiteralPath $sourceFile.FullName -Algorithm SHA256).Hash
        }
    })
    foreach ($critical in @('src\V3\App\KeyMouseWidget.cs', 'src\V3\Storage\NativeBoot.cs',
        'src\V3\Storage\RimeLog.cs', 'tests\PersistenceGuardTests.cs')) {
        if ($critical -notin @($patches | ForEach-Object { $_.path })) {
            throw "Isolation lookup changed in $critical; refusing to run tests. Review the preflight isolation rule."
        }
    }
    $patches | Export-Csv -LiteralPath (Join-Path $OutputDirectory 'sandbox-changes.csv') -NoTypeInformation -Encoding UTF8
    $cache = Join-Path $temp 'kms_test_cache'
    if ($PrepareOnly) {
        $report.status = 'PREPARED'
    }
    else {
        Invoke-Check 'logic-only' 20 $cmd @('/d', '/c', 'test.bat --logic-only --rebuild')
        $report.logic = 'PASS'
        if ($IncludeRender) {
            Invoke-Check 'render' 30 $cmd @('/d', '/c', 'test.bat Render')
            $report.render = 'PASS'
        }
        if ($IncludeBenchmarks) {
            foreach ($bench in @('ThemePerf', 'PerfBaselineBench')) {
                $exe = Join-Path $cache ($bench + '.exe')
                $compileArguments = @('/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/warn:4', '/warnaserror+',
                    ('/main:' + $bench), ('/out:' + $exe), '/r:System.dll', '/r:System.Drawing.dll',
                    '/r:System.Windows.Forms.dll', ('/r:' + (Join-Path $cache 'kms_test_core.dll')),
                    'tests\TestDiagnostics.cs', ('tests\' + $bench + '.cs'))
                Invoke-Check ('compile-' + $bench) 40 $compiler $compileArguments
                Invoke-Check $bench 40 (Join-Path $cache 'kms_test_runner.exe') @($exe, '180')
            }
            Invoke-Check 'fullscreen-replay' 40 (Join-Path $cache 'kms_test_runner.exe') @((Join-Path $cache 'PerfBaselineBench.exe'), '180', '--fullscreen')
            $report.benchmarks = 'COMPLETED (informational)'
        }
        $exitCode = 50
        $logs = @(Get-ChildItem -LiteralPath (Join-Path $OutputDirectory 'logs') -File -Filter '*.log') +
            @(Get-ChildItem -LiteralPath $cache -File -Filter '*.compile.log')
        $diagnostics = @($logs | Select-String -Pattern '\b(warning|error) CS[0-9]+')
        if ($diagnostics.Count -gt 0) {
            $diagnostics | Out-String | Set-Content -LiteralPath (Join-Path $OutputDirectory 'logs\compiler-diagnostics.txt') -Encoding UTF8
            throw 'C# compiler diagnostics must be zero. See logs\compiler-diagnostics.txt.'
        }
        $report.status = 'PASS'
    }
    $exitCode = 0
}
catch {
    if ($report) { $report.status = 'FAIL'; $report.error = $_.Exception.Message }
    Write-Host ('V3 preflight failed: ' + $_.Exception.Message) -ForegroundColor Red
}
finally {
    if ($locationPushed) { Pop-Location }
    foreach ($name in $savedEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process')
    }
    if ($report -and $runDirectoryCreated) {
        $report.exitCode = $exitCode
        $report.finishedUtc = [DateTime]::UtcNow.ToString('o')
        Save-Report
        Write-Output ("Result: {0}; exit={1}; manual acceptance=NOT RUN" -f $report.status, $exitCode)
        Write-Output ('Evidence and manual record: ' + $OutputDirectory)
    }
}
exit $exitCode
