[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$Output
)

$ErrorActionPreference = 'Stop'
$resolved = (Resolve-Path -LiteralPath $Path).Path
$item = Get-Item -LiteralPath $resolved

if (!$Output) {
    $Output = if ($item.PSIsContainer) { "$resolved.SHA256SUMS" } else { "$resolved.sha256" }
}
$outputPath = [IO.Path]::GetFullPath($Output)

if ($item.PSIsContainer) {
    $base = $resolved
    $files = @(Get-ChildItem -LiteralPath $base -Recurse -File -Force | Where-Object FullName -ne $outputPath)
} else {
    $base = Split-Path -Parent $resolved
    $files = @($item)
}

$lines = foreach ($file in $files | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath($base, $file.FullName).Replace('\', '/')
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $relative"
}

[void][IO.Directory]::CreateDirectory((Split-Path -Parent $outputPath))
[IO.File]::WriteAllLines($outputPath, @($lines), [Text.UTF8Encoding]::new($false))
Write-Output "SHA256SUMS $outputPath ($($files.Count) files)"
