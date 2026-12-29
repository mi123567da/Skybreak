# Windows, PowerShell 7. Exercise an installed player on the local loopback interface.
param(
    [string]$Binary = (Join-Path $PSScriptRoot '..\Builds\Windows\Skybreak.exe'),
    [ValidateSet('squad','full','duel')][string]$Scenario='duel',
    [ValidateRange(0,4)][int]$Stage=0,
    [ValidateRange(20,120)][int]$Seconds=35,
    [string]$Results = (Join-Path $PSScriptRoot ('..\Local\LAN-'+[guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath $Binary).Path
if([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 27941){
    throw 'TCP 27941 is occupied. Close the previous test room first.'
}
$Results=[IO.Path]::GetFullPath($Results)
[void][IO.Directory]::CreateDirectory($Results)
$players=[ordered]@{}
function Start-CheckPlayer([string]$name,[string]$mode,[int]$duration,[bool]$slow){
    $log=Join-Path $Results "$name.log"
    if(Test-Path -LiteralPath $log){throw "Choose an unused log directory. $log exists."}
    $options=@('-batchmode','-force-d3d11','-screen-fullscreen',0,'-screen-width',640,'-screen-height',360,'-logFile',('"'+$log+'"'),
        '-skyProbe',$mode,'-skySeconds',$duration,'-skyNoCapture','yes')
    if($name -eq 'server'){$options+=@('-stage',$Stage)}
    if($slow){$options+=@('-skyLow','yes')}
    $players[$name]=Start-Process -FilePath $exe -ArgumentList $options -WorkingDirectory $Results -WindowStyle Hidden -PassThru
    Write-Output ("{0} PID {1}" -f $name,$players[$name].Id)
}
function Wait-ForLine([string]$name,[string]$pattern){
    $log=Join-Path $Results "$name.log"
    for($i=0;$i -lt 100;$i++){
        if((Test-Path $log) -and (Select-String -LiteralPath $log -Pattern $pattern -Quiet)){return}
        Start-Sleep -Milliseconds 150
    }
    throw "Timeout reading $name for $pattern"
}
"Logs at $Results"
Start-CheckPlayer server $Scenario $Seconds ($Scenario -eq 'full')
Wait-ForLine server 'Hosting (mode=\d+ )?bots='
$count=if($Scenario -eq 'squad'){7}else{1}
foreach($n in 1..$count){
    $ttl=if($n -eq 1){$Seconds+3}else{$Seconds-10}
    Start-CheckPlayer "client$n" join $ttl ($count -gt 1)
    Start-Sleep -Milliseconds 480
}
Wait-ForLine server "Join peer=$count "
foreach($name in $players.Keys){
    $p=$players[$name]
    if(!$p.WaitForExit(1000*($Seconds+28)) -or $p.ExitCode -ne 0){throw "$name did not stop cleanly"}
}
$names=@()
foreach($name in $players.Keys){
    $log=Get-Content -LiteralPath (Join-Path $Results "$name.log") -Encoding utf8
    if($log -match 'Exception:|Assertion failed|Shader error|ArgumentException|IndexOutOfRangeException'){throw "$name logged an error"}
    $sample=@($log -match '^\[CHECK\].*phase=(Match|Podium).*self=\d+')
    if(!$sample -or !($sample -match 'shots=[1-9]') -or !($sample -match 'moved=[1-9]')){throw "$name failed to play"}
    if(!($sample -match 'ownShots=[1-9]')){throw "$name never fired an authoritative shot"}
    if(!($sample -match 'stats=[1-9]\d*/')){throw "$name never received personal shot totals"}
    foreach($line in $sample){
        if($line -notmatch 'stats=(\d+)/(\d+)/(\d+)/(\d+)/(\d+)' -or [int]$Matches[2] -gt [int]$Matches[1]){
            throw "$name invalid personal combat statistics"
        }
    }
    if($log -match '\[STAGE\] invalid' -or ($sample -match " stage=(?!$Stage )")){throw "$name on an invalid or inconsistent stage"}
    if(!($sample -match " stage=$Stage ")){throw "$name never played on requested stage $Stage"}
    if($name -ne 'server' -and !($log -match "Joined stage=$Stage")){throw "$name missed map sync"}
    if($name -eq 'client1' -and !($log -match '\[CHECK\].*phase=Home .*stage=0 ')){throw 'Client map preference was overwritten'}
    if($name -ne 'server' -and !($sample -match 'snaps=[1-9]\d+')){throw "No snapshots for $name"}
    if($name -eq 'client1' -and !($log -match '\[CHECK\].*phase=Home')){throw 'Last client failed to return to menu'}
    if($Scenario -eq 'full'){
        if(!($sample -match 'phase=Podium round=1 ')){throw "$name missed the first podium"}
        if(!($sample -match 'phase=Match round=2 ')){throw "$name failed to advance to round 2"}
    }
    if($count -eq 7 -and !($sample -match '15:\d+/\d+')){throw "$name never received the seventh joined player"}
    if($sample[-1] -match 'self=(\d+) snaps=(\d+) shots=(\d+) hits=(\d+) kills=(\d+)'){
        $names+=$Matches[1];$summary=$Matches[0]
        "$name $summary $(($sample[-1] -split ' ' | Where-Object { $_ -match '^(ownShots|moved|stats)=' }) -join ' ')"
    }
}
if(($names|Sort-Object -Unique).Count -ne ($count+1)){throw 'Missing or duplicated player slot'}
"PASS $($count+1) players including host. Scenario $Scenario. Stage $Stage."

