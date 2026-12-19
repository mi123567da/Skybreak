using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    public static class Arena
    {
        // Menu shot in arena space: (8, 1.9, -8.5) looking at (1.4, 7.4, 6), vertical FOV 60.
        public static Vector3[] Build(Transform parent)
        {
            return new Station(parent).Generate();
        }

        // Each finish pass produces at most three renderers. The colour swatches
        // are sampled at texel centres, keeping every surface on stock URP shaders.
        const int Ink = 0, Hull = 1, Steel = 2, Edge = 3, Deck = 4, Tile = 5,
                  Pale = 6, White = 7, Rust = 8, Orange = 9, Gold = 10, Teal = 11,
                  Glass = 12, Cell = 13, Trim = 14, Mint = 15, Lamp = 16, Red = 17;
        static readonly int[] Paint = {
            0x101e2d, 0x253b50, 0x425970, 0x718694, 0x8d9ea7, 0x97a8af,
            0xc4cfcf, 0xfff3d9, 0xb73818, 0xff641e, 0xffb743, 0x107c82,
            0x16465d, 0x244578, 0x629daf, 0x52fff1, 0xfff7d4, 0xff522b
        };

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Quaternion Turn(float y) => Quaternion.Euler(0, y, 0);
        static Vector3 Rad(float a) => V(Mathf.Cos(a), 0, Mathf.Sin(a));

        sealed class Batch
        {
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> indices = new List<int>();

            public void Face(int paint, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool triangle)
            {
                int i = points.Count;
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                Vector2 swatch = new Vector2((paint + .5f) / Paint.Length, .5f);
                points.Add(a); points.Add(b); points.Add(c);
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                if (!triangle)
                {
                    points.Add(d);
                    indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
                }
                for (; i < points.Count; i++) { normals.Add(n); uv.Add(swatch); }
            }

            public void Flush(Transform root, Material mat, string label, bool luminous)
            {
                if (points.Count == 0) return;
                string id = label + " / " + mat.name;
                var mesh = new Mesh { name = id };
                if (points.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(points);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(indices, 0);
                mesh.UploadMeshData(true);
                var go = new GameObject(id);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = mat;
                if (luminous) renderer.shadowCastingMode = ShadowCastingMode.Off;
                points.Clear(); normals.Clear(); uv.Clear(); indices.Clear();
            }
        }

        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        sealed class Station
        {
            readonly Transform root;
            readonly GameObject solids;
            readonly Batch[] batches = { new Batch(), new Batch(), new Batch() };
            readonly Material[] surfaces = new Material[3];
            readonly Vector3[] rim = new Vector3[8];
            Vector3 origin;
            Quaternion frame = Quaternion.identity;
            static readonly Vector3 Up = Vector3.up;

            public Station(Transform parent)
            {
                root = new GameObject("RELAY 09  /  Heliostat field").transform;
                root.SetParent(parent, false);
                solids = new GameObject("Static hulls");
                solids.transform.SetParent(root, false);
                solids.layer = 0;
                var palette = new Texture2D(Paint.Length, 1, TextureFormat.RGBA32, false, false)
                {
                    name = "R09 / enamel", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                };
                for (int i = 0; i < Paint.Length; ++i)
                {
                    int h = Paint[i];
                    palette.SetPixel(i, 0, new Color32((byte)(h >> 16), (byte)(h >> 8), (byte)h, 255));
                }
                palette.Apply(false, true);
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
                for (int i = 0; i < surfaces.Length; ++i)
                {
                    var m = new Material(i == 2 ? unlit : lit);
                    m.name = i == 0 ? "Powder coat" : i == 1 ? "Anodised" : "Light guides";
                    m.SetTexture("_BaseMap", palette);
                    m.SetColor("_BaseColor", i == 2 ? new Color(1.75f, 1.75f, 1.75f, 1) : Color.white);
                    if (i != 2)
                    {
                        m.SetFloat("_Metallic", i == 0 ? .06f : .46f);
                        m.SetFloat("_Smoothness", i == 0 ? .29f : .68f);
                    }
                    surfaces[i] = m;
                }
            }

            void Finish(string name)
            {
                for (int i = 0; i < batches.Length; ++i)
                    batches[i].Flush(root, surfaces[i], name, i == 2);
                Set(Vector3.zero);
            }

            void Set(Vector3 p, float yaw = 0) { origin = p; frame = Turn(yaw); }
            Vector3 P(float x, float y, float z) => origin + frame * V(x, y, z);
            Batch Surface(int c) => batches[c >= Mint ? 2 : c >= Glass ? 1 : 0];

            void Quad(int c, Vector3 a, Vector3 b, Vector3 d, Vector3 e)
            {
                Surface(c).Face(c, origin + frame * a, origin + frame * b,
                    origin + frame * d, origin + frame * e, false);
            }

            void HullBox(Vector3 center, Vector3 size, Quaternion rotation)
            {
                GameObject host = solids;
                if (rotation != Quaternion.identity)
                {
                    host = new GameObject("Incline");
                    host.layer = 0;
                    host.transform.SetParent(solids.transform, false);
                    host.transform.localPosition = center;
                    host.transform.localRotation = rotation;
                    center = Vector3.zero;
                }
                var box = host.AddComponent<BoxCollider>();
                box.center = center;
                box.size = size;
            }

            // Only cardinal frames use this overload. All trims and paint stay non-solid.
            void Solid(float x, float y, float z, float w, float h, float d)
            {
                Vector3 size = frame * V(w, h, d);
                HullBox(P(x, y, z), V(Mathf.Abs(size.x), h, Mathf.Abs(size.z)), Quaternion.identity);
            }

            void Box(int c, float x, float y, float z, float w, float h, float d,
                     float bevel = 0, Quaternion? tilt = null)
            {
                Vector3 p = P(x, y, z);
                Quaternion q = tilt.HasValue ? frame * tilt.Value : frame;
                float a = w * .5f, b = d * .5f;
                Vector3 u = q * Up * h;
                p -= u * .5f;
                int count = bevel > 0 ? 8 : 4;
                if (count == 4)
                {
                    rim[0] = p + q * V(-a, 0, -b); rim[1] = p + q * V(a, 0, -b);
                    rim[2] = p + q * V(a, 0, b); rim[3] = p + q * V(-a, 0, b);
                }
                else
                {
                    float ax = a - bevel, bz = b - bevel;
                    rim[0] = p + q * V(-ax, 0, -b); rim[1] = p + q * V(ax, 0, -b);
                    rim[2] = p + q * V(a, 0, -bz); rim[3] = p + q * V(a, 0, bz);
                    rim[4] = p + q * V(ax, 0, b); rim[5] = p + q * V(-ax, 0, b);
                    rim[6] = p + q * V(-a, 0, bz); rim[7] = p + q * V(-a, 0, -bz);
                }
                Batch batch = Surface(c);
                for (int i = 0; i < count; ++i)
                {
                    Vector3 v = rim[i], t = rim[(i + 1) % count];
                    batch.Face(c, v, v + u, t + u, t, false);
                    if (count == 8)
                    {
                        batch.Face(c, p, v, t, p, true);
                        batch.Face(c, p + u, t + u, v + u, p, true);
                    }
                }
                if (count == 4)
                {
                    batch.Face(c, rim[0], rim[1], rim[2], rim[3], false);
                    batch.Face(c, rim[3] + u, rim[2] + u, rim[1] + u, rim[0] + u, false);
                }
            }

            void Beam(int c, Vector3 a, Vector3 b, float w, float depth)
            {
                Vector3 m = (a + b) * .5f;
                Box(c, m.x, m.y, m.z, w, (b - a).magnitude, depth, 0, Quaternion.FromToRotation(Up, b - a));
            }

            // Open annulus, also used for partial luminous arcs and flat deck paint.
            void Ring(int c, float y, float r, float width, float height,
                      int segments = 48, float start = 0, float sweep = 360)
            {
                Vector3 u = Up * height;
                for (int i = 0; i < segments; ++i)
                {
                    Vector3 a = Rad((start + sweep * i / segments) * Mathf.Deg2Rad);
                    Vector3 b = Rad((start + sweep * (i + 1) / segments) * Mathf.Deg2Rad);
                    Vector3 v = a * r + Up * y, t = b * r + Up * y;
                    Vector3 l = v - a * width, k = t - b * width;
                    Quad(c, l + u, k + u, t + u, v + u);
                    if (height <= 0) continue;
                    Quad(c, v, v + u, t + u, t);
                    Quad(c, k, k + u, l + u, l);
                    Quad(c, v, t, k, l);
                }
            }

            static readonly Dictionary<char, string> Type = new Dictionary<char, string>
            {
                ['0']="0E11131519110E", ['1']="040C040404040E", ['2']="1E01010E10101F",
                ['9']="0E1111110F011E", ['A']="0E11111F111111", ['B']="1E11111E11111E",
                ['C']="0F10101010100F", ['D']="1E11111111111E", ['E']="1F10101E10101F",
                ['F']="1F10101E101010", ['H']="1111111F111111", ['I']="0E04040404040E",
                ['K']="11121418141211", ['L']="1010101010101F", ['N']="11191915131311",
                ['O']="0E11111111110E", ['P']="1E11111E101010", ['R']="1E11111E141211",
                ['S']="0F10100E01011E", ['T']="1F040404040404", ['U']="1111111111110E",
                ['W']="1111111515150A", ['Y']="11110A04040404", ['-']="0000001F000000", ['>']="10080402040810"
            };

            // Continuous runs of stencil paint, facing local -Z or the deck.
            void Sign(string text, int c, float x, float y, float z, float height, bool flat = false)
            {
                float unit = height / 7;
                Vector3 left = V(x - (text.Length * 6 - 1) * unit * .5f, y, z);
                Vector3 step = (flat ? Vector3.forward : Up) * unit;
                for (int n = 0; n < text.Length; ++n)
                {
                    if (!Type.TryGetValue(text[n], out string glyph)) continue;
                    for (int row = 0; row < 7; ++row)
                    {
                        int bits = System.Convert.ToInt32(glyph.Substring(row * 2, 2), 16);
                        for (int col = 0; col < 5;)
                        {
                            if ((bits & (16 >> col)) == 0) { ++col; continue; }
                            int first = col;
                            while (col < 5 && (bits & (16 >> col)) != 0) ++col;
                            Vector3 a = left + step * (2.5f - row) + Vector3.right * ((6 * n + first) * unit);
                            Vector3 b = a + Vector3.right * ((col - first) * unit);
                            Quad(c, a, a + step, b + step, b);
                        }
                    }
                }
            }

            public Vector3[] Generate()
            {
                Decking();
                Finish("Apron");
                Halo();
                Finish("Sun gate");
                var starts = new Vector3[10];
                for (int end = 0; end < 2; ++end)
                {
                    int s = end == 0 ? 1 : -1;
                    Set(Vector3.zero, end * 180);
                    int i = end * 5;
                    starts[i] = P(0, 0, 17);
                    starts[i + 1] = P(4.4f, 0, 14.9f);
                    starts[i + 2] = P(-11, 0, 14);
                    starts[i + 3] = P(19.5f, 0, 17);
                    starts[i + 4] = P(-19.5f, 0, 17);
                    StationHouse(s);
                    Finish(s == 1 ? "Relay control" : "Power hall");
                    Flank(s);
                    Finish(s == 1 ? "East spine" : "West spine");
                    Cargo(V(s * 8.8f, 0, s * 10), end * 180, s == 1 ? Orange : Teal);
                    Cargo(V(-s * 11.6f, 0, s * 8.8f), end * 180 + 90, White);
                    Cover(V(s * .8f, 0, s * 12), end * 180, 3.9f, 1.6f, 1.5f);
                    Cover(V(-s * 2.1f, 0, s * 6.3f), end * 180, 2.8f, .92f, 1.25f);
                    Cover(V(s * 12, 0, 0), end * 180 + 90, 3.8f, 2.5f, 2.7f);
                    Cover(V(s * 9, 0, s * 1.6f), end * 180, 2.35f, .92f, 1.8f);
                    Finish(s == 1 ? "North freight" : "South freight");
                }
                for (int i = 0; i < starts.Length; ++i) starts[i] = root.TransformPoint(starts[i]);
                return starts;
            }

            void Decking()
            {
                Solid(0, -.5f, 0, 48, 1, 40);
                Box(Hull, 0, -.56f, 0, 48, .97f, 40);
                for (int i = -6; i < 6; ++i)
                for (int j = -5; j < 5; ++j)
                {
                    float x = i * 4 + 2, z = j * 4 + 2;
                    int tone = (i * i + j * 7 + 20) % 5 == 0 ? Tile : Deck;
                    if (Mathf.Abs(x) == 14 || Mathf.Abs(z) == 18) tone = Edge;
                    Box(tone, x, -.05f, z, 3.969f, .1f, 3.969f, .085f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Steel, x + k * 1.68f, .002f, z + k * 1.78f, .31f, .004f, .055f);
                        Box(Pale, x + k * 1.68f, .002f, z + k * 1.69f, .13f, .004f, .034f);
                    }
                }
                Ring(Steel, .006f, 5.5f, .68f, 0, 80);
                Ring(White, .009f, 5.42f, .052f, 0, 80);
                Ring(Orange, .009f, 4.99f, .16f, 0, 80);
                Ring(Hull, .006f, 2.35f, .08f, 0);
                Ring(White, .007f, 2.12f, .035f, 0);
                for (int j = 0; j < 72; ++j)
                {
                    Set(Vector3.zero, j * 5);
                    Box(j % 6 == 0 ? Gold : Pale, 0, .01f, 5.22f, .055f, .004f, j % 6 == 0 ? .24f : .1f);
                }
                for (int i = 0; i < 4; ++i)
                {
                    Set(Vector3.zero, i * 90);
                    bool side = i % 2 != 0;
                    float edge = side ? 24 : 20;
                    int count = side ? 10 : 12;
                    Solid(0, .82f, edge - .25f, count * 4, 1.64f, .5f);
                    for (int j = -count / 2; j < count / 2; ++j)
                    {
                        float x = j * 4 + 2;
                        Box(Hull, x, .78f, edge - .24f, 4, 1.56f, .48f);
                        Box(j % 4 == 0 ? Orange : Pale, x, .89f, edge - .485f, 3.78f, .93f, .065f, .03f);
                        Box(Steel, x, 1.565f, edge - .25f, 3.98f, .15f, .56f);
                        Box(Ink, x, 1.31f, edge - .53f, 1.48f, .16f, .06f);
                        Box(Mint, x, 1.31f, edge - .565f, 1.29f, .043f, .023f);
                        Box(Steel, x - 1.94f, .76f, edge - .5f, .2f, 1.52f, .19f);
                    }
                    Sign("09", White, 0, .011f, -1.55f, .52f, true);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        float x = k * (side ? 4.65f : 4.28f);
                        float paintY = side ? .006f : .009f;
                        Box(White, x, paintY, 11.95f, .095f, .008f, 13.5f);
                        Box(Orange, x + k * .17f, paintY, 11.95f, .18f, .008f, 13.5f);
                        for (int j = 0; j < 13; ++j)
                            Box(Pale, x - k * .34f, .005f, 5 + j, .12f, .008f, .54f);
                    }
                    if (side) continue;
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Hull, k * 15, .006f, 9.8f, .49f, .01f, 18);
                        for (int j = 0; j < 59; ++j)
                            Box(Edge, k * 15, .013f, 1 + j * .3f, .42f, .006f, .1f);
                        Sign(k == (i == 0 ? 1 : -1) ? "A" : "B", White, k * 19.5f, .014f, 15.9f, 1.17f, true);
                        Box(Hull, k * 19.5f, .006f, 14.45f, 5.35f, .009f, .55f);
                        for (int j = -5; j <= 5; ++j)
                        {
                            Vector3 a = V(k * 19.5f + j * .45f, .015f, 14.23f);
                            Vector3 b = a + V(.23f, 0, .44f);
                            Quad(Gold, a, b, b + V(.22f, 0, 0), a + V(.22f, 0, 0));
                        }
                    }
                    Sign("RELAY", Hull, 0, .01f, 9.5f, .61f, true);
                }
            }

            void Halo()
            {
                // Clear 6.4 m portal with two impact-rated feet and a suspended split collector.
                for (int s = -1; s <= 1; s += 2)
                {
                    Set(V(s * 4.1f, 0, 0), s == 1 ? 0 : 180);
                    Solid(0, 2.46f, 0, 1.8f, 4.92f, 2.65f);
                    Box(Ink, 0, .29f, 0, 1.88f, .58f, 2.73f, .26f);
                    Box(Orange, 0, 2.65f, 0, 1.8f, 4.55f, 2.65f, .23f);
                    Box(Hull, 0, 4.87f, 0, 1.86f, .39f, 2.7f, .24f);
                    Box(White, 0, 5.46f, 0, 1.34f, .84f, 1.95f, .15f);
                    Box(Glass, 0, 6.79f, 0, .94f, 2.1f, 1.26f, .12f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Hull, 0, 2.2f, k * 1.32f, .86f, 3.45f, .12f);
                        Box(Mint, -.25f, 2.26f, k * 1.39f, .063f, 2.91f, .04f);
                        for (int j = 0; j < 7; ++j)
                            Box(Edge, .13f, .88f + j * .16f, k * 1.41f, .34f, .066f, .09f);
                        Box(White, k * .91f, 2.6f, 0, .1f, 3.8f, 1.03f);
                        Box(Teal, k * .97f, 2.6f, 0, .03f, 3.46f, .19f);
                    }
                    Sign("09", Ink, 0, 4.28f, -1.338f, .48f);
                    Beam(Orange, V(.03f, 5.39f, 0), V(1.16f, 8, 0), .42f, .55f);
                    Beam(Hull, V(1.13f, 8, 0), V(0, 8, 0), .58f, .86f);
                }
                Set(V(0, 8, 0));
                frame = Quaternion.Euler(79, 0, 0);
                Ring(Ink, -.5f, 4.42f, .87f, 1, 64);
                Ring(Trim, -.53f, 3.73f, .19f, 1.06f, 64);
                Ring(Mint, -.55f, 3.6f, .085f, 1.1f, 64);
                for (int i = 0; i < 16; ++i)
                {
                    float a = 22.5f * i;
                    Ring(i % 4 == 0 ? White : Orange, -.62f, 4.53f, .69f, 1.24f, 5, a + .7f, 21.1f);
                    Ring(i % 4 == 0 ? Lamp : Rust, -.63f, 4.33f, .087f, 1.26f, 4, a + 4, 14.5f);
                    Ring(Hull, -.68f, 4.57f, .8f, 1.36f, 1, a - .95f, 1.9f);
                }
                // A second, offset orbit of blue photovoltaic blades.
                for (int i = -6; i <= 6; ++i)
                {
                    frame = Quaternion.Euler(79, 0, 0) * Turn(90 + 12 * i);
                    Box(Steel, 4.83f, 0, 0, 1.09f, .24f, .19f);
                    Box(White, 5.4f, 0, 0, 1.11f, .29f, .94f, .1f);
                    Box(Cell, 5.4f, 0, 0, .98f, .315f, .82f);
                    for (int j = -1; j <= 1; ++j)
                        Box(Trim, 5.4f + j * .236f, 0, 0, .023f, .33f, .81f);
                }
            }

            void Flank(int side)
            {
                Set(V(19.5f * side, 0, 0), side == 1 ? 0 : 180);
                int accent = side == 1 ? Orange : Teal;
                Solid(0, 1.125f, 0, 8.1f, 2.25f, 12);
                Box(Hull, 0, 1.08f, 0, 8.1f, 2.16f, 12, .1f);
                Box(Pale, 0, 2.155f, 0, 8.12f, .19f, 12);
                for (int i = -2; i <= 2; ++i)
                {
                    Box(accent, -4.054f, 1.24f, i * 2.4f, .09f, 1.45f, 2.28f);
                    Box(Ink, -4.11f, 1.83f, i * 2.4f, .05f, .14f, 1.87f);
                    Box(Mint, -4.14f, 1.83f, i * 2.4f, .02f, .045f, 1.68f);
                    Box(Edge, 0, 2.253f, i * 2.4f, 8, .005f, .037f);
                }
                // The higher outer parapet follows both ramps down to the apron.
                Solid(3.94f, 1.98f, 0, .52f, 3.96f, 12);
                Box(Steel, 3.94f, 2.74f, 0, .52f, 2.44f, 12);
                Box(White, 3.94f, 3.87f, 0, .56f, .18f, 12);
                for (int k = -1; k <= 1; k += 2)
                {
                    float length = Mathf.Sqrt(8 * 8 + 2.25f * 2.25f);
                    Quaternion slope = Quaternion.Euler(k * Mathf.Atan2(2.25f, 8) * Mathf.Rad2Deg, 0, 0);
                    Vector3 mid = V(0, 1.125f, k * 10);
                    Vector3 body = mid - slope * Up * 1.2f;
                    HullBox(origin + frame * body, V(5.35f, 2.4f, length), frame * slope);
                    Box(Steel, body.x, body.y, body.z, 5.35f, 2.4f, length, 0, slope);
                    Vector3 curb = mid + slope * Up * .855f + V(3.94f, 0, 0);
                    HullBox(origin + frame * curb, V(.52f, 1.71f, length + .55f), frame * slope);
                    Box(Steel, curb.x, curb.y, curb.z, .52f, 1.71f, length + .55f, 0, slope);
                    Vector3 cap = curb + slope * Up * .77f;
                    Box(White, cap.x, cap.y, cap.z, .56f, .18f, length + .55f, 0, slope);
                    for (int j = -1; j <= 1; j += 2)
                    {
                        Box(accent, j * 2.43f, 1.14f, k * 10, .28f, .024f, length, 0, slope);
                        Box(Lamp, j * 2.15f, 1.14f, k * 10, .052f, .024f, length, 0, slope);
                    }
                    for (int j = -8; j <= 8; ++j)
                    {
                        Vector3 tread = mid + slope * V(0, .008f, j * .47f);
                        Box(Edge, 0, tread.y, tread.z, 4.1f, .012f, .091f, 0, slope);
                    }
                    Box(accent, -3.76f, 2.26f, k * 3, .2f, .016f, 5.93f);
                    // Low firing lip with an open drop in the middle.
                    Solid(-3.55f, 2.7f, k * 3.65f, .82f, .9f, 3.45f);
                    Box(Hull, -3.55f, 2.7f, k * 3.65f, .82f, .9f, 3.45f, .11f);
                    Box(White, -3.55f, 3.07f, k * 3.65f, .84f, .16f, 3.47f, .11f);
                }
                // Raised windscreen behind the centre of the gallery blocks a vault off the crate.
                Solid(3.94f, 4.91f, 0, .33f, 1.9f, 10.6f);
                Box(Glass, 3.94f, 4.91f, 0, .26f, 1.9f, 10.6f);
                Box(White, 3.94f, 5.8f, 0, .37f, .14f, 10.7f);
                Box(Mint, 3.79f, 4.24f, 0, .05f, .043f, 10.6f);
                for (int j = -2; j <= 2; ++j)
                    Box(accent, 3.94f, 4.91f, j * 2.61f, .42f, 1.94f, .14f);
                Cover(V(side * 19.75f, 2.25f, 0), 90, 2.4f, 1.96f, 1.75f);
            }

            void StationHouse(int side)
            {
                int accent = side == 1 ? Orange : Teal;
                int yaw = side == 1 ? 0 : 180;
                Set(V(side * 8, 0, side * 18.2f), yaw);
                Solid(0, 3.12f, 0, 11.4f, 6.24f, 3.6f);
                Box(Hull, 0, 2.98f, 0, 11.4f, 5.96f, 3.6f, .16f);
                Box(Pale, 0, 5.98f, -.18f, 11.68f, .52f, 3.98f, .16f);
                Box(Ink, 0, 4.97f, -1.82f, 10.91f, 1.77f, .22f);
                for (int i = -4; i <= 4; ++i)
                {
                    Box(Glass, i * 1.15f, 4.97f, -1.96f, 1.08f, 1.38f, .13f);
                    Box(Trim, i * 1.15f, 5.48f, -2.034f, 1.08f, .095f, .023f);
                }
                // Deep sun visor above the loading bay.
                Solid(0, 3.94f, -2.82f, 11.9f, .52f, 2.6f);
                Box(Ink, 0, 3.81f, -2.82f, 11.9f, .26f, 2.6f, .23f);
                Box(White, 0, 4.05f, -2.82f, 11.91f, .3f, 2.61f, .23f);
                Box(accent, 0, 4.01f, -4.135f, 11.39f, .125f, .04f);
                for (int j = -2; j <= 2; ++j)
                    Box(Lamp, j * 2.3f, 3.67f, -3.53f, 1.65f, .058f, .1f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(White, k * 4.8f, 1.82f, -1.91f, 1.45f, 3.64f, .47f, .11f);
                    Solid(k * 4.8f, 1.82f, -1.91f, 1.45f, 3.64f, .47f);
                    Box(accent, k * 4.8f, .52f, -2.15f, 1.25f, .85f, .03f);
                    Box(accent, k * 5.56f, 4.97f, -1.94f, .41f, 1.62f, .41f);
                    for (int j = 0; j < 6; ++j)
                        Box(Steel, k * 4.8f, 2.33f + j * .13f, -2.16f, .93f, .066f, .06f);
                    Box(Steel, k * 3.68f, 1.76f, -1.96f, .33f, 3.52f, .36f);
                    Box(Mint, k * 3.68f, 2.24f, -2.15f, .051f, 2.13f, .03f);
                }
                Box(Ink, 0, 1.78f, -1.84f, 6.98f, 3.56f, .12f);
                for (int j = 0; j < 12; ++j)
                    Box(Steel, 0, .13f + j * .24f, -1.906f, 6.68f, .212f, .048f);
                Box(accent, 0, 1.47f, -1.948f, 6.68f, .92f, .05f);
                Sign(side == 1 ? "RELAY 09" : "POWER 02", White, 0, 1.47f, -1.98f, .61f);
                Sign("KEEP CLEAR", Lamp, 0, 3.2f, -1.92f, .23f);
                Box(Hull, -2.58f, 6.62f, -.1f, 4.1f, .76f, 2.81f, .13f);
                Solar(-2.58f, 7.41f, -.1f, 4.63f, 2.9f);
                if (side == 1)
                {
                    Set(V(10.45f, 6.24f, 18.1f), -15);
                    Tower();
                }
                else
                {
                    Solar(2.58f, 7.41f, -.1f, 4.63f, 2.9f);
                    Box(Hull, 2.58f, 6.62f, -.1f, 4.1f, .76f, 2.81f, .13f);
                    for (int i = 0; i < 3; ++i)
                    {
                        float h = 3.1f + i * 1.34f;
                        Box(Steel, 4 + i * .49f, 6.2f + h * .5f, 1, .14f, h, .14f);
                        Box(Red, 4 + i * .49f, 6.2f + h, 1, .16f, .2f, .16f);
                    }
                }
                Set(V(-side * 10.8f, 0, side * 18.4f), yaw);
                Solid(0, 1.95f, 0, 7.2f, 3.9f, 3.2f);
                Box(Steel, 0, 1.83f, 0, 7.2f, 3.66f, 3.2f, .17f);
                Box(White, 0, 3.76f, -.14f, 7.48f, .28f, 3.52f, .14f);
                Box(accent, -1.77f, 1.85f, -1.61f, 3.18f, 3.48f, .1f);
                Sign(side == 1 ? "B" : "A", White, -1.8f, 2, -1.675f, 1.64f);
                Box(Ink, 1.66f, 1.92f, -1.62f, 2.89f, 2.92f, .12f);
                for (int i = 0; i < 11; ++i)
                    Box(Edge, 1.66f, .65f + i * .25f, -1.69f, 2.69f, .095f, .21f, 0, Quaternion.Euler(-24, 0, 0));
                Box(Mint, 1.66f, 3.47f, -1.67f, 2.85f, .071f, .045f);
                for (int k = -1; k <= 1; k += 2)
                    Box(Hull, k * 2.16f, 4.29f, 0, .35f, .78f, 1.52f);
                Solar(0, 4.81f, 0, 7.27f, 3.35f);
            }

            void Solar(float x, float y, float z, float w, float d)
            {
                Vector3 last = origin;
                Quaternion rot = frame;
                origin = P(x, y, z);
                frame *= Quaternion.Euler(-19, 0, 0);
                Box(White, 0, 0, 0, w, .16f, d, .07f);
                Box(Cell, 0, .085f, 0, w - .15f, .04f, d - .15f);
                for (int j = -6; j <= 6; ++j)
                    Box(j % 4 == 0 ? Pale : Trim, w * j / 14, .116f, 0, j % 4 == 0 ? .044f : .014f, .018f, d - .13f);
                for (int j = -3; j <= 3; ++j)
                    Box(Trim, 0, .114f, d * j / 8, w - .13f, .015f, .018f);
                origin = last;
                frame = rot;
            }

            void Tower()
            {
                Box(Hull, 0, 4.05f, 0, 3.39f, 8.1f, 3.14f, .36f);
                Box(Orange, 0, 3.79f, -1.53f, 2.55f, 7.42f, .29f, .11f);
                Sign("09", White, 0, 5.11f, -1.7f, 1.28f);
                Sign("RELAY", Ink, 0, 6.45f, -1.7f, .42f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(White, k * 1.66f, 3.86f, 0, .36f, 7.72f, 2.41f, .11f);
                    Box(Teal, k * 1.85f, 4.3f, 0, .1f, 6.32f, 1.19f);
                    Box(Mint, k * 1.37f, 4.35f, -1.49f, .066f, 5.51f, .12f);
                    Box(Steel, k * 1.49f, 10.13f, .84f, .17f, 5.4f, .17f);
                    Box(Red, k * 1.49f, 12.85f, .84f, .21f, .22f, .21f);
                }
                for (int j = 0; j < 5; ++j)
                    Box(Rust, 0, .92f + .24f * j, -1.7f, 2.38f, .115f, .14f);
                Box(White, 0, 7.8f, 0, 4.25f, .67f, 3.94f, .47f);
                Box(Ink, 0, 8.21f, 0, 3.62f, .21f, 3.62f, .41f);
                Box(Steel, 0, 9.45f, 0, 1.04f, 2.64f, 1.04f, .18f);
                Ring(Orange, 8.31f, 1.58f, 1.25f, .48f, 16);
                // Faceted parabolic reflector with independent shell, lip and feed struts.
                origin = P(0, 10.24f, -.12f);
                frame *= Quaternion.Euler(-53, 0, 0);
                const int facets = 32;
                for (int n = 0; n < facets; ++n)
                {
                    Vector3 a = Rad(n * Mathf.PI * 2 / facets), b = Rad((n + 1) * Mathf.PI * 2 / facets);
                    for (int j = 0; j < 4; ++j)
                    {
                        float r = .24f + j * .81f, t = r + .81f;
                        Vector3 u = Up * (.092f * r * r), v = Up * (.092f * t * t);
                        Quad(n % 8 == 0 ? Pale : White, a * r + u, b * r + u, b * t + v, a * t + v);
                        Quad(n % 4 == 0 ? Edge : Steel, a * t + v, b * t + v, b * r + u, a * r + u);
                    }
                    if (n % 8 == 0) Beam(Hull, a * 3.21f + Up, Up * 3.24f, .075f, .075f);
                }
                Ring(Orange, .99f, 3.58f, .23f, .25f, facets);
                Box(Teal, 0, 0, 0, .56f, .28f, .56f);
                Box(Orange, 0, 3.24f, 0, .66f, .74f, .66f, .12f);
                Box(Lamp, 0, 3.67f, 0, .38f, .19f, .38f);
            }

            void Cargo(Vector3 pos, int yaw, int colour)
            {
                Set(pos, yaw);
                Solid(0, 1.34f, 0, 6.2f, 2.68f, 2.68f);
                Box(Ink, 0, 1.34f, 0, 6.16f, 2.65f, 2.59f, .1f);
                Box(colour, 0, 1.34f, 0, 5.94f, 2.39f, 2.61f);
                for (int j = -7; j <= 7; ++j)
                    Box(colour, j * .36f, 1.34f, 0, .15f, 2.25f, 2.72f, .04f);
                for (int j = -3; j <= 3; ++j)
                    Box(Steel, j * .78f, 2.66f, 0, .12f, .06f, 2.46f);
                for (int i = 0; i < 2; ++i)
                {
                    Set(pos, yaw + 180 * i);
                    Box(Hull, 0, .12f, -1.28f, 6.2f, .24f, .21f);
                    Box(Hull, 0, 2.56f, -1.28f, 6.2f, .24f, .21f);
                    Box(White, 0, 2.52f, -1.398f, 4.84f, .041f, .03f);
                    Box(Ink, -.97f, 1.45f, -1.37f, 2.78f, .91f, .047f);
                    Sign("SKY 09", White, -.97f, 1.45f, -1.403f, .39f);
                    Box(Gold, 2.12f, .72f, -1.375f, .84f, .5f, .042f);
                    Sign(">>", Ink, 2.12f, .72f, -1.405f, .37f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Steel, k * 2.98f, 1.34f, -1.22f, .24f, 2.68f, .31f, .035f);
                        Box(Gold, k * 2.98f, 2.42f, -1.39f, .24f, .19f, .04f);
                        Box(colour, 3.08f, 1.35f, k * .57f, .09f, 2.22f, 1.08f);
                        Box(Edge, 3.15f, 1.34f, k * .31f, .075f, 2.46f, .074f);
                        Box(Ink, 3.2f, 1.2f, k * .5f, .07f, .11f, .49f);
                    }
                }
            }

            void Cover(Vector3 pos, int yaw, float w, float h, float d)
            {
                Set(pos, yaw);
                Solid(0, h * .5f, 0, w, h, d);
                Box(Hull, 0, h * .5f, 0, w, h, d, .105f);
                Box(h > 1 ? Pale : White, 0, h * .57f, 0, w + .025f, h * .64f, d + .025f, .12f);
                Box(Edge, 0, h - .045f, 0, w + .03f, .09f, d + .03f, .11f);
                Box(Steel, 0, h + .003f, 0, w - .36f, .007f, d - .36f, .08f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Orange, k * (w * .5f - .41f), h * .57f, 0, .23f, h * .65f, d + .05f);
                    Box(Ink, 0, h * .62f, k * (d * .5f + .022f), w * .37f, .16f, .043f);
                    Box(Mint, 0, h * .62f, k * (d * .5f + .05f), w * .29f, .041f, .02f);
                    for (int j = -1; j <= 1; ++j)
                        Box(Steel, k * (w * .5f + .02f), h * .54f + j * .092f, 0, .04f, .042f, d * .49f);
                }
            }
        }
    }
}
