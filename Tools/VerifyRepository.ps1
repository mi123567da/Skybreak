[CmdletBinding()]
param(
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Project).Path
$errors = [System.Collections.Generic.List[string]]::new()

function Add-CheckError([string]$Message) {
    [void]$errors.Add($Message)
}

function Require-File([string]$RelativePath) {
    $path = Join-Path $root $RelativePath
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        Add-CheckError "缺少必需文件 $RelativePath"
    }
    return $path
}

function Read-ProjectText([string]$RelativePath) {
    $path = Require-File $RelativePath
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        return [IO.File]::ReadAllText($path)
    }
    return ''
}

$settingsText = Read-ProjectText 'Game/ProjectSettings/ProjectSettings.asset'
$versionMatch = [regex]::Match($settingsText, '(?m)^  bundleVersion: ([0-9]+\.[0-9]+\.[0-9]+)\s*$')
$version = $versionMatch.Groups[1].Value
if (!$version) { Add-CheckError 'ProjectSettings.asset 没有有效的 bundleVersion' }
if ($ExpectedVersion -and $version -ne $ExpectedVersion) {
    Add-CheckError "版本 $version 与显式期望值 $ExpectedVersion 不一致"
}

$projectVersionText = Read-ProjectText 'Game/ProjectSettings/ProjectVersion.txt'
$projectVersion = (($projectVersionText -split "`r?`n") | Where-Object { $_ -match '^m_EditorVersion:' } | Select-Object -First 1).Trim()
if ($projectVersion -notmatch '^m_EditorVersion: 6000\.7\.1f1$') {
    Add-CheckError "Unity 编辑器版本不是 6000.7.1f1，实际为 $projectVersion"
}

$buildScript = Read-ProjectText 'Game/Assets/Editor/SkyBuild.cs'
$declaredVersion = (Read-ProjectText 'VERSION').Trim()
if ($declaredVersion -ne $version) {
    Add-CheckError "VERSION 的版本 $declaredVersion 与 ProjectSettings 的版本 $version 不一致"
}
$changelog = Read-ProjectText 'CHANGELOG.md'
$latest = [regex]::Match($changelog, '(?m)^## ([0-9]+\.[0-9]+\.[0-9]+)\b').Groups[1].Value
if ($latest -ne $version) { Add-CheckError "CHANGELOG.md 最新版本 $latest 与项目版本 $version 不一致" }
if ($buildScript -notmatch 'PlayerSettings\.bundleVersion\s*=\s*ReadProjectVersion\(\)' -or
    $buildScript -match 'PlayerSettings\.bundleVersion\s*=\s*"') {
    Add-CheckError "SkyBuild.cs 应使用 VERSION 设置构建版本"
}

$readmeText = Read-ProjectText 'README.md'
$readmeVersion = [regex]::Match($readmeText, '(?m)Windows x64.*?\*\*([0-9]+\.[0-9]+\.[0-9]+)\*\*').Groups[1].Value
if ($version -and $readmeVersion -ne $version) {
    Add-CheckError "README.md 的 Windows x64 版本 $readmeVersion 与 ProjectSettings 的版本 $version 不一致"
}

$playText = Read-ProjectText 'Tools/Play.txt'
$playVersion = [regex]::Match($playText, '(?m)^断空\s+/\s+SKYBREAK\s+([0-9]+\.[0-9]+\.[0-9]+)\s+Windows x64\s*$').Groups[1].Value
if ($version -and $playVersion -ne $version) {
    Add-CheckError "Tools/Play.txt 的版本 $playVersion 与 ProjectSettings 的版本 $version 不一致"
}

$sceneSettings = Read-ProjectText 'Game/ProjectSettings/EditorBuildSettings.asset'
if ($sceneSettings -notmatch '(?ms)enabled:\s*1\s*\r?\n\s*path:\s*Assets/Scenes/Relay09\.unity') {
    Add-CheckError 'EditorBuildSettings.asset 没有启用 Relay09.unity'
}
Require-File 'Game/Assets/Scenes/Relay09.unity' | Out-Null

$requiredResources = @(
    'Game/Assets/Skybreak/Resources/GunFinish.png',
    'Game/Assets/Skybreak/Resources/GunFinish_ForgeSignal.png',
    'Game/Assets/Skybreak/Resources/GunFinish_Saltline.png',
    'Game/Assets/Skybreak/Resources/GunFinish_Nightfall.png',
    'Game/Assets/Skybreak/Resources/HullFinish.png',
    'Game/Assets/Skybreak/Resources/HullFinish1.png',
    'Game/Assets/Skybreak/Resources/HullFinish2.png',
    'Game/Assets/Skybreak/Resources/HullFinish3.png',
    'Game/Assets/Skybreak/Resources/HullFinish4.png',
    'Game/Assets/Skybreak/Resources/SuitFinish.png',
    'Game/Assets/Skybreak/Resources/SuitGuard.png',
    'Game/Assets/Skybreak/Resources/SuitHit.png'
)
foreach ($resource in $requiredResources) { Require-File $resource | Out-Null }

$assetRoot = Join-Path $root 'Game/Assets'
if (Test-Path -LiteralPath $assetRoot -PathType Container) {
    $assetFiles = @(Get-ChildItem -LiteralPath $assetRoot -Recurse -File -Force)
    foreach ($file in $assetFiles | Where-Object Extension -ne '.meta') {
        $meta = "$($file.FullName).meta"
        if (!(Test-Path -LiteralPath $meta -PathType Leaf)) {
            Add-CheckError "Unity 资源缺少 .meta $($file.FullName.Substring($root.Length + 1))"
        }
    }
    foreach ($directory in @(Get-ChildItem -LiteralPath $assetRoot -Recurse -Directory -Force)) {
        $meta = "$($directory.FullName).meta"
        if (!(Test-Path -LiteralPath $meta -PathType Leaf)) {
            Add-CheckError "Unity 目录缺少 .meta $($directory.FullName.Substring($root.Length + 1))"
        }
    }
    foreach ($meta in $assetFiles | Where-Object Extension -eq '.meta') {
        $target = $meta.FullName.Substring(0, $meta.FullName.Length - 5)
        if (!(Test-Path -LiteralPath $target)) {
            Add-CheckError "存在孤立 .meta $($meta.FullName.Substring($root.Length + 1))"
        }
    }
}

$packageScript = Read-ProjectText 'Tools/Package.ps1'
if ($packageScript -notmatch '\$version\s*=') {
    Add-CheckError 'Tools/Package.ps1 没有从 ProjectSettings 读取版本'
}
if ($packageScript -notmatch 'Skybreak-v\$version-Windows-x64') {
    Add-CheckError 'Tools/Package.ps1 没有使用统一的 Windows x64 包名'
}
if ($packageScript -notmatch 'Play\.txt' -or $packageScript -notmatch 'Skybreak-DX11\.cmd') {
    Add-CheckError 'Tools/Package.ps1 没有复制试玩说明和 DX11 入口'
}

foreach ($relative in @(
    'Tools/CI.ps1',
    'Tools/BuildWindows.ps1',
    'Tools/HashManifest.ps1',
    'Tools/VerifyRelease.ps1',
    'Tools/InstallRelease.ps1',
    'Tests/Verify.ps1',
    'Tests/WireLoopback.ps1',
    '.github/workflows/ci.yml',
    'docs/build-ci.md'
)) { Require-File $relative | Out-Null }

if ($errors.Count) {
    throw "仓库静态核验失败:`n - " + ($errors -join "`n - ")
}

[pscustomobject]@{
    Check = 'Repository'
    Status = 'PASS'
    Version = $version
    UnityEditor = $projectVersion -replace '^m_EditorVersion:\s*', ''
    AssetFiles = @(Get-ChildItem -LiteralPath $assetRoot -Recurse -File -Force | Where-Object Extension -ne '.meta').Count
    ResourceFiles = $requiredResources.Count
}
