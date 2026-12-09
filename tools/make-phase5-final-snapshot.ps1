$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$zip = Join-Path $root 'artifacts/time-insight-phase5/phase5-final-source.zip'
$manifestPath = Join-Path $root 'artifacts/time-insight-phase5/phase5-final-source-sha256.txt'
$staging = Join-Path $env:TEMP 'phase5-snapshot-staging'

# Build an explicit allow-list: source, tests, scripts, docs and product art.
# Exclude artifacts, bin/obj/.git and the user's database/wallpaper folders.
$files = @(Get-ChildItem -Recurse -File -Include *.cs,*.bat,*.rsp,*.ps1,*.manifest,*.md |
    Where-Object {
        $_.FullName -notmatch '\\artifacts\\|\\bin\\|\\obj\\|\\.git\\|\\assets\\|\\_recovery\\' -and
        $_.Name -notlike 'TIME_INSIGHT_*.md' -and
        $_.FullName -notmatch '\\data\\|\\wallpapers\\'
    })
$files += @(Get-ChildItem -Path 'assets' -Recurse -File)
$files = @($files | Sort-Object FullName -Unique)

if (Test-Path $staging) { Remove-Item -Recurse -Force $staging }
New-Item -ItemType Directory -Force -Path $staging | Out-Null
foreach ($file in $files) {
    $relative = $file.FullName.Substring($root.Length + 1)
    $destination = Join-Path $staging $relative
    $folder = Split-Path -Parent $destination
    if (-not (Test-Path $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
    Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
}

if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item -Recurse -Force $staging

$manifest = foreach ($file in $files) {
    $hash = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $relative = $file.FullName.Substring($root.Length + 1) -replace '\\', '/'
    "$hash  $relative"
}
$manifest | Set-Content $manifestPath -Encoding UTF8
Write-Output ('FILES ' + $files.Count)
