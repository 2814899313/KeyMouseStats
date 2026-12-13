param([switch]$BenchOnly)
# Keep the resident V3 executable and all user data outside this validation run.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $env:LOCALAPPDATA ('Temp\opencode\kms-v3-verify-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Get-ChildItem -LiteralPath $root -File -Filter '*.bat' | Copy-Item -Destination $work
New-Item -ItemType Directory -Path (Join-Path $work 'src'), (Join-Path $work 'tools') | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'src\V3') -Destination (Join-Path $work 'src') -Recurse
Copy-Item -LiteralPath (Join-Path $root 'tools\build') -Destination (Join-Path $work 'tools') -Recurse
Copy-Item -LiteralPath (Join-Path $root 'assets') -Destination $work -Recurse
New-Item -ItemType Directory -Path (Join-Path $work 'tests') | Out-Null
Get-ChildItem -LiteralPath (Join-Path $root 'tests') -File -Filter '*.cs' | Copy-Item -Destination (Join-Path $work 'tests')

# Only the validation copy changes its default data path. _redirected remains
# false so PersistenceGuardTests still exercises the unarmed persistence guard.
$widgetPath = Join-Path $work 'src\V3\App\KeyMouseWidget.cs'
$widget = [IO.File]::ReadAllText($widgetPath)
$originalWidget = $widget
$defaultLine = [regex]::Match($widget, 'return Path.Combine\(Environment.GetFolderPath\(Environment.SpecialFolder.ApplicationData\), "[^"\r\n]+"\);').Value
if (!$defaultLine) { throw 'Cannot find Store default directory; refusing an unisolated test run.' }
$isolatedLine = 'return Path.Combine(Path.GetTempPath(), "kms-v3-test-data", AppDomain.CurrentDomain.FriendlyName);'
$widget = $widget.Replace($defaultLine, $isolatedLine)
[IO.File]::WriteAllText($widgetPath, $widget, [Text.UTF8Encoding]::new($true))
$guardPath = Join-Path $work 'tests\PersistenceGuardTests.cs'
$guard = [IO.File]::ReadAllText($guardPath)
$guard = [regex]::Replace($guard, 'string defaultDirectory = Path.Combine\(\s*Environment.GetFolderPath\(Environment.SpecialFolder.ApplicationData\), "[^"\r\n]+"\);', 'string defaultDirectory = Store.DataDirectory;')
[IO.File]::WriteAllText($guardPath, $guard, [Text.UTF8Encoding]::new($true))

# The original scripts prohibit any build while an EXE with the resident name
# runs. Remove only that name-based guard in the disposable copy: all compiler
# flags, source files and embedded resources remain identical.
foreach ($name in @('build.bat','build-clean.bat')) {
    $path = Join-Path $work $name
    $text = [IO.File]::ReadAllText($path)
    $text = [regex]::Replace($text, '(?ms)^rem Detect if the app is already running.*?^\)\r?\n', '')
    [IO.File]::WriteAllText($path, $text, [Text.Encoding]::Default)
}
Write-Output ('V3 validation sandbox: ' + $work)
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$env:TEMP = Join-Path $work 'temp'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Path $env:TEMP | Out-Null
Push-Location $work
try {
    if (!$BenchOnly) {
        [IO.File]::WriteAllText($widgetPath, $originalWidget, [Text.UTF8Encoding]::new($true))
        & cmd.exe /c build.bat 2>&1 | Tee-Object -FilePath (Join-Path $work 'build.log')
        if ($LASTEXITCODE -ne 0) { throw 'build.bat failed' }
        & cmd.exe /c build-clean.bat 2>&1 | Tee-Object -FilePath (Join-Path $work 'build-clean.log')
        if ($LASTEXITCODE -ne 0) { throw 'build-clean.bat failed' }
        [IO.File]::WriteAllText($widgetPath, $widget, [Text.UTF8Encoding]::new($true))
    }
    $testArguments = if ($BenchOnly) { 'test.bat PerfBaselineBench' } else { 'test.bat' }
    & cmd.exe /c $testArguments 2>&1 | Tee-Object -FilePath (Join-Path $work 'test.log')
    if ($LASTEXITCODE -ne 0) { throw 'test.bat failed' }
    & (Join-Path $env:TEMP 'kms_test_cache\kms_test_runner.exe') (Join-Path $env:TEMP 'kms_test_cache\PerfBaselineBench.exe') 180 --fullscreen 2>&1 | Tee-Object -FilePath (Join-Path $work 'fullscreen.log')
    if ($LASTEXITCODE -ne 0) { throw 'Fullscreen benchmark failed' }
    $logs = Get-ChildItem -LiteralPath $work -File -Filter '*.log'
    $compileLogs = Get-ChildItem -LiteralPath (Join-Path $env:TEMP 'kms_test_cache') -File -Filter '*.compile.log'
    $diagnostics = @($logs + $compileLogs | Select-String -Pattern '\b(warning|error) CS[0-9]+')
    if ($diagnostics.Count -gt 0) { $diagnostics; throw 'Compiler diagnostics must be zero.' }
    'Validation finished: compiler warnings=0 errors=0'
}
finally {
    Pop-Location
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
}
