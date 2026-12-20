using UnityEngine;
using UnityEditor;

namespace Skybreak.Editor
{
    // All finishes have dilated gutters. Preserve the exact sRGB texels and UV layout.
    sealed class FinishImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/Skybreak/Resources/", System.StringComparison.Ordinal)) return;
            var name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            if (!name.StartsWith("HullFinish", System.StringComparison.Ordinal) &&
                !name.StartsWith("GunFinish", System.StringComparison.Ordinal) &&
                name != "SuitFinish" && name != "SuitHit" && name != "SuitGuard") return;
            var t = (TextureImporter)assetImporter;
            t.textureType = TextureImporterType.Default;
            t.alphaSource = TextureImporterAlphaSource.None;
            t.sRGBTexture = true;
            t.isReadable = false;
            t.mipmapEnabled = true;
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 1;
            t.maxTextureSize = 2048;
            var pc = t.GetPlatformTextureSettings("Standalone");
            pc.overridden = true;
            pc.maxTextureSize = 2048;
            pc.format = TextureImporterFormat.BC7;
            pc.compressionQuality = 50;
            t.SetPlatformTextureSettings(pc);
        }
    }
}
