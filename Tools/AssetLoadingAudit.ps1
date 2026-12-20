[CmdletBinding()]
param(
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [string]$Reference = 'HEAD',
    [string]$Output
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Project).Path
$runtimeRoot = Join-Path $root 'Game\Assets\Skybreak'

function Read-RevisionFile([string]$relative, [string]$revision) {
    $value = & git -C $root show ("{0}:{1}" -f $revision, ($relative -replace '\\','/')) 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return ($value -join "`n")
}

function Read-CurrentFile([string]$relative) {
    $path = Join-Path $root ($relative -replace '/', '\')
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    return [IO.File]::ReadAllText($path)
}

function Measure-Source([string]$revision) {
    $resourceLoads = 0
    $shaderFinds = 0
    $preloads = 0
    $owners = 0
    $files = @()
    $sourceFiles = Get-ChildItem -LiteralPath $runtimeRoot -Filter '*.cs' -File
    foreach ($file in $sourceFiles) {
        $relative = 'Game/Assets/Skybreak/' + $file.Name
        $text = if ($revision) { Read-RevisionFile $relative $revision } else { Read-CurrentFile $relative }
        if ($null -eq $text) { continue }
        $files += $file.Name
        if ($file.Name -eq 'RuntimeAssetCache.cs') { continue }
        $resourceLoads += [regex]::Matches($text, 'Resources\.Load(?:Async)?\s*<').Count
        $shaderFinds += [regex]::Matches($text, 'Shader\.Find\s*\(').Count
        $preloads += [regex]::Matches($text, 'RuntimeAssetCache\.Preload\s*<').Count
        $owners += [regex]::Matches($text, 'RuntimeStageAssets').Count
    }
    if (!$revision) {
        $cache = Read-CurrentFile 'Game/Assets/Skybreak/RuntimeAssetCache.cs'
        if ($cache) { $preloads += [regex]::Matches($cache, 'Resources\.LoadAsync\s*<').Count }
    }
    [pscustomobject]@{
        sourceFiles = $files.Count
        directResourceLoadCallsites = $resourceLoads
        directShaderFindCallsites = $shaderFinds
        asyncPreloadCallsites = $preloads
        runtimeStageOwnershipReferences = $owners
    }
}

$required = @(
    'Cockpit.shader', 'SkyDome.shader',
    'GunFinish.png', 'GunFinish_ForgeSignal.png', 'GunFinish_Saltline.png', 'GunFinish_Nightfall.png',
    'HullFinish.png', 'HullFinish1.png', 'HullFinish2.png', 'HullFinish3.png', 'HullFinish4.png',
    'SuitFinish.png', 'SuitHit.png', 'SuitGuard.png'
)
$resourceDir = Join-Path $runtimeRoot 'Resources'
$missing = @($required | Where-Object { !(Test-Path -LiteralPath (Join-Path $resourceDir $_) -PathType Leaf) })
$stagePrefabs = @(Get-ChildItem -LiteralPath (Join-Path $root 'Game\Assets\Resources\Stages') -Filter '*.prefab' -File -ErrorAction SilentlyContinue)
$buildText = Read-CurrentFile 'Game/Assets/Editor/SkyBuild.cs'
$lz4 = [bool]($buildText -match 'BuildOptions\.CompressWithLz4')
$current = Measure-Source $null
$baseline = Measure-Source $Reference

$result = [ordered]@{
    generatedAt = (Get-Date).ToUniversalTime().ToString('o')
    project = $root
    reference = $Reference
    baseline = $baseline
    current = $current
    requiredResourceCount = $required.Count
    missingRequiredResources = $missing
    generatedStagePrefabCount = $stagePrefabs.Count
    buildUsesLz4 = $lz4
    verdict = if ($missing.Count -eq 0 -and $current.directResourceLoadCallsites -eq 0 -and $lz4) { 'PASS' } else { 'FAIL' }
}
$json = $result | ConvertTo-Json -Depth 6
if ($Output) {
    $destination = [IO.Path]::GetFullPath($Output)
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    [IO.File]::WriteAllText($destination, $json + [Environment]::NewLine)
}
$json
if ($result.verdict -ne 'PASS') { exit 1 }
