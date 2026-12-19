# Capture a real rendered practice run. Keep the player visible and in the foreground.
param(
    [Parameter(Mandatory)][string]$Binary,
    [Parameter(Mandatory)][string]$Results,
    [ValidateSet("default","raw","photos","inspect")][string]$Mode="default",
    [ValidateRange(7,60)][int]$Seconds=15,
    [ValidateSet(3,7)][int]$Bots=3,
    [int]$Width=1920, [int]$Height=1080,
    [ValidateSet("ao","buffers","shadows","aa","")][string]$Isolate=""
)
$ErrorActionPreference="Stop"
$exe=(Resolve-Path -LiteralPath $Binary).Path
if(Test-Path -LiteralPath $Results){throw 'Select a fresh results directory'}
$folder=(New-Item -ItemType Directory -Path $Results).FullName
$file=Join-Path $folder 'run.log'
Push-Location -LiteralPath $folder
try{
    $flags=@('-screen-fullscreen','0','-screen-width',"$Width",'-screen-height',"$Height",'-popupwindow',
        '-logFile',$file,'-skyTrack',$Mode,'-duration',"$Seconds",'-crowd',"$Bots")
    if($Isolate){$flags+=@('-isolate',$Isolate)}
    & $exe @flags | Out-Null
    if($LASTEXITCODE){throw "Player returned $LASTEXITCODE"}
    $lines=Get-Content -LiteralPath $file
    $setup=$lines -match '^\[TRACK\]'
    $result=$lines -match '^\[METRICS\]'
    $setup
    $result
    if($lines -match 'Exception:|Shader error|Assertion failed|^Crash!!!' -or !$setup -or !$result){throw 'Missing telemetry or player error'}
    if($setup -notmatch " screen=$($Width)x$Height "){throw 'Actual resolution differs from request'}
    if($result -notmatch 'sprint=True ads=True shot=True.*phase=Match'){throw 'Incomplete run'}
    if($result[0] -match 'n=(\d+) active=(\d+)' -and [int]$Matches[2] -lt (.98*[int]$Matches[1])){throw 'Game lost focus during measurement'}
    if($Mode -in 'photos','inspect'){Write-Warning 'Screenshot mode is for visual inspection only. Exclude from performance data.'}
} finally {Pop-Location}
