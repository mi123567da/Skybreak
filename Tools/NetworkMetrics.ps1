param(
    [string]$Project = (Split-Path -Parent $PSScriptRoot),
    [Parameter(Mandatory)][string]$UnityData,
    [ValidateSet(25,30,60)][int]$SnapshotHz = 25
)
$ErrorActionPreference='Stop'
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
    [Environment]::SetEnvironmentVariable('SKYBREAK_SNAPSHOT_HZ',$SnapshotHz.ToString())
    foreach($name in 'Relay.cs','Room.cs','Combat.cs','Playcheck.cs'){
        [IO.File]::WriteAllText((Join-Path $assets $name),[IO.File]::ReadAllText((Join-Path $source $name)).Replace("`r`n","`n"))
    }
    Copy-Item -LiteralPath (Join-Path $root 'Tests\Fixture.cs') -Destination $work
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NetworkMetrics.cs') -Destination $work
    $flags=@('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/optimize+',"/reference:$ref","/reference:$UnityData\Managed\UnityEngine\Unity.Scripting.dll")
    & $dotnet $csc @flags /target:exe "/out:$work\NetworkMetrics.exe" "$assets\Relay.cs" "$assets\Room.cs" "$assets\Combat.cs" "$assets\Playcheck.cs" "$work\Fixture.cs" "$work\NetworkMetrics.cs"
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
