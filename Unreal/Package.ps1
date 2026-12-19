#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateNotNullOrEmpty()]
    [string] $EnginePath,

    [ValidateNotNullOrEmpty()]
    [string] $Project,

    [ValidateSet('Development', 'Shipping')]
    [string] $Configuration = 'Development',

    [string] $OutputDirectory,
    [switch] $DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-SkyBuildTool {
    param([string] $Tool, [string[]] $ToolArguments)

    if ($DryRun) {
        $quoted = foreach ($part in (@($Tool) + $ToolArguments)) {
            "'" + $part.Replace("'", "''") + "'"
        }
        Write-Output ('& ' + ($quoted -join ' '))
        return
    }

    & $Tool @ToolArguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Tool failed with exit code $LASTEXITCODE."
    }
}

# Accept either the UE installation directory or its Engine subdirectory.
$engine = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EnginePath)
$engine = $engine.TrimEnd('\', '/')
if ((Split-Path -Leaf $engine) -ne 'Engine') {
    $engine = Join-Path $engine 'Engine'
}
if (-not $Project) {
    $Project = Join-Path $PSScriptRoot 'Skybreak.uproject'
}
$projectFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Project)
$projectRoot = Split-Path -Parent $projectFile
if ((Split-Path -Leaf $projectFile) -ne 'Skybreak.uproject') {
    throw 'Pass the path to Skybreak.uproject with -Project.'
}
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $projectRoot "Saved\Packages\Win64-$Configuration"
}
$archive = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$build = Join-Path $engine 'Build\BatchFiles\Build.bat'
$uat = Join-Path $engine 'Build\BatchFiles\RunUAT.bat'
$versionFile = Join-Path $engine 'Build\Build.version'

if (-not $DryRun) {
    foreach ($required in @($build, $uat, $versionFile, $projectFile,
            (Join-Path $projectRoot 'Source\SkybreakEditor.Target.cs'),
            (Join-Path $projectRoot 'Source\Skybreak.Target.cs'),
            (Join-Path $projectRoot 'Source\Skybreak\Skybreak.Build.cs'),
            (Join-Path $projectRoot 'Source\Skybreak\SkyMatch.h'),
            (Join-Path $projectRoot 'Source\Skybreak\SkyMatch.cpp'),
            (Join-Path $projectRoot 'Config\DefaultEngine.ini'))) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
            throw "Required file missing: $required"
        }
    }
    $version = Get-Content -LiteralPath $versionFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($version.MajorVersion -ne 5 -or $version.MinorVersion -ne 7) {
        throw "Expected Unreal Engine 5.7. Check $versionFile."
    }
}

# The cook loads the project's editor module even for a Shipping game.
Invoke-SkyBuildTool -Tool $build -ToolArguments @(
    'SkybreakEditor', 'Win64', 'Development', "-Project=$projectFile",
    '-WaitMutex', '-NoHotReloadFromIDE'
)
Invoke-SkyBuildTool -Tool $uat -ToolArguments @(
    'BuildCookRun', "-project=$projectFile", '-nop4', '-unattended', '-utf8output',
    '-platform=Win64', "-clientconfig=$Configuration", '-build', '-cook',
    '-map=/Engine/Maps/Entry', '-stage', '-pak', '-package', '-archive',
    "-archivedirectory=$archive"
)

if ($DryRun) { return }
$launcher = Join-Path $archive 'Windows\Skybreak.exe'
if (-not (Test-Path -LiteralPath $launcher -PathType Leaf)) {
    throw "BuildCookRun returned success but the packaged launcher is missing: $launcher"
}
Write-Output "Packaged launcher: $launcher"
