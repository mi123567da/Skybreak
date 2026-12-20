[CmdletBinding()]
param(
    [string]$Candidate = '01-forge-signal'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'Game'
$asset = Join-Path $project 'Assets\Skybreak\Resources\GunFinish.png'
$base = Join-Path $root '00-base-rollback\GunFinish.png'
$source = Join-Path $root "candidates\$Candidate\Game\Assets\Skybreak\Resources\GunFinish.png"
$probe = Join-Path $project 'Assets\Editor\NightBatchSkinProbe.cs'
$log = Join-Path $root "validation\unity-load-$Candidate.log"
if (!(Test-Path -LiteralPath $source)) { throw "Missing candidate $Candidate" }
$probeBody = @'
using System;
using UnityEditor;
using UnityEngine;

namespace NightBatch
{
    public static class SkinProbe
    {
        public static void Check()
        {
            const string path = "Assets/Skybreak/Resources/GunFinish.png";
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var resource = Resources.Load<Texture2D>("GunFinish");
            if (importer == null || texture == null || resource == null)
                throw new Exception("GunFinish asset or Resources.Load result is missing");
            var standalone = importer.GetPlatformTextureSettings("Standalone");
            Debug.Log($"[SKIN] size={texture.width}x{texture.height} mip={texture.mipmapCount} importerMip={importer.mipmapEnabled} filter={importer.filterMode} wrap={importer.wrapMode} standalone={standalone.format} overridden={standalone.overridden} compression={importer.textureCompression}");
            if (texture.width != 2048 || texture.height != 2048 || texture.mipmapCount < 7 || !importer.mipmapEnabled)
                throw new Exception("Unexpected texture dimensions or mip chain");
            if (importer.filterMode != FilterMode.Trilinear || importer.wrapMode != TextureWrapMode.Clamp)
                throw new Exception("Unexpected filter or wrap mode");
            EditorApplication.Exit(0);
        }
    }
}
'@
try {
    Copy-Item -LiteralPath $source -Destination $asset -Force
    Set-Content -LiteralPath $probe -Value $probeBody -Encoding UTF8
    $unity = 'F:\Unity Hub\6000.7.1f1\Editor\Unity.exe'
    $arguments = @(
        '-batchmode', '-nographics', '-quit',
        '-projectPath', "`"$project`"",
        '-executeMethod', 'NightBatch.SkinProbe.Check',
        '-logFile', "`"$log`""
    )
    $unityProcess = Start-Process -FilePath $unity -ArgumentList $arguments -PassThru
    Wait-Process -Id $unityProcess.Id
    $code = $unityProcess.ExitCode
    if ($code -ne 0) { throw "Unity probe failed for $Candidate with exit code $code" }
    Write-Output "[probe] $Candidate PASS"
}
finally {
    Copy-Item -LiteralPath $base -Destination $asset -Force
    if (Test-Path -LiteralPath $probe) { Remove-Item -LiteralPath $probe -Force }
    if (Test-Path -LiteralPath ($probe + '.meta')) { Remove-Item -LiteralPath ($probe + '.meta') -Force }
}
