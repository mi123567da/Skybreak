# Standalone TCP regression suite. PowerShell 7 and a local .NET SDK, no restore.
param(
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [string]$UnityData,
    [switch]$RecoveryOnly
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath (Join-Path $Project 'Game\Assets\Skybreak\LanWire.cs')).Path
$hash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
$text = [IO.File]::ReadAllText($source)

# Fail closed if the binding code changes. Force loopback even for the default Host() call.
$binding = 'listener.Bind(new IPEndPoint(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, port));'
if (!$text.Contains($binding) -or [regex]::Matches($text, '\.\s*Bind\s*\(').Count -ne 1) {
    throw 'Review the LanWire listener before running. Expected exactly one known bind site.'
}
$localText = $text.Replace($binding, 'listener.Bind(new IPEndPoint(IPAddress.Loopback, port));')
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$base = Split-Path -Parent $dotnet
$sdk = Get-ChildItem -LiteralPath (Join-Path $base 'sdk') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Missing .NET SDK' }
$compiler = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$version = ([version]$sdk.Name).ToString(2)
if ($UnityData) {
    $UnityData = (Resolve-Path -LiteralPath $UnityData).Path
    $reference = Join-Path $UnityData 'NetStandard\ref\2.1.0\netstandard.dll'
    $mono = Join-Path $UnityData 'MonoBleedingEdge\bin\mono.exe'
    if (!(Test-Path -LiteralPath $mono)) { throw "Missing standalone Mono at $mono" }
} else {
    $reference = Join-Path $base 'packs\NETStandard.Library.Ref\2.1.0\ref\netstandard2.1\netstandard.dll'
}
if (!(Test-Path -LiteralPath $reference)) { throw "Missing .NET Standard 2.1 reference at $reference" }

$check = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.check'))
$work = Join-Path $check ('wire-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
$settings = @{
    TEMP = $work
    TMP = $work
    DOTNET_CLI_HOME = $work
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    DOTNET_NOLOGO = '1'
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    DOTNET_EnableDiagnostics = '0'
}
$previous = @{}
Push-Location -LiteralPath $work
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    Write-Output "LanWire.cs $source SHA256 $hash"
    Write-Output "Reference $reference"
    $flags = @('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/warnaserror+','/optimize+',"/reference:$reference")
    & $dotnet $compiler @flags /target:library "/out:$work\Original.dll" $source
    if ($LASTEXITCODE) { throw 'Unmodified LanWire compilation failed.' }
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $hash) {
        throw 'LanWire.cs changed during compilation. Run the suite again.'
    }
    Write-Output 'Original compiled. TCP tests use a temporary copy with the bind limited to 127.0.0.1.'
    $local = Join-Path $work 'LanWire.local.cs'
    [IO.File]::WriteAllText($local, $localText)
    $exe = Join-Path $work 'WireLoopback.exe'
    & $dotnet $compiler @flags /target:exe "/out:$exe" $local "$PSScriptRoot\WireLoopback.cs" "$PSScriptRoot\WireRecovery.cs"
    if ($LASTEXITCODE) { throw 'Loopback test compilation failed.' }
    $config = '{"runtimeOptions":{"tfm":"net' + $version + '","framework":{"name":"Microsoft.NETCore.App","version":"' + $version + '.0"}}}'
    [IO.File]::WriteAllText((Join-Path $work 'WireLoopback.runtimeconfig.json'), $config)
    $options = @()
    if ($RecoveryOnly) { $options += '--recovery-only' }
    Write-Output "Runtime .NET $version"
    & $dotnet $exe @options
    if ($LASTEXITCODE) { throw '.NET loopback tests failed.' }
    if ($UnityData) {
        Write-Output "Runtime $mono"
        & $mono $exe @options
        if ($LASTEXITCODE) { throw 'Mono loopback tests failed.' }
    }
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $hash) {
        throw 'LanWire.cs changed during testing. Run the suite again.'
    }
} finally {
    Pop-Location
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key])
    }
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $resolved) -eq $check -and (Split-Path -Leaf $resolved) -match '^wire-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
