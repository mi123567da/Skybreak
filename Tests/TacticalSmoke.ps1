# Exercise the packaged player with isolated Unity input devices. Batch mode
# verifies input and mesh updates only. Use photos on a rendering desktop for visuals.
[CmdletBinding()]
param(
    [string]$Binary,
    [string]$Results
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -LiteralPath (Join-Path $root 'VERSION') -Raw).Trim()
if (!$Binary) { $Binary = Join-Path $root "Artifacts/Skybreak-v$version-Windows-x64/Skybreak.exe" }
$exe = (Get-Item -LiteralPath $Binary).FullName
if (!$Results) { $Results = Join-Path $root "Local/Tactical-$version-$([guid]::NewGuid().ToString('N'))" }
$Results = [IO.Path]::GetFullPath($Results)
if (Test-Path -LiteralPath $Results) { throw "Choose a new output folder, $Results already exists" }
[void][IO.Directory]::CreateDirectory($Results)
Write-Output "Logs at $Results"

foreach ($stage in 0..4) {
    $log = Join-Path $Results "stage-$stage.log"
    $mode = $stage % 2
    $teams = if ($mode) { 'yes' } else { 'no' }
    # Leave out bots so a death cannot dismiss the pinned map during the key sequence.
    $options = @('-batchmode', '-force-d3d11', '-screen-fullscreen', '0', '-screen-width', '1280',
        '-screen-height', '720', '-logFile', ('"'+$log+'"'), '-stage', $stage, '-skyTrack', 'default',
        '-tactical', 'yes', '-teams', $teams, '-crowd', '0', '-duration', '7', '-pacing', '2')
    $process = Start-Process -FilePath $exe -ArgumentList $options -WorkingDirectory $Results -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(45000) -or $process.ExitCode -ne 0) { throw "Player did not exit cleanly. See $log" }
    $text = Get-Content -LiteralPath $log -Encoding UTF8 -Raw
    if ($text -match 'Exception:|Assertion failed|Shader error|\[STAGE\] invalid' -or
        $text -notmatch "\[STAGE\] id=$stage baked=True spawns=10 " -or
        $text -notmatch '\[METRICS\].*shot=True.*jump=True.*phase=Match') {
        throw "Invalid stage or input playback. See $log"
    }
    $pattern = "\[TACTICAL\] stage=$stage mode=$mode tab=(\d+)/(\d+) pinned=(\d+)/(\d+) base=(\d+) esc=True m=True missingGlyphs=0 spans=([1-9]\d*)"
    if ($text -notmatch $pattern) { throw "Tactical input, glyph or terrain check failed. See $log" }
    $tab, $tabFrames, $pin, $pinFrames, $base = 1..5 | ForEach-Object { [int]$Matches[$_] }
    if ($tab -lt 4 -or $tab -ge $tabFrames -or $pin -lt 8 -or $pin -ge $pinFrames -or
        $base -lt 3 -or $base -ge ($tab + $pin)) {
        throw "Missing marker updates or static mesh reuse. See $log"
    }
    Write-Output "PASS $($Matches[0])"
}
