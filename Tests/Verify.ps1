# Compile only, then run original Relay/Room/Combat/Playcheck with a deterministic fake transport.
# Run with pwsh 7. No NuGet, Unity Editor, network, or game process.
param(
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [Parameter(Mandatory)][string]$UnityData,
    [switch]$LogicOnly
)
$ErrorActionPreference='Stop'
$source=Join-Path (Resolve-Path -LiteralPath $Project).Path 'Game\Assets\Skybreak'
$dotnet=(Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$sdk=Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $dotnet) 'sdk') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$csc=Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$mono=Join-Path $UnityData 'MonoBleedingEdge\bin\mono.exe'
$ref=Join-Path $UnityData 'NetStandard\ref\2.1.0\netstandard.dll'
$work=Join-Path $PSScriptRoot ('.check\run-'+[Guid]::NewGuid().ToString('N'))
$assets=Join-Path $work 'Game\Assets\Skybreak'
[void][IO.Directory]::CreateDirectory($assets)
$settings=@{TEMP=$work;TMP=$work;DOTNET_CLI_HOME=$work;DOTNET_NOLOGO='1';DOTNET_CLI_TELEMETRY_OPTOUT='1';
    DOTNET_ENABLEDIAGNOSTICS='0';DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1';DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'}
$previous=@{}
Push-Location -LiteralPath $work
try {
    foreach($key in $settings.Keys){
        $previous[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    $core='Relay.cs','Room.cs','Combat.cs','Playcheck.cs','HudSizing.cs','BattleRecordFile.cs','BattleRecorder.cs'
    foreach($file in Get-ChildItem -LiteralPath $source -Filter '*.cs' -File) {
        if($file.Name -in $core -or $file.Name -in @('LanWire.cs','ConsoleUI.cs','Visor.cs')){
            Write-Host ($file.Name+' '+(Get-FileHash -LiteralPath $file.FullName).Hash.Substring(0,12))
        }
        [IO.File]::WriteAllText((Join-Path $assets $file.Name),[IO.File]::ReadAllText($file.FullName).Replace("`r`n","`n"))
    }
    $flags=@('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/optimize+',"/reference:$ref","/reference:$UnityData\Managed\UnityEngine\Unity.Scripting.dll")
    if(!$LogicOnly){
        $managed=Join-Path $UnityData 'Managed\UnityEngine'
        $scripts=Join-Path (Split-Path -Parent (Split-Path -Parent $source)) 'Library\ScriptAssemblies'
        $refs=@(Get-ChildItem -LiteralPath $managed -File -Filter 'UnityEngine*.dll' | ForEach-Object { "/reference:$($_.FullName)" })
        foreach($name in 'Unity.InputSystem','Unity.RenderPipelines.Core.Runtime','Unity.RenderPipelines.Universal.Runtime'){
            $refs+="/reference:$scripts\$name.dll"
        }
        $sources=@(Get-ChildItem -LiteralPath $assets -File -Filter '*.cs' | ForEach-Object FullName)
        & $dotnet $csc @flags @refs /target:library "/out:$work\Review.dll" @sources
        if($LASTEXITCODE){throw 'Actual Unity API compilation failed.'}
        Write-Host "Unity API compile OK ($($sources.Count) files, no editor run)"
    }
    $files=@($core | ForEach-Object {Join-Path $assets $_})
    $tests=$PSScriptRoot
    & $dotnet $csc @flags /target:exe "/out:$work\Cases.exe" @files "$tests\Fixture.cs" "$tests\Cases.cs" "$tests\TimingCases.cs"
    if($LASTEXITCODE){throw 'Managed test compilation failed.'}
    & $dotnet $csc @flags /target:exe "/out:$work\RecordCases.exe" (Join-Path $assets 'BattleRecordFile.cs') "$tests\RecordCases.cs"
    if($LASTEXITCODE){throw 'Battle record test compilation failed.'}
    Copy-Item -LiteralPath "$UnityData\Managed\UnityEngine\Unity.Scripting.dll" -Destination $work
    & $mono "$work\Cases.exe"
    if($LASTEXITCODE){throw 'One or more review cases failed.'}
    & $mono "$work\RecordCases.exe"
    if($LASTEXITCODE){throw 'Battle record review cases failed.'}
} finally {
    Pop-Location
    foreach($key in $previous.Keys){[Environment]::SetEnvironmentVariable($key,$previous[$key])}
    $expected=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.check'))
    $resolved=(Resolve-Path -LiteralPath $work).Path
    if((Split-Path -Parent $resolved) -eq $expected -and (Split-Path -Leaf $resolved) -match '^run-[a-f0-9]{32}$'){
        Remove-Item -LiteralPath $resolved -Force -Recurse
    }
}
