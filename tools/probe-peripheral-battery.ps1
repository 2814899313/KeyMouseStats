param([string]$Executable = "artifacts\medal-verify\KeyMouseStats.Clean.exe", [switch]$List)
$ErrorActionPreference = "Stop"
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = (Resolve-Path $Executable).Path
$start.Arguments = $(if ($List) { "--battery-list" } else { "--battery-probe" })
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.CreateNoWindow = $true
$start.StandardOutputEncoding = [System.Text.Encoding]::UTF8
$start.StandardErrorEncoding = [System.Text.Encoding]::UTF8
$process = New-Object System.Diagnostics.Process
$process.StartInfo = $start
[void]$process.Start()
$output = $process.StandardOutput.ReadToEndAsync()
$errors = $process.StandardError.ReadToEndAsync()
if (!$process.WaitForExit(45000)) { $process.Kill(); throw "Battery probe exceeded 45 seconds" }
$process.WaitForExit()
Write-Output ("Probe exit: " + $process.ExitCode)
if ($List) { Write-Output $output.Result; if ($errors.Result) { Write-Output $errors.Result }; exit $process.ExitCode }
foreach ($line in $output.Result.Split([char]10)) {
    if (!$line.StartsWith("BAT1|")) { continue }
    $fields = $line.Trim().Split('|')
    $name = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($fields[2]))
    $source = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($fields[4]))
    $status = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($fields[11]))
    if ($fields[12] -eq "-1") { $level = $null } else { $level = [int]$fields[12] }
    [PSCustomObject]@{ Name=$name; Kind=$fields[3]; Source=$source; VID=('{0:X4}' -f [int]$fields[7]); PID=('{0:X4}' -f [int]$fields[8]); Level=$level; Status=$status } | ConvertTo-Json -Compress
}
if ($errors.Result) { Write-Output $errors.Result }
exit $process.ExitCode
