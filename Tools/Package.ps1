# Run with PowerShell 7 after Skybreak > Build Windows.
[CmdletBinding()]
param(
    [string]$Source=(Join-Path $PSScriptRoot '..\Builds\Windows'),
    [string]$Output=(Join-Path $PSScriptRoot '..\Artifacts')
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$verify=Join-Path $PSScriptRoot 'VerifyRepository.ps1'
& $verify -Project $root | Out-Host
$Source=(Resolve-Path -LiteralPath $Source).Path
$Output=[IO.Path]::GetFullPath($Output)
$settings=Join-Path $PSScriptRoot '..\Game\ProjectSettings\ProjectSettings.asset'
$version=([regex]::Match([IO.File]::ReadAllText($settings),'(?m)^  bundleVersion: ([0-9]+\.[0-9]+\.[0-9]+)\s*$')).Groups[1].Value
if(!$version){throw 'Missing version in Unity ProjectSettings'}
$name="Skybreak-v$version-Windows-x64"
$destination=Join-Path $Output $name
$archive="$destination.zip"
if((Test-Path $destination) -or (Test-Path $archive)){throw 'Package exists. Choose a new output directory or bump the version.'}
$required=@('Skybreak.exe','Skybreak_Data\data.unity3d','Skybreak_Data\Managed\Assembly-CSharp.dll','UnityPlayer.dll','MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll')
foreach($file in $required){
    if(!(Test-Path -LiteralPath (Join-Path $Source $file) -PathType Leaf)){throw "Missing player file $file"}
}
[void][IO.Directory]::CreateDirectory($destination)
$allowedDirectories=@('D3D12','MonoBleedingEdge','Skybreak_Data')
$allowedFiles=@('Skybreak.exe','UnityCrashHandler64.exe')
$ignoredRootItems=@('Skybreak_BurstDebugInformation_DoNotShipItWithYourGame','Skybreak_BackUpThisFolder_ButDontShipItWithYourGame')
foreach($item in Get-ChildItem -LiteralPath $Source){
    if($item.PSIsContainer){
        if($item.Name -in $ignoredRootItems){continue}
        if($item.Name -notin $allowedDirectories){throw "Unexpected player directory would be omitted: $($item.Name)"}
    }elseif($item.Name -notin $allowedFiles -and $item.Extension -ne '.dll'){
        throw "Unexpected player file would be omitted: $($item.Name)"
    }
    Copy-Item -LiteralPath $item.FullName -Destination $destination -Recurse
}
Copy-Item -LiteralPath "$PSScriptRoot\Play.txt" -Destination $destination
Copy-Item -LiteralPath "$PSScriptRoot\Skybreak-DX11.cmd" -Destination $destination
$packagedPlay=Get-Content -LiteralPath (Join-Path $destination 'Play.txt') -Raw
if($packagedPlay -notmatch "(?m)^断空\s+/\s+SKYBREAK\s+$([regex]::Escape($version))\s+Windows x64\s*$"){
    throw "Packaged Play.txt does not match version $version"
}

$staged=@(Get-ChildItem -LiteralPath $destination -Recurse -File -Force)
$forbidden=@($staged | Where-Object {
    $relative=[IO.Path]::GetRelativePath($destination,$_.FullName).Replace('\','/')
    $_.Extension -in '.cs','.meta','.unity','.asset','.prefab','.pdb' -or
    $relative -match '(^|/)((Assets)|(ProjectSettings)|(Packages)|(Library)|(Temp))/'
})
if($forbidden.Count){
    throw "Package contains source or editor-only files: $($forbidden[0].FullName)"
}
$contentsManifest="$destination.SHA256SUMS"
& (Join-Path $PSScriptRoot 'HashManifest.ps1') -Path $destination -Output $contentsManifest | Out-Host
[IO.Compression.ZipFile]::CreateFromDirectory($destination,$archive,[IO.Compression.CompressionLevel]::Optimal,$true)
$sum=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$archive.sha256",$sum+"  "+$name+".zip"+[Environment]::NewLine)
[pscustomobject]@{
    Package=$archive
    PackageSha256="$archive.sha256"
    ContentsSha256=$contentsManifest
    Version=$version
    Length=(Get-Item -LiteralPath $archive).Length
    SHA256=$sum
}

