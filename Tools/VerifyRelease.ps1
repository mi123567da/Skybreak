[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$JsonOutput
)
$ErrorActionPreference='Stop'

function Fail([string]$Message){ throw "Release verification failed: $Message" }
function Normalize-Entry([string]$Name){
    $value=$Name.Replace('\','/')
    if([IO.Path]::IsPathRooted($value) -or $value.StartsWith('/') -or $value -match '(^|/)\.\.(\/|$)'){Fail "unsafe archive entry '$Name'"}
    return $value.TrimStart('./')
}
function Get-ReleaseRoot([string]$Folder){
    $dirs=@(Get-ChildItem -LiteralPath $Folder -Directory)
    if($dirs.Count -eq 1 -and $dirs[0].Name -match '^Skybreak-v\d+\.\d+\.\d+-Windows-x64$'){return $dirs[0]}
    if((Split-Path -Leaf $Folder) -match '^Skybreak-v\d+\.\d+\.\d+-Windows-x64$'){return Get-Item -LiteralPath $Folder}
    Fail 'expected one Skybreak-v<version>-Windows-x64 root directory'
}
function Test-ReleaseDirectory([string]$Folder,[string]$SourceLabel){
    $root=Get-ReleaseRoot $Folder
    $name=$root.Name
    if($name -notmatch '^Skybreak-v(?<version>\d+\.\d+\.\d+)-Windows-x64$'){Fail "invalid package root '$name'"}
    $version=$Matches.version
    $required=@(
        'Skybreak.exe',
        'Skybreak_Data/data.unity3d',
        'Skybreak_Data/Managed/Assembly-CSharp.dll',
        'Skybreak_Data/Managed/Unity.Scripting.dll',
        'Skybreak_Data/RuntimeInitializeOnLoads.json',
        'UnityPlayer.dll',
        'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll',
        'Skybreak-DX11.cmd',
        'Play.txt'
    )
    $missing=@($required | Where-Object {!(Test-Path -LiteralPath (Join-Path $root.FullName $_) -PathType Leaf)})
    if($missing.Count){Fail ('missing required files: '+($missing -join ', '))}
    $zero=@($required | Where-Object {(Get-Item -LiteralPath (Join-Path $root.FullName $_)).Length -le 0})
    if($zero.Count){Fail ('empty required files: '+($zero -join ', '))}
    $play=Get-Content -Raw -LiteralPath (Join-Path $root.FullName 'Play.txt')
    $versionPattern=[regex]::Escape($version)
    if($play -notmatch "(?m)SKYBREAK\s+$versionPattern\s+Windows x64"){
        Fail "Play.txt does not declare version $version"
    }
    $manifestPath=Join-Path $root.FullName 'release-manifest.json'
    $manifestPresent=Test-Path -LiteralPath $manifestPath -PathType Leaf
    $manifestChecked=$false
    if($manifestPresent){
        $manifest=Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
        if([string]$manifest.version -ne $version){Fail 'release-manifest version mismatch'}
        $manifestFiles=@($manifest.files)
        foreach($item in $manifestFiles){
            $relative=Normalize-Entry ([string]$item.path)
            $file=Join-Path $root.FullName $relative
            if(!(Test-Path -LiteralPath $file -PathType Leaf)){Fail "manifest file missing: $relative"}
            $actual=Get-FileHash -LiteralPath $file -Algorithm SHA256
            if($actual.Hash.ToLowerInvariant() -ne ([string]$item.sha256).ToLowerInvariant()){Fail "manifest hash mismatch: $relative"}
            if((Get-Item -LiteralPath $file).Length -ne [int64]$item.bytes){Fail "manifest size mismatch: $relative"}
        }
        $manifestChecked=$true
    }
    [ordered]@{
        source=$SourceLabel
        packageRoot=$name
        version=$version
        files=@(Get-ChildItem -LiteralPath $root.FullName -Recurse -File).Count
        bytes=(Get-ChildItem -LiteralPath $root.FullName -Recurse -File | Measure-Object Length -Sum).Sum
        manifestPresent=$manifestPresent
        manifestChecked=$manifestChecked
        requiredFiles=$required.Count
    }
}

$targetPath=(Resolve-Path -LiteralPath $Path).Path
$temp=$null
try{
    if((Get-Item -LiteralPath $targetPath).PSIsContainer){
        $result=Test-ReleaseDirectory $targetPath $targetPath
    }else{
        if([IO.Path]::GetExtension($targetPath) -ne '.zip'){Fail 'input must be a directory or .zip'}
        $sidecar="$targetPath.sha256"
        if(!(Test-Path -LiteralPath $sidecar -PathType Leaf)){Fail 'missing SHA-256 sidecar'}
        $line=(Get-Content -Raw -LiteralPath $sidecar).Trim()
        if($line -notmatch '^(?<hash>[0-9a-fA-F]{64})\s+(?<name>\S+)$'){Fail 'invalid SHA-256 sidecar'}
        if($Matches.name -ne [IO.Path]::GetFileName($targetPath)){Fail "SHA-256 sidecar names '$($Matches.name)' instead of '$([IO.Path]::GetFileName($targetPath))'"}
        $actual=(Get-FileHash -LiteralPath $targetPath -Algorithm SHA256).Hash
        if($actual -ine $Matches.hash){Fail "archive SHA-256 mismatch. actual=$actual declared=$($Matches.hash)"}
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive=[IO.Compression.ZipFile]::OpenRead($targetPath)
        try{
            $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach($entry in $archive.Entries){if(!$seen.Add((Normalize-Entry $entry.FullName))){Fail "duplicate archive entry: $($entry.FullName)"}}
        }finally{$archive.Dispose()}
        $temp=Join-Path ([IO.Path]::GetTempPath()) ('Skybreak-QA-'+[Guid]::NewGuid().ToString('N'))
        [IO.Directory]::CreateDirectory($temp) | Out-Null
        Expand-Archive -LiteralPath $targetPath -DestinationPath $temp -Force
        $result=Test-ReleaseDirectory $temp $targetPath
        $result.archiveSha256=(Get-FileHash -LiteralPath $targetPath -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $json=$result | ConvertTo-Json -Depth 6
    if($JsonOutput){$json | Set-Content -LiteralPath $JsonOutput -Encoding utf8}
    $json
}catch{
    Write-Error $_.Exception.Message
    exit 1
}finally{
    if($temp -and (Test-Path -LiteralPath $temp)){Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue}
}
