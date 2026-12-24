param(
    [string]$Project = (Split-Path -Parent $PSScriptRoot),
    [string]$UnityData = '',
    [ValidateSet(0,25,30,60)][int]$SnapshotHz = 0
)
$ErrorActionPreference='Stop'
if([string]::IsNullOrWhiteSpace($UnityData)){
    $candidates=@(
        $env:UNITY_DATA,
        'F:\Unity Hub\6000.7.1f1\Editor\Data',
        'C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Data'
    )
    foreach($candidate in $candidates){
        if(-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath (Join-Path $candidate 'MonoBleedingEdge\bin\mono.exe'))){
            $UnityData=$candidate
            break
        }
    }
    if([string]::IsNullOrWhiteSpace($UnityData)){
        foreach($hubRoot in @('F:\Unity Hub','C:\Program Files\Unity\Hub\Editor')){
            if(Test-Path -LiteralPath $hubRoot){
                $found=Get-ChildItem -LiteralPath $hubRoot -Directory -ErrorAction SilentlyContinue |
                    Sort-Object Name -Descending |
                    ForEach-Object { Join-Path $_.FullName 'Editor\Data' } |
                    Where-Object { Test-Path -LiteralPath (Join-Path $_ 'MonoBleedingEdge\bin\mono.exe') } |
                    Select-Object -First 1
                if($found){ $UnityData=$found; break }
            }
        }
    }
    if([string]::IsNullOrWhiteSpace($UnityData)){
        throw 'UnityData not found. Pass -UnityData "<Unity Editor Data path>".'
    }
}
$root=(Resolve-Path -LiteralPath $Project).Path
$source=Join-Path $root 'Game\Assets\Skybreak'
$dotnet=(Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$sdk=Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $dotnet) 'sdk') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$csc=Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$mono=Join-Path $UnityData 'MonoBleedingEdge\bin\mono.exe'
$ref=Join-Path $UnityData 'NetStandard\ref\2.1.0\netstandard.dll'
$work=Join-Path $PSScriptRoot ('.network-metrics\run-'+[Guid]::NewGuid().ToString('N'))
$assets=Join-Path $work 'Game\Assets\Skybreak'
[void][IO.Directory]::CreateDirectory($assets)
Push-Location -LiteralPath $work
try {
    $previousHz=[Environment]::GetEnvironmentVariable('SKYBREAK_SNAPSHOT_HZ')
    if($SnapshotHz -gt 0){
        [Environment]::SetEnvironmentVariable('SKYBREAK_SNAPSHOT_HZ',$SnapshotHz.ToString())
    } else {
        [Environment]::SetEnvironmentVariable('SKYBREAK_SNAPSHOT_HZ',$null)
    }
    $core='Relay.cs','Room.cs','EasyTierBridge.cs','Campaign.cs','Combat.cs','CombatFeedback.cs','Playcheck.cs','HudSizing.cs','FeelSpring.cs','BattleRecordFile.cs','BattleRecorder.cs','BotTactics.cs'
    foreach($name in $core){
        [IO.File]::WriteAllText((Join-Path $assets $name),[IO.File]::ReadAllText((Join-Path $source $name)).Replace("`r`n","`n"))
    }
    Copy-Item -LiteralPath (Join-Path $root 'Tests\Fixture.cs') -Destination $work
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NetworkMetrics.cs') -Destination $work
    $flags=@('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/optimize+','/define:UNITY_SCRIPTING',"/reference:$ref","/reference:$UnityData\Managed\UnityEngine\Unity.Scripting.dll")
    $corePaths=@($core | ForEach-Object { Join-Path $assets $_ })
    & $dotnet $csc @flags /target:exe "/out:$work\NetworkMetrics.exe" @corePaths "$work\Fixture.cs" "$work\NetworkMetrics.cs"
    if($LASTEXITCODE){throw 'Network metrics compilation failed.'}
    Copy-Item -LiteralPath "$UnityData\Managed\UnityEngine\Unity.Scripting.dll" -Destination $work
    & $mono "$work\NetworkMetrics.exe"
    if($LASTEXITCODE){throw 'Network metrics assertions failed.'}
} finally {
    Pop-Location
    [Environment]::SetEnvironmentVariable('SKYBREAK_SNAPSHOT_HZ',$previousHz)
    $expected=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.network-metrics'))
    if(Test-Path -LiteralPath $work){
        $resolved=(Resolve-Path -LiteralPath $work).Path
        if((Split-Path -Parent $resolved) -eq $expected -and (Split-Path -Leaf $resolved) -match '^run-[a-f0-9]{32}$'){
            Remove-Item -LiteralPath $resolved -Force -Recurse
        }
    }
}
