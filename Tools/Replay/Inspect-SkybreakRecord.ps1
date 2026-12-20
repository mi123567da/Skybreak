param(
    [Parameter(Mandatory)][string]$InputPath,
    [switch]$Json,
    [switch]$Strict
)

$ErrorActionPreference = 'Stop'
$path = (Resolve-Path -LiteralPath $InputPath).Path
$lines = @(Get-Content -LiteralPath $path -Encoding UTF8)
if ($lines.Count -eq 0) { throw "Empty Skybreak record: $path" }

function Read-RecordLine([string]$line, [int]$number) {
    try { return $line | ConvertFrom-Json }
    catch { throw "Invalid JSON at line $number. $($_.Exception.Message)" }
}

$header = Read-RecordLine $lines[0] 1
if ($header.type -ne 'header' -or [int]$header.format -ne 1) {
    throw 'The first line is not a supported Skybreak record header.'
}

$counts = [ordered]@{}
$invalidFinalLine = $false
$finalLineWarning = $null
$lastTime = -1.0
$validEvents = 0
$footer = $null
for ($index = 1; $index -lt $lines.Count; $index++) {
    $lineNumber = $index + 1
    if ([string]::IsNullOrWhiteSpace($lines[$index])) { continue }
    try { $event = Read-RecordLine $lines[$index] $lineNumber }
    catch {
        if (!$Strict -and $index -eq $lines.Count - 1) {
            $invalidFinalLine = $true
            $finalLineWarning = $_.Exception.Message
            continue
        }
        throw
    }
    if ([string]::IsNullOrWhiteSpace([string]$event.type)) { throw "Missing event type at line $lineNumber." }
    if ($null -ne $event.t) {
        $time = [double]$event.t
        if ($time -lt $lastTime - 0.0001) { throw "Record time moved backwards at line $lineNumber." }
        if ($time -lt 0) { throw "Negative record time at line $lineNumber." }
        $lastTime = $time
    }
    $kind = [string]$event.type
    if (!$counts.Contains($kind)) { $counts[$kind] = 0 }
    $counts[$kind]++
    $validEvents++
    if ($kind -eq 'footer') { $footer = $event }
}

$result = [ordered]@{
    path = $path
    format = [int]$header.format
    version = [string]$header.version
    stage = [int]$header.stage
    sector = [string]$header.sector
    goal = [int]$header.goal
    initialPlayers = @($header.players).Count
    rounds = if ($counts.Contains('round_start')) { [int]$counts['round_start'] } else { 0 }
    snapshots = if ($counts.Contains('snapshot')) { [int]$counts['snapshot'] } else { 0 }
    shots = if ($counts.Contains('shot')) { [int]$counts['shot'] } else { 0 }
    damage = if ($counts.Contains('damage')) { [int]$counts['damage'] } else { 0 }
    kills = if ($counts.Contains('kill')) { [int]$counts['kill'] } else { 0 }
    joins = if ($counts.Contains('join')) { [int]$counts['join'] } else { 0 }
    leaves = if ($counts.Contains('leave')) { [int]$counts['leave'] } else { 0 }
    validEvents = $validEvents
    durationSeconds = [math]::Round($lastTime, 3)
    closed = $null -ne $footer
    partialFinalLine = $invalidFinalLine
    counts = $counts
}

if ($Json) {
    $result | ConvertTo-Json -Depth 8 -Compress
} else {
    if ($finalLineWarning) { Write-Warning $finalLineWarning }
    "Skybreak record: $($result.path)"
    "version=$($result.version) stage=$($result.stage) $($result.sector) rounds=$($result.rounds) duration=$($result.durationSeconds)s"
    "players=$($result.initialPlayers) joins=$($result.joins) leaves=$($result.leaves) snapshots=$($result.snapshots) shots=$($result.shots) damage=$($result.damage) kills=$($result.kills)"
    "events=$($result.validEvents) closed=$($result.closed) partialFinalLine=$($result.partialFinalLine)"
}
