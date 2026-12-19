#if UNITY_EDITOR
using System.IO;
using UnityEngine;

namespace Skybreak
{
    public static partial class Arena
    {
        // This is an editor-only baking layer. The player uses the saved StageN prefab
        // and its existing BC7 sheet. Never enable CPU readback on the nine live maps.
        sealed partial class Station
        {
            Color32[] finishPixels;
            int deckPrints, casePrints, signPrints;

            void ReadFinish()
            {
                string key = "HullFinish" + (variant == 0 ? "" : variant.ToString());
                string file = Path.Combine(Application.dataPath, "Skybreak/Resources", key + ".png");
                var source = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
                try
                {
                    if (!source.LoadImage(File.ReadAllBytes(file), false) ||
                        source.width != Sheet || source.height != Sheet)
                        throw new InvalidDataException("Invalid finish sheet " + key);
                    finishPixels = source.GetPixels32();
                }
                finally { Object.DestroyImmediate(source); }
            }

            // Read only a flat, calibrated 144 x 128 cap from the new Image artwork.
            // Keep pressed contours, contact shading and the original printed ink on top.
            partial void Decorate(RectInt area, int patch, int layer)
            {
                if (finishPixels == null) ReadFinish();
                if (layer == 0) deckPrints++;
                else if (layer == 1) casePrints++;
                else signPrints++;
                int u = (patch & 3) * 512 + 336;
                int v = Sheet - ((patch >> 2) * 512 + 240 + 128);
                Color32 nominal = Swatch(patch);
                int weight = layer == 0 ? 85 : layer == 1 ? 95 : 37;
                for (int row = 0; row < area.height; ++row)
                {
                    int sy = v + (2 * row + 1) * 128 / (2 * area.height);
                    int dst = (area.y + row) * Sheet + area.x;
                    for (int col = 0; col < area.width; ++col)
                    {
                        int sx = u + (2 * col + 1) * 144 / (2 * area.width);
                        Color32 sample = finishPixels[sy * Sheet + sx];
                        Color32 b = pixels[dst + col];
                        b.r = (byte)Mathf.Clamp(b.r + (sample.r - nominal.r) * weight / 100, 0, 255);
                        b.g = (byte)Mathf.Clamp(b.g + (sample.g - nominal.g) * weight / 100, 0, 255);
                        b.b = (byte)Mathf.Clamp(b.b + (sample.b - nominal.b) * weight / 100, 0, 255);
                        pixels[dst + col] = b;
                    }
                }
            }

            partial void EndDecoration()
            {
                finishPixels = null;
                if (deckPrints != 120 || casePrints < 3)
                    throw new InvalidDataException("Incomplete printed enamel for stage " + variant);
                Debug.Log($"[ENAMEL] stage={variant} floor={deckPrints} casings={casePrints} signs={signPrints}");
            }
        }
    }
}
#endif
