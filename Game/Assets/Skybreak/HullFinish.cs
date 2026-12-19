using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    // UV0 for the single 2048px HullFinish sRGB atlas. All rectangles below use
    // PNG coordinates (Y down), including texel centres. Called only at mesh build.
    public static class HullFinish
    {
        const float Texel = 1f / 2048;

        // Keep remaps within Arena.Surface's groups 0..11, 12..14 and 15..17.
        // The optional 18-entry table is supplied by the map, not allocated here.
        public static void Append(List<Vector2> uv, int paint, Vector3 a, Vector3 b,
            Vector3 c, Vector3 d, bool triangle, float foot = 1, float crown = 1,
            int[] remap = null)
        {
            if (remap != null) paint = remap[paint];
            float x0, y0, x1, y1;
            bool rotate = false, acrossHeight = false;
            if (paint >= 15)
            {
                // Unlit Mint, Lamp, Red. Zero derivatives, no edge or foot tint.
                x0 = x1 = 1951.5f + (paint == 16 ? 64 : 0);
                y0 = y1 = 1951.5f + (paint == 17 ? 64 : 0);
            }
            else
            {
                // Foot/crown refer to the original two palette rows, not RGB gains.
                bool basePanel = foot == .12f;
                bool wall = foot == .55f;
                float w = triangle ? 0 : (d - a).sqrMagnitude;
                float h = triangle ? 0 : (b - a).sqrMagnitude;
                bool narrow = w < .52f * .52f || h < .42f * .42f || (foot == 1 && h < .52f * .52f);
                bool band = narrow || (basePanel ? w > 18*h || h > 12*w :
                                      wall ? w > 64*h || h > 25*w : w > 12*h || h > 12*w);
                if (triangle || band || crown != 1 || (!basePanel && !wall && foot != 1))
                {
                    // One continuous unpatterned ramp per paint. All triangles
                    // of a standard cap hit exactly the same texel.
                    x0 = x1 = 1600 + (paint & 3) * 128;
                    int row = 1568 + (paint >> 2) * 128;
                    y0 = row + 63 * (1 - Mathf.Clamp01(crown));
                    y1 = row + 63 * (1 - Mathf.Clamp01(foot));
                    // Smooth return across the short axis. Tiny pieces, fan caps
                    // and nonstandard gradients sample the untouched centre.
                    if (band && !triangle && crown == 1 && (basePanel || wall || foot == 1) &&
                        w >= .08f*.08f && h >= .08f*.08f && (w > .36f || h > .36f) &&
                        (w > 4*h || h > 4*w))
                    {
                        x0 -= 32; x1 += 31;
                        acrossHeight = w > h;
                    }
                }
                else
                {
                    int x = (paint & 3) * 512, y = (paint >> 2) * 512;
                    if (basePanel)
                    {
                        x0 = x + 32; x1 = x + 303; y0 = y + 208; y1 = y + 367;
                    }
                    else if (wall && w > 7 * h)
                    {
                        x0 = x + 32; x1 = x + 479; y0 = y + 400; y1 = y + 479;
                    }
                    else if (wall && h > 1.15f * w)
                    {
                        x0 = x + 336; x1 = x + 479; y0 = y + 32; y1 = y + 207;
                    }
                    else if (wall)
                    {
                        x0 = x + 32; x1 = x + 303; y0 = y + 32; y1 = y + 175;
                    }
                    else
                    {
                        // Isotropic cap/tilted plate. Keep the long axis along U.
                        rotate = h > w;
                        x0 = x + 336; x1 = x + 479; y0 = y + 240; y1 = y + 367;
                    }
                }
            }
            float l = (x0 + .5f) * Texel, r = (x1 + .5f) * Texel;
            float top = 1 - (y0 + .5f) * Texel, bottom = 1 - (y1 + .5f) * Texel;
            if (acrossHeight)
            {
                uv.Add(new Vector2(r, bottom)); uv.Add(new Vector2(l, top));
                uv.Add(new Vector2(l, top)); uv.Add(new Vector2(r, bottom));
            }
            else if (rotate)
            {
                uv.Add(new Vector2(l, top)); uv.Add(new Vector2(r, top));
                uv.Add(new Vector2(r, bottom)); uv.Add(new Vector2(l, bottom));
            }
            else
            {
                uv.Add(new Vector2(l, bottom)); uv.Add(new Vector2(l, top));
                uv.Add(new Vector2(r, top));
                if (!triangle) uv.Add(new Vector2(r, bottom));
            }
        }
    }
}
