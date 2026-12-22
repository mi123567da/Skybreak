# Run with PowerShell 7 after Skybreak > Build Windows.
[CmdletBinding()]
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\Builds\Windows'),
    [string]$Output = (Join-Path $PSScriptRoot '..\Artifacts')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$verify = Join-Path $PSScriptRoot 'VerifyRepository.ps1'
& $verify -Project $root | Out-Host

$Source = (Resolve-Path -LiteralPath $Source).Path
$Output = [IO.Path]::GetFullPath($Output)
$settings = Join-Path $PSScriptRoot '..\Game\ProjectSettings\ProjectSettings.asset'
$version = ([regex]::Match([IO.File]::ReadAllText($settings), '(?m)^  bundleVersion: ([0-9]+\.[0-9]+\.[0-9]+)\s*$')).Groups[1].Value
if (!$version) { throw 'Missing version in Unity ProjectSettings' }

$name = "Skybreak-v$version-Windows-x64"
$destination = Join-Path $Output $name
$archive = "$destination.zip"
$part = "$archive.part"
$archiveSha = "$archive.sha256"
$archiveShaPart = "$archiveSha.part"
$contentsManifest = "$destination.SHA256SUMS"
$manifestPath = Join-Path $destination 'release-manifest.json'

foreach ($existing in @($destination, $archive, $part, $archiveSha, $archiveShaPart, $contentsManifest)) {
    if (Test-Path -LiteralPath $existing) {
        throw "Package output or temporary file already exists: $existing. Choose a new output directory or bump the version."
    }
}

$required = @(
    'Skybreak.exe',
    'Skybreak_Data\data.unity3d',
    'Skybreak_Data\Managed\Assembly-CSharp.dll',
    'Skybreak_Data\Managed\Unity.Scripting.dll',
    'Skybreak_Data\RuntimeInitializeOnLoads.json',
    'UnityPlayer.dll',
    'MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll'
)
foreach ($file in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $Source $file) -PathType Leaf)) {
        throw "Missing player file $file"
    }
}

$utilities = @('Play.txt', 'Skybreak-DX11.cmd', 'VerifyRelease.ps1', 'InstallRelease.ps1')
foreach ($utility in $utilities) {
    $path = Join-Path $PSScriptRoot $utility
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing release utility $utility"
    }
}

$createdDestination = $false
$createdManifest = $false
$createdPart = $false
$createdArchive = $false
$createdArchiveShaPart = $false

try {
    [void][IO.Directory]::CreateDirectory($destination)
    $createdDestination = $true

    $allowedDirectories = @('D3D12', 'MonoBleedingEdge', 'Skybreak_Data')
    $allowedFiles = @('Skybreak.exe', 'UnityCrashHandler64.exe')
    $ignoredRootItems = @('Skybreak_BurstDebugInformation_DoNotShipItWithYourGame', 'Skybreak_BackUpThisFolder_ButDontShipItWithYourGame')
    foreach ($item in Get-ChildItem -LiteralPath $Source) {
        if ($item.PSIsContainer) {
            if ($item.Name -in $ignoredRootItems) { continue }
            if ($item.Name -notin $allowedDirectories) {
                throw "Unexpected player directory would be omitted: $($item.Name)"
            }
        } elseif ($item.Name -notin $allowedFiles -and $item.Extension -ne '.dll') {
            throw "Unexpected player file would be omitted: $($item.Name)"
        }
        Copy-Item -LiteralPath $item.FullName -Destination $destination -Recurse
    }

    foreach ($utility in $utilities) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $utility) -Destination $destination
    }

    # Optional portable EasyTier sidecar (--no-tun, zero-UAC cross-network room-code multiplayer)
    $easyTierSrc = Join-Path $PSScriptRoot 'EasyTier'
    if (Test-Path -LiteralPath (Join-Path $easyTierSrc 'easytier-core.exe') -PathType Leaf) {
        Copy-Item -LiteralPath $easyTierSrc -Destination (Join-Path $destination 'EasyTier') -Recurse
    }

    $packagedPlay = Get-Content -LiteralPath (Join-Path $destination 'Play.txt') -Raw
    if ($packagedPlay -notmatch "(?m)^断空\s+/\s+SKYBREAK\s+$([regex]::Escape($version))\s+Windows x64\s*$") {
        throw "Packaged Play.txt does not match version $version"
    }

    $staged = @(Get-ChildItem -LiteralPath $destination -Recurse -File -Force)
    $forbidden = @($staged | Where-Object {
        $relative = [IO.Path]::GetRelativePath($destination, $_.FullName).Replace('\', '/')
        $_.Extension -in '.cs', '.meta', '.unity', '.asset', '.prefab', '.pdb' -or
        $relative -match '(^|/)((Assets)|(ProjectSettings)|(Packages)|(Library)|(Temp))/'
    })
    if ($forbidden.Count) {
        throw "Package contains source or editor-only files: $($forbidden[0].FullName)"
    }

    $manifest = [ordered]@{
        format = 1
        product = 'Skybreak'
        version = $version
        package = $name
        files = @($staged | Sort-Object FullName | ForEach-Object {
            [ordered]@{
                path = [IO.Path]::GetRelativePath($destination, $_.FullName).Replace('\', '/')
                bytes = $_.Length
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        })
    }
    $utf8NoBom = [Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5) + [Environment]::NewLine, $utf8NoBom)

    # Generate SHA256SUMS after release-manifest.json so it covers every file inside the archive.
    & (Join-Path $PSScriptRoot 'HashManifest.ps1') -Path $destination -Output $contentsManifest | Out-Host
    $createdManifest = $true

    $createdPart = $true
    [IO.Compression.ZipFile]::CreateFromDirectory($destination, $part, [IO.Compression.CompressionLevel]::Optimal, $true)
    Move-Item -LiteralPath $part -Destination $archive
    $createdPart = $false
    $createdArchive = $true

    $sum = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    $createdArchiveShaPart = $true
    [IO.File]::WriteAllText($archiveShaPart, $sum + '  ' + $name + '.zip' + [Environment]::NewLine, $utf8NoBom)
    Move-Item -LiteralPath $archiveShaPart -Destination $archiveSha
    $createdArchiveShaPart = $false

    [pscustomobject]@{
        Package = $archive
        PackageSha256 = $archiveSha
        ContentsSha256 = $contentsManifest
        ReleaseManifest = $manifestPath
        Version = $version
        Length = (Get-Item -LiteralPath $archive).Length
        SHA256 = $sum
    }
} catch {
    if ($createdArchiveShaPart -and (Test-Path -LiteralPath $archiveShaPart)) {
        Remove-Item -LiteralPath $archiveShaPart -Force -ErrorAction SilentlyContinue
    }
    if ($createdPart -and (Test-Path -LiteralPath $part)) {
        Remove-Item -LiteralPath $part -Force -ErrorAction SilentlyContinue
    }
    if (!$createdArchive) {
        if ($createdManifest -and (Test-Path -LiteralPath $contentsManifest)) {
            Remove-Item -LiteralPath $contentsManifest -Force -ErrorAction SilentlyContinue
        }
        if ($createdDestination -and (Test-Path -LiteralPath $destination)) {
            Remove-Item -LiteralPath $destination -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    throw
}
