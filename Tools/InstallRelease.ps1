[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][string]$Destination,
    [string]$BackupRoot
)
$ErrorActionPreference='Stop'
$archive=(Resolve-Path -LiteralPath $Archive).Path
$destination=[IO.Path]::GetFullPath($Destination)
$parent=[IO.Path]::GetDirectoryName($destination)
if(!$parent){throw 'Destination must have a parent directory'}
[IO.Directory]::CreateDirectory($parent) | Out-Null
if(!$BackupRoot){$BackupRoot=Join-Path $parent 'Skybreak-backups'}
$BackupRoot=[IO.Path]::GetFullPath($BackupRoot)
[IO.Directory]::CreateDirectory($BackupRoot) | Out-Null

$preflight=Join-Path $PSScriptRoot 'VerifyRelease.ps1'
& pwsh -NoProfile -File $preflight -Path $archive | Out-Host
if($LASTEXITCODE){throw 'Archive preflight failed. Existing installation was not changed.'}

$running=@(Get-CimInstance Win32_Process -Filter "Name='Skybreak.exe'" -ErrorAction SilentlyContinue | Where-Object {
    $_.ExecutablePath -and ([IO.Path]::GetFullPath($_.ExecutablePath)).StartsWith($destination,[StringComparison]::OrdinalIgnoreCase)
})
if($running.Count){throw "Skybreak is running from the destination. Close it before upgrading. PID(s): $($running.ProcessId -join ',')"}

$stage=Join-Path $parent ('.Skybreak-install-'+[Guid]::NewGuid().ToString('N'))
$old=$null
$backup=$null
try{
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    Expand-Archive -LiteralPath $archive -DestinationPath $stage -Force
    $roots=@(Get-ChildItem -LiteralPath $stage -Directory | Where-Object Name -Match '^Skybreak-v\d+\.\d+\.\d+-Windows-x64$')
    if($roots.Count -ne 1){throw 'Archive must contain exactly one release root'}
    $newRoot=$roots[0].FullName
    if(Test-Path -LiteralPath $destination){
        if(!(Get-Item -LiteralPath $destination).PSIsContainer){throw 'Destination exists and is not a directory'}
        $backup=Join-Path $BackupRoot ((Split-Path -Leaf $destination)+'-before-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
        if($PSCmdlet.ShouldProcess($destination,'move old installation to backup')){Move-Item -LiteralPath $destination -Destination $backup}
        $old=$backup
    }
    if($PSCmdlet.ShouldProcess($destination,'install validated release')){Move-Item -LiteralPath $newRoot -Destination $destination}
    $result=[ordered]@{archive=$archive;destination=$destination;backup=$backup;status='installed'}
    $result | ConvertTo-Json | Write-Output
}catch{
    if($backup -and !(Test-Path -LiteralPath $destination) -and (Test-Path -LiteralPath $backup)){Move-Item -LiteralPath $backup -Destination $destination -ErrorAction SilentlyContinue}
    throw
}finally{
    if(Test-Path -LiteralPath $stage){Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue}
}
