# Compile and run the offline high-load & chaos stress suite against unmodified Relay/Room/Combat/Playcheck.
# Run with pwsh 7. No NuGet, Unity Editor, network sockets, or game process.
param(
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [Parameter(Mandatory)][string]$UnityData
)
$ErrorActionPreference = 'Stop'
$source = Join-Path (Resolve-Path -LiteralPath $Project).Path 'Game\Assets\Skybreak'
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$sdk = Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $dotnet) 'sdk') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Missing .NET SDK' }
$csc = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$mono = Join-Path $UnityData 'MonoBleedingEdge\bin\mono.exe'
$ref = Join-Path $UnityData 'NetStandard\ref\2.1.0\netstandard.dll'
$scriptingRef = Join-Path $UnityData 'Managed\UnityEngine\Unity.Scripting.dll'
if (!(Test-Path -LiteralPath $mono)) { throw "Missing standalone Mono at $mono" }
if (!(Test-Path -LiteralPath $ref)) { throw "Missing NetStandard ref at $ref" }
if (!(Test-Path -LiteralPath $scriptingRef)) { throw "Missing Unity.Scripting.dll at $scriptingRef" }

$work = Join-Path $PSScriptRoot ('.check\stress-' + [Guid]::NewGuid().ToString('N'))
$assets = Join-Path $work 'Game\Assets\Skybreak'
[void][IO.Directory]::CreateDirectory($assets)
$settings = @{
    TEMP = $work
    TMP = $work
    DOTNET_CLI_HOME = $work
    DOTNET_NOLOGO = '1'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_ENABLEDIAGNOSTICS = '0'
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
}
$previous = @{}
Push-Location -LiteralPath $work
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    $core = 'Relay.cs', 'Room.cs', 'EasyTierBridge.cs', 'Campaign.cs', 'Combat.cs', 'CombatFeedback.cs', 'Playcheck.cs', 'HudSizing.cs', 'FeelSpring.cs', 'BattleRecordFile.cs', 'BattleRecorder.cs', 'BotTactics.cs'
    foreach ($name in $core) {
        $filePath = Join-Path $source $name
        Write-Host ($name + ' ' + (Get-FileHash -LiteralPath $filePath).Hash.Substring(0, 12))
        [IO.File]::WriteAllText((Join-Path $assets $name), [IO.File]::ReadAllText($filePath).Replace("`r`n", "`n"))
    }
    $flags = @('/nologo', '/noconfig', '/nostdlib+', '/langversion:9.0', '/optimize+', '/define:UNITY_SCRIPTING', "/reference:$ref", "/reference:$scriptingRef")
    $files = @($core | ForEach-Object { Join-Path $assets $_ })
    $tests = $PSScriptRoot
    & $dotnet $csc @flags /target:exe "/out:$work\StressCases.exe" @files "$tests\Fixture.cs" "$tests\StressCases.cs"
    if ($LASTEXITCODE) { throw 'Managed stress suite compilation failed.' }
    Copy-Item -LiteralPath $scriptingRef -Destination $work
    & $mono "$work\StressCases.exe"
    if ($LASTEXITCODE) { throw 'One or more stress cases failed.' }
} finally {
    Pop-Location
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
    $expected = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.check'))
    if (Test-Path -LiteralPath $work) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        if ((Split-Path -Parent $resolved) -eq $expected -and (Split-Path -Leaf $resolved) -match '^stress-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Force -Recurse
        }
    }
}
