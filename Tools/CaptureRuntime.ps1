[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Build,
    [Parameter(Mandatory)][string]$Output,
    [ValidateRange(7,600)][int]$Duration = 60,
    [ValidateSet('default','raw','quick')][string]$Track = 'default',
    [ValidateSet('none','audit','flat','hud','text','ao','buffers','shadows','aa')][string]$Isolate = 'audit',
    [ValidateSet(0,3,7)][int]$Crowd = 3,
    [ValidateSet(1,2,3,4)][int]$Pacing = 4,
    [ValidateSet(0,1,2)][int]$Tier = 1,
    [int]$Width = 1920,
    [int]$Height = 1080,
    [switch]$ForceD3D11,
    [switch]$NoGpu
)

$ErrorActionPreference = 'Stop'
$buildPath = (Resolve-Path -LiteralPath $Build).Path
$exe = Join-Path $buildPath 'Skybreak.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Missing game executable: $exe" }
$outPath = [IO.Path]::GetFullPath($Output)
[IO.Directory]::CreateDirectory($outPath) | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$log = Join-Path $outPath "game-$stamp.log"
$samples = Join-Path $outPath "samples-$stamp.csv"
$summary = Join-Path $outPath "summary-$stamp.json"

$psi = [Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $exe
$psi.WorkingDirectory = $buildPath
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$arguments = @(
    '-screen-fullscreen','0','-screen-width',"$Width",'-screen-height',"$Height",'-popupwindow',
    '-skyTrack',$Track,'-duration',"$Duration",'-pacing',"$Pacing",'-logFile',$log
)
if ($Track -ne 'raw') { $arguments += @('-tier',"$Tier") }
if ($Crowd -eq 7) { $arguments += @('-crowd','7') }
if ($Isolate -ne 'none') { $arguments += @('-isolate',$Isolate) }
if ($ForceD3D11) { $arguments += '-force-d3d11' }
foreach ($argument in $arguments) { [void]$psi.ArgumentList.Add($argument) }
$proc = [Diagnostics.Process]::Start($psi)
$started = [DateTime]::UtcNow

$rows = [Collections.Generic.List[object]]::new()
$lastCpu = [TimeSpan]::Zero
$lastWall = [DateTime]::UtcNow
$gpuExe = Join-Path $env:WINDIR 'System32\nvidia-smi.exe'
$gpuAvailable = !$NoGpu -and (Test-Path -LiteralPath $gpuExe -PathType Leaf)

function Get-GpuSample {
    if (!$gpuAvailable) { return $null }
    try {
        $raw = & $gpuExe '--query-gpu=index,utilization.gpu,memory.used,memory.total,power.draw,temperature.gpu' '--format=csv,noheader,nounits' 2>$null | Select-Object -First 1
        if (!$raw) { return $null }
        $v = @($raw -split ',' | ForEach-Object { $_.Trim() })
        if ($v.Count -lt 6) { return $null }
        return [pscustomobject]@{
            gpuIndex = [int]$v[0]
            gpuUtilPct = [double]$v[1]
            gpuMemoryUsedMiB = [double]$v[2]
            gpuMemoryTotalMiB = [double]$v[3]
            gpuPowerW = [double]$v[4]
            gpuTempC = [double]$v[5]
        }
    } catch { return $null }
}

while (!$proc.HasExited) {
    Start-Sleep -Milliseconds 500
    try { $proc.Refresh() } catch { break }
    if ($proc.HasExited) { break }
    $now = [DateTime]::UtcNow
    $wall = ($now - $started).TotalSeconds
    $cpu = $proc.TotalProcessorTime
    $wallDelta = ($now - $lastWall).TotalSeconds
    $cpuPct = if ($wallDelta -gt 0) { (($cpu - $lastCpu).TotalSeconds / $wallDelta) * 100.0 / [Environment]::ProcessorCount } else { 0 }
    $gpu = Get-GpuSample
    $row = [ordered]@{
        utc = $now.ToString('o')
        elapsedSec = [math]::Round($wall,3)
        cpuPctAllCores = [math]::Round($cpuPct,2)
        cpuTimeSec = [math]::Round($cpu.TotalSeconds,3)
        workingSetMiB = [math]::Round($proc.WorkingSet64 / 1MB,2)
        privateMiB = [math]::Round($proc.PrivateMemorySize64 / 1MB,2)
        pagedMiB = [math]::Round($proc.PagedMemorySize64 / 1MB,2)
        handleCount = $proc.HandleCount
        threadCount = $proc.Threads.Count
    }
    if ($gpu) { foreach ($property in $gpu.psobject.Properties) { $row[$property.Name] = $property.Value } }
    $rows.Add([pscustomobject]$row)
    $lastCpu = $cpu
    $lastWall = $now
}
$proc.WaitForExit()
$ended = [DateTime]::UtcNow

if (!(Test-Path -LiteralPath $log -PathType Leaf)) { throw "Game did not produce log: $log" }
$logLines = Get-Content -LiteralPath $log
$trackLine = $logLines | Where-Object { $_ -match '^\[TRACK\]' } | Select-Object -First 1
$metricsLine = $logLines | Where-Object { $_ -match '^\[METRICS\]' } | Select-Object -Last 1
$geometryLines = @($logLines | Where-Object { $_ -match '^\[GEOMETRY\]' })
$atlasLines = @($logLines | Where-Object { $_ -match '^\[ATLAS\]' })
$hitchLines = @($logLines | Where-Object { $_ -match '^\[HITCH\]' })
$startupSec = $null
if ($trackLine) {
    $trackIndex = [array]::IndexOf([array]$logLines, $trackLine)
    if ($trackIndex -ge 0) {
        $startLogTime = Select-String -LiteralPath $log -Pattern '^' | Select-Object -First 1
        $startupSec = [math]::Round(($ended - $started).TotalSeconds - $Duration,3)
    }
}
$maxWorking = ($rows | Measure-Object workingSetMiB -Maximum).Maximum
$maxPrivate = ($rows | Measure-Object privateMiB -Maximum).Maximum
$maxGpu = ($rows | Measure-Object gpuUtilPct -Maximum).Maximum
$maxGpuMem = ($rows | Measure-Object gpuMemoryUsedMiB -Maximum).Maximum
$result = [ordered]@{
    capturedUtc = $ended.ToString('o')
    build = $buildPath
    executableSha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    arguments = $arguments
    pid = $proc.Id
    durationRequestedSec = $Duration
    wallSec = [math]::Round(($ended - $started).TotalSeconds,3)
    gpuSampler = $gpuAvailable
    sampleCount = $rows.Count
    maxWorkingSetMiB = [math]::Round([double]$maxWorking,2)
    maxPrivateMiB = [math]::Round([double]$maxPrivate,2)
    maxGpuUtilPct = if ($null -eq $maxGpu) { $null } else { [math]::Round([double]$maxGpu,2) }
    maxGpuMemoryUsedMiB = if ($null -eq $maxGpuMem) { $null } else { [math]::Round([double]$maxGpuMem,2) }
    startupApproxSec = $startupSec
    track = $trackLine
    metrics = $metricsLine
    geometry = $geometryLines
    atlases = $atlasLines
    hitches = $hitchLines
    log = $log
    samples = $samples
}
$rows | Export-Csv -LiteralPath $samples -NoTypeInformation -Encoding UTF8
$result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $summary -Encoding UTF8
Get-Content -LiteralPath $summary
