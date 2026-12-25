param([int]$IntervalSec = 10)
# Logs power readings to logs\power-<start time>.csv every $IntervalSec seconds until stopped.
$ErrorActionPreference = 'SilentlyContinue'
$dir = Join-Path $PSScriptRoot 'logs'
New-Item -ItemType Directory -Force $dir | Out-Null
$out = Join-Path $dir ("power-{0:yyyyMMdd-HHmmss}.csv" -f (Get-Date))
$threads = [Environment]::ProcessorCount
$inv = [Globalization.CultureInfo]::InvariantCulture
'Time,Plan,OnAC,DischargeW,ChargeW,CpuW,GpuW,GpuUtil,CpuBusyPct,FastestCoreVsBasePct,TopProcess,TopProcessPct' | Set-Content $out -Encoding utf8
"Logging to $out"

while ($true) {
    $b = Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus | Select-Object -First 1
    $plan = if ((powercfg /getactivescheme) -match '\((.+)\)') { $Matches[1] } else { '' }
    $c = (Get-Counter '\Energy Meter(rapl_package0_pkg)\Power', '\Processor Information(*)\% Processor Performance', '\Processor(_Total)\% Processor Time', '\Process(*)\% Processor Time').CounterSamples

    $cpuW = ($c | Where-Object Path -like '*energy meter*').CookedValue / 1000
    $fastest = ($c | Where-Object { $_.Path -like '*processor performance*' -and $_.InstanceName -notmatch '_total' } | Measure-Object CookedValue -Maximum).Maximum
    $busy = ($c | Where-Object { $_.Path -like '*\processor(_total)*' }).CookedValue
    $top = $c | Where-Object { $_.Path -like '*\process(*' -and $_.InstanceName -notin '_total', 'idle' } |
        Group-Object InstanceName | ForEach-Object { [pscustomobject]@{ N = $_.Name; P = ($_.Group | Measure-Object CookedValue -Sum).Sum / $threads } } |
        Sort-Object P -Descending | Select-Object -First 1

    # Skip the GPU on battery so a sleeping dGPU is not woken up
    $gpuW = ''; $gpuU = ''
    if ($b.PowerOnline) {
        $g = (& nvidia-smi --query-gpu=power.draw,utilization.gpu --format=csv,noheader,nounits) -split ',\s*'
        if ($g.Count -ge 2) { $gpuW = $g[0]; $gpuU = $g[1] }
    }

    $row = @(
        (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'), $plan, $b.PowerOnline,
        ($b.DischargeRate / 1000).ToString('0.0', $inv), ($b.ChargeRate / 1000).ToString('0.0', $inv),
        $cpuW.ToString('0.0', $inv), $gpuW, $gpuU,
        ([double]$busy).ToString('0', $inv), ([double]$fastest).ToString('0', $inv),
        $top.N, ([double]$top.P).ToString('0.0', $inv)
    ) -join ','
    Add-Content $out $row -Encoding utf8
    Start-Sleep $IntervalSec
}
