# Run with PowerShell 7 after Skybreak > Build Windows.
[CmdletBinding()]
param(
    [string]$Source=(Join-Path $PSScriptRoot '..\Builds\Windows'),
    [string]$Output=(Join-Path $PSScriptRoot '..\Artifacts')
)
$ErrorActionPreference='Stop'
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
foreach($item in Get-ChildItem -LiteralPath $Source){
    if($item.PSIsContainer){
        if($item.Name -notin 'D3D12','MonoBleedingEdge','Skybreak_Data'){continue}
    }elseif($item.Name -notin 'Skybreak.exe','UnityCrashHandler64.exe' -and $item.Extension -ne '.dll'){continue}
    Copy-Item -LiteralPath $item.FullName -Destination $destination -Recurse
}
Copy-Item -LiteralPath "$PSScriptRoot\Play.txt" -Destination $destination
Copy-Item -LiteralPath "$PSScriptRoot\Skybreak-DX11.cmd" -Destination $destination
[IO.Compression.ZipFile]::CreateFromDirectory($destination,$archive,[IO.Compression.CompressionLevel]::Optimal,$true)
$sum=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$archive.sha256",$sum+"  "+$name+".zip"+[Environment]::NewLine)
Get-Item -LiteralPath $archive | Select-Object Name,Length
$sum

