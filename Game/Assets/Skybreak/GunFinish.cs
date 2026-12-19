using System;
using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    /// <summary>Converts ViewGun's 32-entry Ink UVs once, before Mesh.SetUVs.</summary>
    public static class GunFinish
    {
        // 8 x 8 cells of 256 px. The 34 px guard covers a half texel at LOD 6.
        // Use box mips 0..6 only and anisoLevel 1 (see HANDOFF.md).
        public const int SafeMipCount = 7;
        const float Pixel = 1f / 2048f;

        static int Root(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        static void Join(int[] parent, int i, int j)
        {
            int a = Root(parent, i), b = Root(parent, j);
            if (a < b) parent[b] = a;
            else if (b < a) parent[a] = b;
        }

        // A Part gives each flat face its own vertices. Join by INDEX, never by
        // position. Reverse winding, shared fan centres and shuffled triangles
        // all get a single projection without touching the original triangles.
        public static void Remap(List<Vector3> vertices, List<Vector3> normals,
                                 List<Vector2> uv, List<int> indices)
        {
            int count = vertices.Count;
            if (count != normals.Count || count != uv.Count || indices.Count % 3 != 0)
                throw new ArgumentException("GunFinish requires matching vertex streams and complete triangles.");
            if (count == 0) return;

            int[] root = new int[count], next = new int[count];
            for (int i = 0; i < count; ++i) root[i] = i;
            for (int i = 0; i < indices.Count; i += 3)
            {
                int first = indices[i];
                Join(root, first, indices[i + 1]);
                Join(root, first, indices[i + 2]);
            }
            // Roots are always the lowest index. 0 therefore works as a
            // list terminator even for the first face. No per-face allocations.
            for (int i = count - 1; i >= 0; --i)
            {
                int r = Root(root, i);
                if (r == i) continue;
                next[i] = next[r];
                next[r] = i;
            }
            for (int i = 0; i < count; ++i)
                if (root[i] == i) Face(i, next, vertices, normals[i], uv);
        }

        // Bottom right in the PNG is an 8 x 4 palette of constant chips. Zero
        // UV derivatives keep fine print, the collimator and gas perfectly flat.
        static void Solid(int first, int[] next, List<Vector2> uv, int ink)
        {
            Vector2 chip = new Vector2((1568 + (ink & 7) * 64) * Pixel,
                                       (224 - (ink >> 3) * 64) * Pixel);
            int i = first;
            do { uv[i] = chip; i = next[i]; } while (i != 0);
        }

        static void Face(int first, int[] next, List<Vector3> points, Vector3 normal,
                         List<Vector2> uv)
        {
            int ink = Mathf.Clamp((int)(uv[first].x * 32f), 0, 31);
            if ((ink >= 16 && ink <= 22) || ink == 29 ||
                normal.sqrMagnitude < .5f || next[first] == 0)
            {
                Solid(first, next, uv, ink);
                return;
            }

            // Orient the light lip upwards on end plates, along +Z on top faces.
            Vector3 up = Mathf.Abs(normal.y) > .93f ? Vector3.forward : Vector3.up;
            Vector3 u = Vector3.Cross(normal, up).normalized;
            Vector3 v = Vector3.Cross(u, normal);
            Vector3 origin = points[first];
            int i = first, n = 0;
            float longest = 0, shortest = float.MaxValue;
            do
            {
                int j = next[i];
                float edge = (points[j == 0 ? first : j] - points[i]).sqrMagnitude;
                longest = Mathf.Max(longest, edge);
                shortest = Mathf.Min(shortest, edge);
                ++n;
                i = j;
            } while (i != 0);

            // Use opposing edge pairs for sloping ribs, rotated rods and lofts.
            if (n == 4)
            {
                int b = next[first], c = next[b], d = next[c];
                Vector3 ab = points[b] - origin + (points[c] - points[d]);
                Vector3 bc = points[c] - points[b] + (points[d] - origin);
                Vector3 axis = ab.sqrMagnitude >= bc.sqrMagnitude ? ab : bc;
                Vector3 side = Vector3.Cross(axis, normal);
                if (side.sqrMagnitude > 1e-10f)
                {
                    side = side.normalized;
                    if (Vector3.Dot(side, v) < 0) side = side * -1f;
                    v = side;
                    u = Vector3.Cross(normal, v);
                }
            }

            float l = 0, r = 0, btm = 0, top = 0;
            Vector3 center = Vector3.zero;
            i = first;
            do
            {
                Vector3 p = points[i] - origin;
                center += points[i];
                float x = Vector3.Dot(p, u), y = Vector3.Dot(p, v);
                l = Mathf.Min(l, x); r = Mathf.Max(r, x);
                btm = Mathf.Min(btm, y); top = Mathf.Max(top, y);
                i = next[i];
            } while (i != 0);
            center *= 1f / n;
            float w = r - l, h = top - btm;
            float major = Mathf.Max(w, h), minor = Mathf.Min(w, h);
            // Part positions are in metres. Keep the V2/V3 digit segments flat.
            if (minor < .0025f || major < .006f)
            {
                Solid(first, next, uv, ink);
                return;
            }

            float aspect = major / minor;
            bool turned = n >= 6 && longest < 1.8f * shortest && aspect < 1.4f;
            bool stock = ink < 4 && center.y < -.075f &&
                         (center.z < -.165f || (center.y < -.12f && center.z < -.04f));
            // V2 face/strip banks 0..31, V3 banks 32..47 (Flax is print only).
            int tile = ink < 16 ? ink : 32 + (ink - 23) - (ink > 29 ? 1 : 0);
            int disc = ink >= 1 && ink <= 4 ? 47 + ink : ink == 9 ? 52 : ink == 30 ? 53 : -1;
            int plate = ink == 2 ? 58 : ink == 3 ? 59 : ink == 23 ? 60 : ink == 28 ? 61 : -1;
            float cy = 128, ry = 94;
            bool rotate = false;
            if (turned && disc >= 0) tile = disc;
            else if (stock && aspect < 2.75f) tile = 54 + ink;
            else if (!turned && n == 8 && aspect < 1.9f && plate >= 0) tile = plate;
            else if (aspect > 1.7f)
            {
                // Three strip heights share one cell and the same Ink.
                tile += ink < 16 ? 16 : 8;
                rotate = h > w;
                if (aspect > 6.7f) { cy = 210; ry = 10; }
                else if (aspect > 3.35f) { cy = 156; ry = 20; }
                else { cy = 74; ry = 40; }
            }

            float cx = (tile & 7) * 256 + 128;
            cy += (tile >> 3) * 256;
            i = first;
            do
            {
                Vector3 p = points[i] - origin;
                float a = 2f * (Vector3.Dot(p, u) - l) / w - 1f;
                float b = 2f * (Vector3.Dot(p, v) - btm) / h - 1f;
                float x = rotate ? b : a, y = rotate ? -a : b;
                uv[i] = new Vector2((cx + 94f * x) * Pixel, 1f - (cy - ry * y) * Pixel);
                i = next[i];
            } while (i != 0);
        }
    }
}
