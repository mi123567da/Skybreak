[CmdletBinding()]
param(
    [ValidateSet('Static','Logic','Wire','UnityCompile','RoomSmoke','All')]
    [string]$Task = 'All',
    [string]$Project = (Join-Path $PSScriptRoot '..'),
    [string]$UnityData,
    [string]$ScriptAssemblies,
    [string]$Binary,
    [ValidateSet('squad','full','duel')][string]$Scenario = 'duel',
    [ValidateRange(0,4)][int]$Stage = 0,
    [ValidateRange(20,120)][int]$Seconds = 35
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Project).Path

function Invoke-CiStep([string]$Name, [scriptblock]$Action) {
    Write-Host "`n=== $Name ===" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & $Action
    if ($LASTEXITCODE) { throw "$Name failed with exit code $LASTEXITCODE" }
    Write-Host "=== $Name passed ===" -ForegroundColor Green
}

function Invoke-RepositoryCheck {
    & (Join-Path $root 'Tools/VerifyRepository.ps1') -Project $root
}

function Invoke-AssetAudit {
    & (Join-Path $root 'Tools/AssetLoadingAudit.ps1') -Project $root | Out-Null
}

function Invoke-LogicCheck {
    $verify = Join-Path $root 'Tests/Verify.ps1'
    if ($UnityData) {
        if ($ScriptAssemblies) {
            & $verify -Project $root -UnityData $UnityData -ScriptAssemblies $ScriptAssemblies
        } else {
            & $verify -Project $root -UnityData $UnityData
        }
    } else {
        & $verify -Project $root -LogicOnly
    }
}

function Invoke-WireCheck {
    $wire = Join-Path $root 'Tests/WireLoopback.ps1'
    if ($UnityData) {
        & $wire -Project $root -UnityData $UnityData
    } else {
        & $wire -Project $root
    }
}

function Invoke-RoomCheck {
    if (!$Binary) { throw 'RoomSmoke 需要 -Binary 指向已存在的 Windows player。' }
    & (Join-Path $root 'Tests/RoomSmoke.ps1') -Binary $Binary -Scenario $Scenario -Stage $Stage -Seconds $Seconds
}

switch ($Task) {
    'Static' {
        Invoke-CiStep 'Repository static checks' { Invoke-RepositoryCheck }
        Invoke-CiStep 'Asset loading audit' { Invoke-AssetAudit }
    }
    'Logic' { Invoke-CiStep 'Logic regression' { Invoke-LogicCheck } }
    'Wire' { Invoke-CiStep 'TCP wire regression' { Invoke-WireCheck } }
    'UnityCompile' {
        if (!$UnityData) { throw 'UnityCompile 需要 -UnityData 指向 Unity Editor\Data。' }
        Invoke-CiStep 'Unity API compile and logic regression' { Invoke-LogicCheck }
    }
    'RoomSmoke' { Invoke-CiStep 'Local room smoke' { Invoke-RoomCheck } }
    'All' {
        Invoke-CiStep 'Repository static checks' { Invoke-RepositoryCheck }
        Invoke-CiStep 'Asset loading audit' { Invoke-AssetAudit }
        Invoke-CiStep 'Logic regression' { Invoke-LogicCheck }
        Invoke-CiStep 'TCP wire regression' { Invoke-WireCheck }
    }
}

Write-Output "CI task $Task passed. Build and package steps are explicit and are not part of All."
