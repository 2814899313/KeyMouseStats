# Phase 5 30-minute background soak (manual execution)
# This script is intentionally NOT executed by the agent; it needs the real desktop/tray environment.
# Save the output under artifacts/time-insight-phase5/soak-30m/.
param(
    [string]$Exe = "artifacts\medal-verify\KeyMouseStats.exe",
    [int]$Minutes = 30
)

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not (Test-Path $Exe)) { throw "Executable not found: $Exe" }
$out = "artifacts/time-insight-phase5/soak-30m"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$proc = Start-Process -FilePath (Resolve-Path $Exe) -PassThru
$samples = @()
$start = Get-Date
try {
    while (((Get-Date) - $start).TotalMinutes -lt $Minutes) {
        $proc.Refresh()
        $cpu = if ($proc.TotalProcessorTime) { $proc.TotalProcessorTime.TotalMilliseconds } else { 0 }
        $samples += [pscustomobject]@{
            t = ((Get-Date) - $start).TotalSeconds
            private = $proc.PrivateMemorySize64
            working = $proc.WorkingSet64
            cpuMs = $cpu
            threads = $proc.Threads.Count
            handles = $proc.HandleCount
        }
        Start-Sleep -Seconds 60
    }
} finally {
    $samples | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $out "samples.csv")
    $proc | Stop-Process -Force
}
Write-Output ("SOAK COMPLETE: {0} minutes, samples={1}" -f $Minutes, $samples.Count)
