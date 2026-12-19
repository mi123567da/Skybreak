using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    // Call once before SetUVs in Forge.Finish. All three albedos share this layout.
    internal static class SuitFinish
    {
        const float Texel = 1f / 512f;

        // Top-left 64px cell in Ink order. 51 holds four solid 32px colours.
        // The upper-left 8x8 of each patch is the exact palette value.
        static readonly int[] Primary = { 0, 2, 4, 6, 16, 32, 18, 33, 20, 22, 34, 35, 51, 51, 51, 48, 50, 51, 38 };
        static readonly int[] Trim = { 40, 41, 42, 43, 44, 32, 45, 33, 46, 47, 34, 35, 51, 51, 51, 36, 50, 51, 38 };

        static Vector2 At(int cell, float x, float y)
        {
            // PNG row zero is at the top. Unity UV origin is at the bottom.
            return new Vector2(((cell & 7) * 64 + x) * Texel, 1f - ((cell >> 3) * 64 + y) * Texel);
        }

        static int Ink(Vector2 point)
        {
            float u = point.x * 32f;
            int k = (int)u;
            return point.y == .5f && (uint)k < Primary.Length && u == k + .5f ? k : -1;
        }

        static Vector2 Swatch(int k)
        {
            if (Primary[k] != 51) return At(Primary[k], 4f, 4f);
            return At(51, k == 13 || k == 17 ? 48f : 16f, k >= 14 ? 48f : 16f);
        }

        static void Flat(List<Vector2> uv, int first, int count, int ink)
        {
            Vector2 value = Swatch(ink);
            for (int i = first; i < first + count; ++i) uv[i] = value;
        }

        // The distant Forge already omits the fine geometry. Pin its UV derivatives
        // to zero so even subpixel faces never sample a neighbouring palette cell.
        internal static void Remap(List<Vector3> vertices, List<Vector3> normals,
                                   List<Vector2> uv, List<int> panels, bool distant)
        {
            if (!distant) { Remap(vertices, normals, uv, panels); return; }
            for (int i = 0; i < uv.Count; ++i)
            {
                int ink = Ink(uv[i]);
                if (ink >= 0) uv[i] = Swatch(ink);
            }
        }

        internal static void Remap(List<Vector3> vertices, List<Vector3> normals,
                                   List<Vector2> uv, List<int> panels)
        {
            if (vertices.Count != uv.Count || normals.Count != uv.Count || panels.Count % 3 != 0) return;

            // Every Forge.Face / Cap owns a consecutive span. Both windings of a
            // fan reuse its first vertex. Process it once, never per triangle.
            for (int t = 0; t < panels.Count; )
            {
                int first = panels[t], start = t;
                bool fan = true;
                int n = 2;
                do
                {
                    int b = panels[t + 1] - first, c = panels[t + 2] - first;
                    fan &= (b == n - 1 && c == n) || (b == n && c == n - 1);
                    ++n;
                    t += 3;
                } while (t < panels.Count && panels[t] == first);
                if (!fan || first < 0 || first > uv.Count - n) continue;

                int k = Ink(uv[first]);
                if (k < 0) continue;
                bool uniform = true;
                for (int j = 1; j < n; ++j) uniform &= Ink(uv[first + j]) == k;
                if (!uniform) continue;

                if (Primary[k] == 51) Flat(uv, first, n, k);
                else if (n == 4)
                {
                    if (k == 0 && TryVisor(vertices, uv, panels, start, first))
                    {
                        t = start + 6 * 7 * 6;
                        continue;
                    }
                    Quad(vertices, uv, first, k);
                }
                else if (n > 4) Cap(vertices, normals[first], uv, first, n, k);
                else Flat(uv, first, n, k); // Plume triangles
            }
        }

        // Five connected strips, then the two brow returns, for each of the
        // six visor facets. Verify the whole run before changing any UV.
        static bool TryVisor(List<Vector3> v, List<Vector2> uv, List<int> tri, int t, int i)
        {
            if (i + 168 > uv.Count || t + 252 > tri.Count ||
                Ink(uv[i + 8]) != 8 || Ink(uv[i + 12]) != 13) return false;
            for (int f = 0; f < 6; ++f)
            {
                int a = i + f * 28;
                if (f != 0 && v[a] != v[a - 27]) return false;
                bool outer = f == 0 || f == 5;
                for (int s = 0; s < 7; ++s)
                {
                    int p = a + s * 4, q = t + (f * 7 + s) * 6;
                    int k = s == 1 ? (outer ? 0 : 7) : s == 2 ? (outer ? 8 : 12) :
                            s == 3 ? (f == 2 ? 14 : 13) : s == 5 ? 3 : 0;
                    if (tri[q] != p || tri[q + 1] != p + 1 || tri[q + 2] != p + 2 ||
                        tri[q + 3] != p || tri[q + 4] != p + 2 || tri[q + 5] != p + 3) return false;
                    for (int j = 0; j < 4; ++j) if (Ink(uv[p + j]) != k) return false;
                    if (s > 0 && s < 5 && (v[p] != v[p - 1] || v[p + 1] != v[p - 2])) return false;
                }
            }
            for (int f = 0; f < 6; ++f)
            {
                int a = i + f * 28;
                float x0 = 16.5f + 223f * f / 6f, x1 = 16.5f + 223f * (f + 1) / 6f;
                float y0 = 111.5f;
                for (int s = 0; s < 5; ++s)
                {
                    float h = s == 0 ? .115f : s == 1 ? .47f : s == 2 ? .72f : s == 3 ? .827f : 1f;
                    float y1 = 111.5f - 95f * h;
                    int p = a + s * 4;
                    uv[p] = At(52, x0, y0); uv[p + 1] = At(52, x1, y0);
                    uv[p + 2] = At(52, x1, y1); uv[p + 3] = At(52, x0, y1);
                    y0 = y1;
                }
                Quad(v, uv, a + 20, 3);
                Quad(v, uv, a + 24, 0);
            }
            return true;
        }

        static void Quad(List<Vector3> p, List<Vector2> uv, int i, int k)
        {
            Vector3 a = p[i], b = p[i + 1], c = p[i + 2], d = p[i + 3];
            Vector3 ab = (b - a + c - d) * .5f, ad = (d - a + c - b) * .5f;
            float w = ab.magnitude, h = ad.magnitude;
            float narrow = Mathf.Min(w, h), wide = Mathf.Max(w, h);
            // Includes all strokes of the serial number, thin bevel sides and LEDs.
            if (narrow <= .0095f || wide < .028f || k == 16)
            {
                Flat(uv, i, 4, k);
                return;
            }
            bool plate = Primary[k] < 32 && narrow >= .053f && wide >= .09f && wide < 2.75f * narrow;
            int cell = plate ? Primary[k] : Trim[k];
            // Keep broad panels upright. A narrow strip runs along its long edge.
            bool receiver = cell == 36 || cell == 38;
            bool swap = receiver || wide > 1.65f * narrow ? h > w : Mathf.Abs(ab.y) > Mathf.Abs(ad.y);
            Vector3 right = swap ? ad : ab, up = swap ? ab : ad;
            if (swap) { float tmp = w; w = h; h = tmp; }
            float mid = plate ? 64f : 32f;
            float midX = receiver ? 64f : mid;
            float radius = plate ? 47.5f : 23.5f;
            float density = plate ? 510f : 355f;
            float x = Mathf.Min(receiver ? 55.5f : radius, w * density);
            float y = Mathf.Min(radius, h * density);
            if (wide > narrow * 2f) y = Mathf.Min(y, x * (1.55f * h / w));
            if (up.y < -.001f || (Mathf.Abs(up.y) <= .001f && up.z > 0f)) y = -y;
            // Mirror paired plates about the centre of the rig.
            if (Mathf.Abs(right.x) > Mathf.Abs(right.z) ? right.x * (a.x + b.x + c.x + d.x) < 0f : right.z < 0f)
                x = -x;
            uv[i]     = At(cell, midX - x, mid + y);
            uv[i + 1] = At(cell, midX + (swap ? -x : x), mid + (swap ? -y : y));
            uv[i + 2] = At(cell, midX + x, mid - y);
            uv[i + 3] = At(cell, midX + (swap ? x : -x), mid + (swap ? y : -y));
        }

        static void Cap(List<Vector3> p, Vector3 normal, List<Vector2> uv, int i, int count, int k)
        {
            Vector3 centre = Vector3.zero;
            for (int j = i; j < i + count; ++j) centre += p[j];
            centre /= count;

            float least = float.MaxValue, most = 0f;
            for (int j = i; j < i + count; ++j)
            {
                float r = (p[j] - centre).sqrMagnitude;
                least = Mathf.Min(least, r);
                most = Mathf.Max(most, r);
            }
            if (most < .000625f) { Flat(uv, i, count, k); return; }
            bool round = least > most * .995f;
            int cell = round && k == 0 ? 58 : round && k == 15 ? 48 : round && k == 4 ? 59 : Trim[k];
            float mid = cell == 48 ? 64f : 32f;
            float midX = cell == 36 || cell == 38 ? 64f : mid;
            // Radius for tubes, edge tangent for octagonal lofts. One affine map
            // across the entire fan avoids pinwheels and diagonal UV seams.
            Vector3 u = (round ? p[i] - centre : p[i + 1] - p[i]).normalized;
            Vector3 v = Vector3.Cross(normal, u).normalized;
            float scale = (mid * .75f - .5f) / Mathf.Sqrt(most);
            for (int j = i; j < i + count; ++j)
            {
                Vector3 local = p[j] - centre;
                uv[j] = At(cell, midX + scale * Vector3.Dot(local, u), mid - scale * Vector3.Dot(local, v));
            }
        }
    }
}
