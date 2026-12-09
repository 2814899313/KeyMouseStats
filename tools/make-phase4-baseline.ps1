$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$files = Get-ChildItem -Recurse -File -Include *.cs,*.bat,*.md,*.rsp,*.ps1 |
    Where-Object { $_.FullName -notmatch '\\artifacts\\|\\bin\\|\\obj\\|\\.git\\' }
Compress-Archive -Path $files.FullName -DestinationPath 'artifacts/time-insight-phase4/baseline-source.zip' -Force
Write-Output ('FILES ' + $files.Count)
