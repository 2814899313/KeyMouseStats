$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$reps = 1..3 | ForEach-Object { Join-Path $root ("artifacts/time-insight-phase5/phase5-performance-rep{0}.txt" -f $_) }
$metrics = @('full','cache','partial_update','hover','focus','view_switch')
$data = @{}
foreach ($file in $reps) {
    if (-not (Test-Path $file)) { throw "missing $file" }
    foreach ($line in Get-Content $file) {
        if ($line -notmatch '^round=(\d+) view=(\w+) ') { continue }
        $round = $Matches[1]
        $view = $Matches[2]
        $rest = $line.Substring($line.IndexOf(' view=') + 6)
        $tokens = $rest -split '\s+'
        for ($i = 0; $i -lt $tokens.Count; $i++) {
            if ($metrics -notcontains $tokens[$i]) { continue }
            $metric = $tokens[$i]
            $p95 = $null
            for ($j = $i + 1; $j -lt [Math]::Min($i + 6, $tokens.Count); $j++) {
                if ($tokens[$j] -like 'p95=*') { $p95 = [double]($tokens[$j].Substring(4)); break }
            }
            if ($p95 -ne $null) {
                $key = "$view/$metric"
                if (-not $data.ContainsKey($key)) { $data[$key] = New-Object System.Collections.Generic.List[double] }
                $data[$key].Add($p95)
            }
        }
    }
}
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('phase5 performance summary: 3 repetitions x 3 rounds x 320, P95 ms')
$lines.Add('view,metric,n,min,median,max')
foreach ($view in @('hours','matrix','calendar')) {
    foreach ($metric in $metrics) {
        $key = "$view/$metric"
        if (-not $data.ContainsKey($key)) { continue }
        $values = $data[$key] | Sort-Object
        $n = $values.Count
        $median = if ($n % 2 -eq 1) { $values[[int](($n - 1) / 2)] } else { ($values[$n / 2 - 1] + $values[$n / 2]) / 2 }
        $lines.Add(('{0},{1},{2},{3:0.000},{4:0.000},{5:0.000}' -f $view, $metric, $n, $values[0], $median, $values[$n - 1]))
    }
}
$lines.Add('')
$lines.Add('phase5 same-build layout A/B: 3 repetitions, 320 samples each')
$lines.Add('rep,on_p95,off_p95,on_p99,off_p99,builds_on,builds_off')
$onP95 = @(); $offP95 = @(); $onP99 = @(); $offP99 = @()
foreach ($i in 1..3) {
    $file = Join-Path $root ("artifacts/time-insight-phase5/phase5-ab-rep{0}.txt" -f $i)
    if (-not (Test-Path $file)) { continue }
    $values = @{}
    foreach ($line in Get-Content $file) {
        if ($line -match '^cache_(on|off) full p50=([\d.]+) p95=([\d.]+) p99=([\d.]+) layout_builds=(\d+)') {
            $values[$Matches[1]] = @([double]$Matches[3], [double]$Matches[4], [int]$Matches[5])
        }
    }
    if (-not $values.ContainsKey('on') -or -not $values.ContainsKey('off')) { continue }
    $onP95 += $values['on'][0]; $onP99 += $values['on'][1]
    $offP95 += $values['off'][0]; $offP99 += $values['off'][1]
    $lines.Add(('{0},{1:0.000},{2:0.000},{3:0.000},{4:0.000},{5},{6}' -f $i,
        $values['on'][0], $values['off'][0], $values['on'][1], $values['off'][1],
        $values['on'][2], $values['off'][2]))
}
$onSorted = @($onP95 | Sort-Object); $offSorted = @($offP95 | Sort-Object)
$onP99Sorted = @($onP99 | Sort-Object); $offP99Sorted = @($offP99 | Sort-Object)
if ($onSorted.Count -eq 3) {
    $lines.Add(('median,{0:0.000},{1:0.000},{2:0.000},{3:0.000},0,960' -f
        $onSorted[1], $offSorted[1], $onP99Sorted[1], $offP99Sorted[1]))
}
$out = Join-Path $root 'artifacts/time-insight-phase5/phase5-performance-summary.txt'
$lines | Set-Content $out -Encoding UTF8
$lines | ForEach-Object { Write-Output $_ }
