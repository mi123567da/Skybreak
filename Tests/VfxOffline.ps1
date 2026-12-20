param(
    [string]$Source = (Join-Path $PSScriptRoot '..\Game\Assets\Skybreak\ImpactFX.cs'),
    [string]$Report = (Join-Path $PSScriptRoot '..\Reports\vfx-offline.log'),
    [string]$UnityData = 'F:\Unity Hub\6000.7.1f1\Editor\Data',
    [switch]$ExpectOptimized
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$sourcePath = (Resolve-Path -LiteralPath $Source).Path
$work = Join-Path $root 'Tests\.vfx-check'
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
[void](New-Item -ItemType Directory -Path $work)
[void](New-Item -ItemType Directory -Path (Split-Path -Parent $Report) -Force)
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$sdk = Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $dotnet) 'sdk') -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$csc = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$mono = Join-Path $UnityData 'MonoBleedingEdge\bin\mono.exe'
$refs = @('/reference:' + (Join-Path $UnityData 'NetStandard\ref\2.1.0\netstandard.dll'))
$refs += Get-ChildItem -LiteralPath (Join-Path $UnityData 'Managed\UnityEngine') -File -Filter 'UnityEngine*.dll' |
    ForEach-Object { '/reference:' + $_.FullName }
$refs += '/reference:' + (Join-Path $UnityData 'Managed\UnityEngine\Unity.Scripting.dll')
$refs += '/reference:' + (Join-Path $root 'Game\Library\ScriptAssemblies\Unity.RenderPipelines.Core.Runtime.dll')
$refs += '/reference:' + (Join-Path $root 'Game\Library\ScriptAssemblies\Unity.RenderPipelines.Universal.Runtime.dll')
$exe = Join-Path $work 'VfxOfflineHarness.exe'
$flags = @('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/optimize+',('/out:' + $exe),'/target:exe')
$sources = @($sourcePath, (Join-Path $PSScriptRoot 'VfxOfflineHarness.cs'))
$cachePath = Join-Path $root 'Game\Assets\Skybreak\RuntimeAssetCache.cs'
if (Test-Path -LiteralPath $cachePath -PathType Leaf) { $sources += $cachePath }
& $dotnet $csc @flags @refs @sources 2>&1 | Tee-Object -FilePath (Join-Path $work 'compile.log')
if ($LASTEXITCODE) { throw 'VFX offline harness compilation failed.' }
$oldMonoPath = $env:MONO_PATH
$env:MONO_PATH = (Join-Path $UnityData 'Managed\UnityEngine') + ';' + (Join-Path $UnityData 'Managed')
$oldExpected = $env:SKYBREAK_VFX_EXPECT_OPTIMIZED
if ($ExpectOptimized) { $env:SKYBREAK_VFX_EXPECT_OPTIMIZED = '1' } else { Remove-Item Env:SKYBREAK_VFX_EXPECT_OPTIMIZED -ErrorAction SilentlyContinue }
try {
    & $mono $exe 2>&1 | Tee-Object -FilePath $Report
    if ($LASTEXITCODE) { throw 'VFX offline harness failed.' }
} finally {
    $env:MONO_PATH = $oldMonoPath
    if ($null -eq $oldExpected) { Remove-Item Env:SKYBREAK_VFX_EXPECT_OPTIMIZED -ErrorAction SilentlyContinue }
    else { $env:SKYBREAK_VFX_EXPECT_OPTIMIZED = $oldExpected }
}
