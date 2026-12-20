[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$UnityEditor,
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [switch]$Execute
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Project).Path
$game = Join-Path $root 'Game'
$unity = (Resolve-Path -LiteralPath $UnityEditor).Path
$projectVersion = (((Get-Content -LiteralPath (Join-Path $game 'ProjectSettings/ProjectVersion.txt') -Raw) -split "`r?`n") |
    Where-Object { $_ -match '^m_EditorVersion:' } | Select-Object -First 1).Trim()

if (!(Test-Path -LiteralPath $unity -PathType Leaf) -or [IO.Path]::GetFileName($unity) -ne 'Unity.exe') {
    throw "UnityEditor 必须指向 Unity.exe，实际为 $UnityEditor"
}
if ($projectVersion -notmatch '^m_EditorVersion: 6000\.7\.1f1$') {
    throw "项目要求 Unity 6000.7.1f1，实际为 $projectVersion"
}

& (Join-Path $PSScriptRoot 'VerifyRepository.ps1') -Project $root | Out-Host

$buildDirectory = Join-Path $root 'Builds/Windows'
$logDirectory = Join-Path $root 'Local/BuildLogs'
$log = Join-Path $logDirectory ("windows-{0}.log" -f [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))

if (!$Execute) {
    [pscustomobject]@{
        Action = 'DRY-RUN'
        Unity = $unity
        Project = $game
        Output = Join-Path $buildDirectory 'Skybreak.exe'
        Log = $log
        Command = 'Unity -batchmode -quit -nographics -buildTarget StandaloneWindows64 -executeMethod Skybreak.Editor.SkyBuild.Windows'
    }
    Write-Warning '未传入 -Execute，未启动 Unity，也未写入 Builds。'
    return
}

if (Test-Path -LiteralPath $buildDirectory) {
    $existing = @(Get-ChildItem -LiteralPath $buildDirectory -Force -ErrorAction SilentlyContinue)
    if ($existing.Count) {
        throw "拒绝覆盖已有构建目录 $buildDirectory。请使用一个空的 worktree 或先人工保存并清理候选输出。"
    }
}
[void][IO.Directory]::CreateDirectory($buildDirectory)
[void][IO.Directory]::CreateDirectory($logDirectory)

$argString = '-batchmode -quit -nographics -projectPath "{0}" -buildTarget StandaloneWindows64 -executeMethod Skybreak.Editor.SkyBuild.Windows -logFile "{1}"' -f $game, $log
Push-Location -LiteralPath $game
try {
    $proc = Start-Process -FilePath $unity -ArgumentList $argString -PassThru -Wait
    if ($proc.ExitCode -ne 0) { throw "Unity build failed with exit code $($proc.ExitCode). See $log" }
} finally {
    Pop-Location
}

if (!(Test-Path -LiteralPath (Join-Path $buildDirectory 'Skybreak.exe') -PathType Leaf)) {
    throw "Unity returned successfully but did not create $buildDirectory\Skybreak.exe"
}
Write-Output "Build candidate created at $buildDirectory"
