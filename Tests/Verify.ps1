# Compile only, then run original Relay/Room/Combat/Playcheck with a deterministic fake transport.
# Run with pwsh 7. No NuGet, Unity Editor, network, or game process.
param(
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [string]$UnityData,
    [string]$ScriptAssemblies,
    [switch]$LogicOnly
)
$ErrorActionPreference='Stop'
$projectRoot=(Resolve-Path -LiteralPath $Project).Path
$source=Join-Path $projectRoot 'Game\Assets\Skybreak'
$dotnet=(Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$sdk=Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $dotnet) 'sdk') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$csc=Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$unityRoot=$null
if ($UnityData) {
    $unityRoot=(Resolve-Path -LiteralPath $UnityData).Path
    $mono=Join-Path $unityRoot 'MonoBleedingEdge\bin\mono.exe'
    $ref=Join-Path $unityRoot 'NetStandard\ref\2.1.0\netstandard.dll'
    if (!(Test-Path -LiteralPath $mono -PathType Leaf) -or !(Test-Path -LiteralPath $ref -PathType Leaf)) {
        throw "UnityData 缺少 Mono 或 netstandard 引用 $unityRoot"
    }
} else {
    if (!$LogicOnly) { throw '没有 UnityData 时只能使用 -LogicOnly。' }
    $netstandardRoot=Join-Path (Split-Path -Parent $dotnet) 'packs\NETStandard.Library.Ref'
    $netstandard=Get-ChildItem -LiteralPath $netstandardRoot -Directory -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$netstandard) { throw '没有 UnityData，也找不到 .NET Standard reference pack。' }
    $ref=Join-Path $netstandard.FullName 'ref\netstandard2.1\netstandard.dll'
    if (!(Test-Path -LiteralPath $ref -PathType Leaf)) { throw "Missing .NET Standard reference $ref" }
}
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
    $core='Relay.cs','Room.cs','EasyTierBridge.cs','Campaign.cs','Combat.cs','CombatFeedback.cs','Playcheck.cs','HudSizing.cs','FeelSpring.cs','BattleRecordFile.cs','BattleRecorder.cs','BotTactics.cs'
    foreach($file in Get-ChildItem -LiteralPath $source -Filter '*.cs' -File) {
        if($file.Name -in $core -or $file.Name -in @('LanWire.cs','ConsoleUI.cs','Visor.cs','Video.cs','Accessibility.cs')){
            Write-Host ($file.Name+' '+(Get-FileHash -LiteralPath $file.FullName).Hash.Substring(0,12))
        }
        [IO.File]::WriteAllText((Join-Path $assets $file.Name),[IO.File]::ReadAllText($file.FullName).Replace("`r`n","`n"))
    }
    $mscorlib=Join-Path (Split-Path -Parent $ref) 'mscorlib.dll'
    $runtimeRefs=@("/reference:$ref")
    if(Test-Path -LiteralPath $mscorlib -PathType Leaf){$runtimeRefs+="/reference:$mscorlib"}
    $flags=@('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/optimize+')+$runtimeRefs
    if($unityRoot){
        $flags+="/reference:$unityRoot\Managed\UnityEngine\Unity.Scripting.dll"
        $flags+='/define:UNITY_SCRIPTING'
    }
    if(!$LogicOnly){
        $managed=Join-Path $unityRoot 'Managed\UnityEngine'
        $requiredScripts=@('Unity.InputSystem','Unity.RenderPipelines.Core.Runtime','Unity.RenderPipelines.Universal.Runtime')
        $testScriptDir={
            param([string]$Dir)
            if(!$Dir -or !(Test-Path -LiteralPath $Dir -PathType Container)){return $false}
            foreach($name in $requiredScripts){
                if(!(Test-Path -LiteralPath (Join-Path $Dir "$name.dll") -PathType Leaf)){return $false}
            }
            return $true
        }
        $scripts=$null
        if($ScriptAssemblies){
            $candidate=(Resolve-Path -LiteralPath $ScriptAssemblies).Path
            if(!(& $testScriptDir $candidate)){throw "ScriptAssemblies 缺少必需 DLL: $candidate"}
            $scripts=$candidate
        } else {
            $localScripts=Join-Path $projectRoot 'Game\Library\ScriptAssemblies'
            if(& $testScriptDir $localScripts){
                $scripts=$localScripts
            } elseif ((Test-Path -LiteralPath (Join-Path $projectRoot '.git') -PathType Leaf) -and (Get-Command git -ErrorAction SilentlyContinue)) {
                $commonDir=(git -C $projectRoot rev-parse --git-common-dir 2>$null | Select-Object -First 1)
                $gitExit=$LASTEXITCODE
                $global:LASTEXITCODE=0
                if($gitExit -eq 0 -and $commonDir){
                    $commonPath=[IO.Path]::GetFullPath([IO.Path]::Combine($projectRoot, $commonDir.Trim()))
                    if((Split-Path -Leaf $commonPath) -eq '.git'){
                        $mainScripts=Join-Path (Split-Path -Parent $commonPath) 'Game\Library\ScriptAssemblies'
                        if(& $testScriptDir $mainScripts){
                            $scripts=$mainScripts
                            Write-Host "Reusing read-only ScriptAssemblies from $scripts"
                        }
                    }
                }
            }
        }
        if(!$scripts){
            throw "未找到包含 $($requiredScripts -join ', ') 的 Game\Library\ScriptAssemblies。请先在 Unity 打开工程或传入 -ScriptAssemblies。"
        }
        $refs=@(Get-ChildItem -LiteralPath $managed -File -Filter 'UnityEngine*.dll' | ForEach-Object { "/reference:$($_.FullName)" })
        foreach($name in $requiredScripts){
            $refs+="/reference:$scripts\$name.dll"
        }
        $sources=@(Get-ChildItem -LiteralPath $assets -File -Filter '*.cs' | ForEach-Object FullName)
        & $dotnet $csc @flags @refs /target:library "/out:$work\Review.dll" @sources
        if($LASTEXITCODE){throw 'Actual Unity API compilation failed.'}
        Write-Host "Unity API compile OK ($($sources.Count) files, no editor run)"
    }
    $files=@($core | ForEach-Object {Join-Path $assets $_})
    $tests=$PSScriptRoot
    & $dotnet $csc @flags /target:exe "/out:$work\Cases.exe" @files "$tests\Fixture.cs" "$tests\Cases.cs" "$tests\TimingCases.cs" "$tests\FeelCases.cs"
    if($LASTEXITCODE){throw 'Managed test compilation failed.'}
    & $dotnet $csc @flags /target:exe "/out:$work\RecordCases.exe" (Join-Path $assets 'BattleRecordFile.cs') "$tests\RecordCases.cs"
    if($LASTEXITCODE){throw 'Battle record test compilation failed.'}
    & $dotnet $csc @flags /target:exe "/out:$work\AiTacticsCases.exe" (Join-Path $assets 'BotTactics.cs') "$tests\Fixture.cs" "$tests\AiTacticsCases.cs"
    if($LASTEXITCODE){throw 'AI tactics test compilation failed.'}
    & $dotnet $csc @flags /target:exe "/out:$work\MoveFeelCases.exe" @files "$tests\Fixture.cs" "$tests\MoveFeelCases.cs"
    if($LASTEXITCODE){throw 'Move feel test compilation failed.'}
    if ($unityRoot) {
        Copy-Item -LiteralPath "$unityRoot\Managed\UnityEngine\Unity.Scripting.dll" -Destination $work
        & $mono "$work\Cases.exe"
        if($LASTEXITCODE){throw 'One or more review cases failed.'}
        & $mono "$work\RecordCases.exe"
        if($LASTEXITCODE){throw 'Battle record review cases failed.'}
        & $mono "$work\AiTacticsCases.exe"
        if($LASTEXITCODE){throw 'One or more AI tactics cases failed.'}
        & $mono "$work\MoveFeelCases.exe"
        if($LASTEXITCODE){throw 'Move feel review cases failed.'}
    } else {
        $runtimeVersion = ([version]$sdk.Name).ToString(2)
        $runtimeConfig = '{"runtimeOptions":{"tfm":"net' + $runtimeVersion + '","framework":{"name":"Microsoft.NETCore.App","version":"' + $runtimeVersion + '.0"}}}'
        [IO.File]::WriteAllText((Join-Path $work 'Cases.runtimeconfig.json'), $runtimeConfig)
        [IO.File]::WriteAllText((Join-Path $work 'RecordCases.runtimeconfig.json'), $runtimeConfig)
        [IO.File]::WriteAllText((Join-Path $work 'AiTacticsCases.runtimeconfig.json'), $runtimeConfig)
        [IO.File]::WriteAllText((Join-Path $work 'MoveFeelCases.runtimeconfig.json'), $runtimeConfig)
        & $dotnet "$work\Cases.exe"
        if($LASTEXITCODE){throw 'One or more review cases failed.'}
        & $dotnet "$work\RecordCases.exe"
        if($LASTEXITCODE){throw 'Battle record review cases failed.'}
        & $dotnet "$work\AiTacticsCases.exe"
        if($LASTEXITCODE){throw 'One or more AI tactics cases failed.'}
        & $dotnet "$work\MoveFeelCases.exe"
        if($LASTEXITCODE){throw 'Move feel review cases failed.'}
    }
} finally {
    Pop-Location
    foreach($key in $previous.Keys){[Environment]::SetEnvironmentVariable($key,$previous[$key])}
    $expected=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.check'))
    $resolved=(Resolve-Path -LiteralPath $work).Path
    if((Split-Path -Parent $resolved) -eq $expected -and (Split-Path -Leaf $resolved) -match '^run-[a-f0-9]{32}$'){
        Remove-Item -LiteralPath $resolved -Force -Recurse
    }
}
