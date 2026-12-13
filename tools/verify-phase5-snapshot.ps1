$root = Split-Path -Parent $PSScriptRoot
$zip = Join-Path $root 'artifacts/time-insight-phase5/phase5-final-source.zip'
$dest = Join-Path $env:TEMP 'phase5-restore-check'
if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
Expand-Archive -Path $zip -DestinationPath $dest -Force
$manifest = Test-Path (Join-Path $dest 'src\V3\App\app.manifest')
$asset = Test-Path (Join-Path $dest 'assets/app-icon.ico')
$source = Test-Path (Join-Path $dest 'src\V3\UI\InsightSemanticColors.cs')
Write-Output ("manifest=$manifest asset=$asset source=$source")
Push-Location $dest
& cmd.exe /c 'build.bat --verify'
$code = $LASTEXITCODE
Pop-Location
if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
Write-Output ("BUILD_EXIT=" + $code)
