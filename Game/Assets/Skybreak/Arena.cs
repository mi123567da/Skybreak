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

        // Constant U picks a finish. V interpolates its baked edge shading on stock Lit.
        const int Ink = 0, Hull = 1, Steel = 2, Edge = 3, Deck = 4, Tile = 5,
                  Pale = 6, White = 7, Rust = 8, Orange = 9, Gold = 10, Teal = 11,
                  Glass = 12, Cell = 13, Trim = 14, Mint = 15, Lamp = 16, Red = 17;
        static readonly int[] Paint = {
            0x263542, 0x354b5d, 0x52697a, 0x738896, 0x8b9ba3, 0x92a1a7,
            0xb8c5c7, 0xe6deca, 0xb45435, 0xe7793b, 0xedaf57, 0x247c90,
            0x28546a, 0x305478, 0x648fa0, 0x86d6d0, 0xf2d7a1, 0xf17956
        };

        static Color32 Tint(int c, float light = 1)
        {
            int h = Paint[c];
            return new Color32((byte)((h >> 16) * light), (byte)(((h >> 8) & 255) * light),
                (byte)((h & 255) * light), 255);
        }

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Quaternion Turn(float y) => Quaternion.Euler(0, y, 0);
        static Vector3 Rad(float a) => V(Mathf.Cos(a), 0, Mathf.Sin(a));

        sealed class Batch
        {
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> indices = new List<int>();

            public void Face(int paint, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool triangle, float foot = 1, float crown = 1)
            {
                int i = points.Count;
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                float u = (paint + .5f) / Paint.Length;
                var low = new Vector2(u, .25f + foot * .5f);
                var high = new Vector2(u, .25f + crown * .5f);
                points.Add(a); points.Add(b); points.Add(c);
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                if (!triangle)
                {
                    points.Add(d);
                    indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
                }
                for (; i < points.Count; i++) normals.Add(n);
                uv.Add(low); uv.Add(high); uv.Add(high);
                if (!triangle) uv.Add(low);
            }

            public void Printed(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int x, int y, int w, int h)
            {
                int i = uv.Count;
                Face(Deck, a, b, c, d, false);
                uv[i] = new Vector2(x, y) / Sheet;
                uv[i + 1] = new Vector2(x, y + h) / Sheet;
                uv[i + 2] = new Vector2(x + w, y + h) / Sheet;
                uv[i + 3] = new Vector2(x + w, y) / Sheet;
            }

            public void Flush(Transform root, Material mat, string label, bool skipCasting)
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
                if (skipCasting) renderer.shadowCastingMode = ShadowCastingMode.Off;
                points.Clear(); normals.Clear(); uv.Clear(); indices.Clear();
            }
        }

        const int Scale = 32, Sheet = 48 * Scale, Apron = 40 * Scale;

        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        sealed class Station
        {
            readonly Transform root;
            readonly GameObject solids;
            readonly Batch[] batches = { new Batch(), new Batch(), new Batch() };
            readonly Material[] surfaces = new Material[3];
            // One CPU bake per build. Upper strip is reserved for opaque sign faces.
            readonly Color32[] pixels = new Color32[Sheet * Sheet];
            readonly Batch print = new Batch();
            readonly Dictionary<string, RectInt> labels = new Dictionary<string, RectInt>();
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
                var palette = new Texture2D(Paint.Length, 2, TextureFormat.RGBA32, false, false)
                {
                    name = "R09 / enamel", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
                for (int i = 0; i < Paint.Length; ++i)
                {
                    palette.SetPixel(i, 0, Tint(i, i < Mint ? .74f : 1));
                    palette.SetPixel(i, 1, Tint(i));
                }
                palette.Apply(false, true);
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
                for (int i = 0; i < surfaces.Length; ++i)
                {
                    var m = new Material(i == 2 ? unlit : lit);
                    m.name = i == 0 ? "Powder coat" : i == 1 ? "Anodised" : "Light guides";
                    m.SetTexture("_BaseMap", palette);
                    m.SetColor("_BaseColor", Color.white);
                    if (i != 2)
                    {
                        m.SetFloat("_Metallic", i == 0 ? .015f : .12f);
                        m.SetFloat("_Smoothness", i == 0 ? .17f : .34f);
                    }
                    surfaces[i] = m;
                }
            }

            void Finish(string name)
            {
                // Keep the large opaque masses independently frustum-cullable.
                // The sparse light guides share a single non-shadow-casting mesh.
                for (int i = 0; i < 2; ++i)
                    batches[i].Flush(root, surfaces[i], name, false);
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
                if (host == solids && center.y > 0 && center.y - size.y * .5f < .01f)
                    Contact(center.x, center.z, size.x, size.z);
            }

            // Only cardinal frames use this overload. All trims and paint stay non-solid.
            void Solid(float x, float y, float z, float w, float h, float d)
            {
                Vector3 size = frame * V(w, h, d);
                HullBox(P(x, y, z), V(Mathf.Abs(size.x), h, Mathf.Abs(size.z)), Quaternion.identity);
            }

            void Box(int c, float x, float y, float z, float w, float h, float d,
                     float bevel = 0, Quaternion? tilt = null, bool openFront = false, bool openTop = false)
            {
                Vector3 p = P(x, y, z);
                Quaternion q = tilt.HasValue ? frame * tilt.Value : frame;
                float a = w * .5f, b = d * .5f;
                Vector3 u = q * Up * h;
                p -= u * .5f;
                bevel = Mathf.Min(bevel, .92f * Mathf.Min(a, b));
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
                float foot = h < .3f || tilt.HasValue ? 1 : p.y <= .03f ? .12f : .55f;
                for (int i = 0; i < count; ++i)
                {
                    Vector3 v = rim[i], t = rim[(i + 1) % count];
                    if (!openFront || i != 0)
                        batch.Face(c, v, v + u, t + u, t, false, foot, 1);
                    if (count == 8)
                    {
                        batch.Face(c, p, v, t, p, true);
                        batch.Face(c, p + u, t + u, v + u, p, true);
                    }
                }
                if (count == 4)
                {
                    batch.Face(c, rim[0], rim[1], rim[2], rim[3], false);
                    if (!openTop) batch.Face(c, rim[3] + u, rim[2] + u, rim[1] + u, rim[0] + u, false);
                }
            }

            void Beam(int c, Vector3 a, Vector3 b, float w, float depth)
            {
                Vector3 m = (a + b) * .5f;
                Box(c, m.x, m.y, m.z, w, (b - a).magnitude, depth, 0, Quaternion.FromToRotation(Up, b - a));
            }

            // A solid annular section. Cap exposed ends of each split collector.
            void Ring(int c, float y, float r, float width, float height,
                      int segments = 48, float start = 0, float sweep = 360, int inner = -1)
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
                    Quad(inner < 0 ? c : inner, k, k + u, l + u, l);
                    if (sweep < 360 && i == 0) Quad(c, l, l + u, v + u, v);
                    if (sweep < 360 && i == segments - 1) Quad(c, t, t + u, k + u, k);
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

            static int X(float x) => Mathf.RoundToInt(x * Scale) + Sheet / 2;
            static int Z(float z) => Mathf.RoundToInt(z * Scale) + Apron / 2;

            void Fill(int x, int y, int w, int h, Color32 colour)
            {
                for (int row = 0; row < h; ++row)
                    System.Array.Fill(pixels, colour, (y + row) * Sheet + x, w);
            }

            void Stripe(float x, float z, float w, float d, int colour)
            {
                Fill(X(x - .5f * w), Z(z - .5f * d), Mathf.RoundToInt(w * Scale),
                     Mathf.RoundToInt(d * Scale), Tint(colour));
            }

            // Soften the material at the foot of solid objects, independent of sunlight.
            // Only visit the footprint and a narrow margin, never the sign atlas.
            void Contact(float x, float z, float w, float d)
            {
                int x0 = X(x - w * .5f), x1 = X(x + w * .5f);
                int z0 = Z(z - d * .5f), z1 = Z(z + d * .5f);
                const int radius = 16;
                for (int j = Mathf.Max(0, z0 - radius); j < Mathf.Min(Apron, z1 + radius); j++)
                {
                    int dz = Mathf.Max(0, Mathf.Max(z0 - j, j - z1));
                    for (int i = Mathf.Max(0, x0 - radius); i < Mathf.Min(Sheet, x1 + radius); i++)
                    {
                        int dx = Mathf.Max(0, Mathf.Max(x0 - i, i - x1));
                        int dist = dx * dx + dz * dz;
                        if (dist >= radius * radius) continue;
                        float t = 1 - Mathf.Sqrt(dist) / radius;
                        float a = 1 - .24f * t * t;
                        int index = j * Sheet + i;
                        Color32 p = pixels[index];
                        pixels[index] = new Color32((byte)(p.r * a), (byte)(p.g * a), (byte)(p.b * a), 255);
                    }
                }
            }

            void Stencil(string text, int c, int x, int y, int unit, int direction = 1)
            {
                Color32 ink = Tint(c);
                for (int n = 0; n < text.Length; ++n)
                {
                    if (!Type.TryGetValue(text[n], out string glyph)) continue;
                    for (int row = 0; row < 7; ++row)
                    {
                        int bits = System.Convert.ToInt32(glyph.Substring(row * 2, 2), 16);
                        for (int col = 0; col < 5; ++col)
                        {
                            if ((bits & (16 >> col)) == 0) continue;
                            int dx = (6 * n + col - text.Length * 3 + 1) * unit;
                            Fill(x + direction * dx - unit / 2,
                                y + direction * (3 - row) * unit - unit / 2, unit, unit, ink);
                        }
                    }
                }
            }

            // The four returns of the panel meet its printed face. No floating glyphs.
            void Panel(string text, int back, int ink, float x, float y, float z,
                       float w, float h, float depth, int unit = 6)
            {
                if (!labels.TryGetValue(text, out RectInt r))
                {
                    int n = labels.Count;
                    int cx = n % 4 * 384 + 192, cy = Apron + 16 + n / 4 * 80 + 40;
                    int width = Mathf.Clamp(Mathf.RoundToInt(56 * w / h), 48, 352);
                    r = new RectInt(cx - width / 2, cy - 28, width, 56);
                    Fill(cx - 192, cy - 40, 384, 80, Tint(back));
                    Stencil(text, ink, cx, cy, unit);
                    labels.Add(text, r);
                }
                Box(back, x, y, z + depth * .5f, w, h, depth, openFront: true);
                float l = x - w * .5f, b = y - h * .5f;
                print.Printed(P(l, b, z), P(l, b + h, z), P(l + w, b + h, z), P(l + w, b, z),
                              r.x, r.y, r.width, r.height);
            }

            void Dial()
            {
                // One continuous inlay. Wide cardinal marks survive downsampling.
                int radius = Mathf.CeilToInt(5.55f * Scale);
                for (int j = -radius; j < radius; j++)
                for (int i = -radius; i < radius; i++)
                {
                    float x = (i + .5f) / Scale, z = (j + .5f) / Scale;
                    float r = Mathf.Sqrt(x * x + z * z);
                    int c;
                    if (r >= 4.86f && r < 5.52f)
                    {
                        c = r < 5.04f ? Orange : r > 5.42f ? Pale : Steel;
                        if (r > 5.09f && r < 5.36f)
                        {
                            float sector = Mathf.Atan2(x, z) * (12 / Mathf.PI);
                            int k = Mathf.RoundToInt(sector);
                            if (Mathf.Abs(sector - k) < .065f && (k % 2 == 0 || r > 5.21f))
                                c = k % 6 == 0 ? Gold : Pale;
                        }
                    }
                    else if (r > 2.12f && r < 2.25f) c = Steel;
                    else continue;
                    pixels[(Apron / 2 + j) * Sheet + Sheet / 2 + i] = Tint(c);
                }
                for (int s = -1; s <= 1; s += 2)
                    Stencil("09", Pale, X(0), Z(-s * 1.5f), 3, s);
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
                batches[2].Flush(root, surfaces[2], "Station", true);
                for (int i = 0; i < 16; i++)
                    System.Array.Copy(pixels, (Apron - 1) * Sheet, pixels, (Apron + i) * Sheet, Sheet);
                var baked = new Texture2D(Sheet, Sheet, TextureFormat.RGBA32, true, false)
                {
                    name = "R09 / apron and signs", filterMode = FilterMode.Trilinear,
                    anisoLevel = 4, wrapMode = TextureWrapMode.Clamp
                };
                baked.SetPixels32(pixels);
                baked.Apply(true, true);
                var coating = new Material(surfaces[0]) { name = "Printed enamel" };
                coating.SetTexture("_BaseMap", baked);
                coating.SetFloat("_Smoothness", .12f);
                print.Flush(root, coating, "Apron & lettering", true);
                for (int i = 0; i < starts.Length; ++i) starts[i] = root.TransformPoint(starts[i]);
                return starts;
            }

            void Decking()
            {
                Solid(0, -.5f, 0, 48, 1, 40);
                Box(Hull, 0, -.5f, 0, 48, 1, 40, openTop: true);
                print.Printed(V(-24, 0, -20), V(-24, 0, 20), V(24, 0, 20), V(24, 0, -20),
                              0, 0, Sheet, Apron);
                // Broad modular slabs with a rolled edge and a narrow recessed joint.
                const int tile = 4 * Scale;
                for (int i = 0; i < 12; ++i)
                for (int j = 0; j < 10; ++j)
                {
                    int u = i * tile, v = j * tile;
                    int tone = i == 2 || i == 9 || j == 0 || j == 9 ? Edge :
                               (i * i + 3 * j) % 5 == 0 ? Tile : Deck;
                    Fill(u, v, tile, tile, Tint(tone, .77f));
                    Fill(u + 1, v + 1, tile - 2, tile - 2, Tint(tone, .93f));
                    Fill(u + 2, v + 2, tile - 3, tile - 3, Tint(tone));
                    if ((i + j) % 2 == 0)
                    {
                        Fill(u + 6, v + 6, 12, 3, Tint(tone, .73f));
                        Fill(u + tile - 18, v + tile - 9, 12, 3, Tint(tone, .73f));
                    }
                }
                Dial();
                for (int s = -1; s <= 1; s += 2)
                {
                    Stencil("RELAY", Steel, X(0), Z(s * 9.5f), 4, s);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Stripe(k * 4.45f, s * 11.75f, .22f, 12.5f, Orange);
                        Stripe(k * 4.25f, s * 11.75f, .12f, 12.5f, Pale);
                        Stripe(s * 10.25f, k * 4.75f, 9.5f, .2f, Orange);
                        Stripe(s * 10.25f, k * 4.55f, 9.5f, .12f, Pale);
                        for (int j = 0; j < 6; j++)
                            Stripe(k * 3.95f, s * (6 + 2 * j), .15f, .6f, Pale);
                        Stripe(k * 15, s * 9.7f, .43f, 17.6f, Steel);
                        for (int j = 0; j < 12; ++j)
                            Stripe(k * 15, s * (1.5f + j * 1.45f), .28f, .32f, Edge);
                        Stencil(k == 1 ? "A" : "B", White, X(k * 19.5f), Z(s * 15.95f), 6, -s);
                        Stripe(k * 19.5f, s * 14.49f, 5.35f, .54f, Hull);
                        for (int j = -3; j <= 3; ++j)
                        for (int row = 0; row < 12; ++row)
                            Fill(X(k * 19.5f) + j * 22 - 10 + row, Z(s * 14.49f) + row - 6,
                                 10, 1, Tint(Gold));
                    }
                }
                for (int i = 0; i < 4; ++i)
                {
                    Set(Vector3.zero, i * 90);
                    bool side = i % 2 != 0;
                    float edge = side ? 24 : 20;
                    int count = side ? 10 : 12;
                    Solid(0, .82f, edge - .25f, count * 4, 1.64f, .5f);
                    float span = count * 4 - (side ? 1.14f : 0);
                    Box(Hull, 0, .75f, edge - .25f, span, 1.5f, .46f);
                    Box(Steel, 0, 1.57f, edge - .25f, span, .14f, .56f);
                    for (int j = -count / 2; j < count / 2; ++j)
                    {
                        float x = j * 4 + 2;
                        if (!side && (x == -10 || x == 6 || x == 10)) continue;
                        if (side && Mathf.Abs(x) < 14) continue;
                        Box(j % 4 == 0 ? Orange : Pale, x, .87f, edge - .49f, 3.62f, .99f, .1f, .04f);
                        if ((j & 1) == 0)
                        {
                            Box(Hull, x, 1.17f, edge - .55f, 1.42f, .21f, .08f);
                            Box(Mint, x, 1.17f, edge - .60f, 1.17f, .075f, .045f);
                        }
                    }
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
                        Box(Mint, -.22f, 2.36f, k * 1.398f, .09f, 2.48f, .062f);
                        for (int j = 0; j < 4; ++j)
                            Box(Edge, .13f, .94f + j * .25f, k * 1.41f, .34f, .11f, .105f);
                        Box(White, k * .91f, 2.6f, 0, .1f, 3.8f, 1.03f);
                        Box(Teal, k * .97f, 2.6f, 0, .03f, 3.46f, .19f);
                    }
                    Panel("09", Hull, White, 0, 4.28f, -1.396f, 1.03f, .64f, .09f);
                    Beam(Orange, V(.03f, 5.39f, 0), V(1.16f, 8, 0), .42f, .55f);
                    Beam(Hull, V(1.13f, 8, 0), V(0, 8, 0), .58f, .86f);
                }
                Set(V(0, 8, 0));
                frame = Quaternion.Euler(79, 0, 0);
                Ring(Ink, -.5f, 4.42f, .82f, 1, 64);
                Ring(Trim, -.55f, 3.78f, .2f, 1.1f, 64);
                Ring(Mint, -.58f, 3.65f, .12f, 1.16f, 64, inner: Teal);
                for (int i = 0; i < 16; ++i)
                {
                    float a = 22.5f * i;
                    Ring(i % 4 == 0 ? White : Orange, -.62f, 4.53f, .69f, 1.24f, 4, a + 1.1f, 20.3f);
                    Ring(Hull, -.68f, 4.57f, .8f, 1.36f, 1, a - .9f, 1.8f);
                    if (i % 4 == 0)
                        Ring(Lamp, -.67f, 4.28f, .14f, 1.34f, 3, a + 4, 14.5f);
                }
                // A second, offset orbit of blue photovoltaic blades.
                for (int i = -6; i <= 6; ++i)
                {
                    frame = Quaternion.Euler(79, 0, 0) * Turn(90 + 12 * i);
                    Box(Steel, 4.83f, 0, 0, 1.09f, .24f, .19f);
                    Box(White, 5.4f, 0, 0, 1.11f, .29f, .94f, .1f);
                    Box(Cell, 5.4f, 0, 0, .93f, .36f, .76f);
                    Box(Trim, 5.4f, 0, 0, .066f, .415f, .72f);
                }
            }

            // Split the actual walking surface at material breaks. No paint above the ramp.
            void Lane(int c, int k, float l, float r)
            {
                if (k < 0) (l, r) = (r, l);
                Quad(c, V(l, 2.25f, k * 6), V(l, 0, k * 14), V(r, 0, k * 14), V(r, 2.25f, k * 6));
            }

            void Ramp(int k, int accent)
            {
                Lane(Hull, k, -2.675f, -2.55f);
                Lane(accent, k, -2.55f, -2.29f);
                Lane(Pale, k, -2.29f, -2.16f);
                Lane(Edge, k, -2.16f, 2.16f);
                Lane(Pale, k, 2.16f, 2.29f);
                Lane(accent, k, 2.29f, 2.55f);
                Lane(Hull, k, 2.55f, 2.675f);
                for (int j = -1; j <= 1; j += 2)
                {
                    float x = j * 2.675f;
                    Vector3 foot = P(x, 0, k * 6), crest = P(x, 2.25f, k * 6), toe = P(x, 0, k * 14);
                    if (j == k) Surface(Steel).Face(Steel, foot, crest, toe, foot, true);
                    else Surface(Steel).Face(Steel, toe, crest, foot, toe, true);
                }
                Vector3 center = P(0, 0, k * 10);
                Contact(center.x, center.z, 5.35f, 8);
            }

            // The two rail sections meet the gallery at a shared vertical cut.
            void Rail(int c, int k, float width, float lowA, float lowB, float highA, float highB)
            {
                float l = 3.94f - k * width * .5f, r = 3.94f + k * width * .5f;
                float near = k * 6, far = k * 14.24f;
                Vector3 a = V(l, highA, near), b = V(l, highB, far);
                Vector3 d = V(r, highA, near), e = V(r, highB, far);
                Vector3 f = V(l, lowA, near), g = V(l, lowB, far);
                Vector3 h = V(r, lowA, near), i = V(r, lowB, far);
                Quad(c, a, b, e, d);
                Quad(c, f, g, b, a);
                Quad(c, h, d, e, i);
                Quad(c, g, i, e, b);
                Quad(c, f, h, i, g);
            }

            void Flank(int side)
            {
                Set(V(19.5f * side, 0, 0), side == 1 ? 0 : 180);
                int accent = side == 1 ? Orange : Teal;
                Solid(0, 1.125f, 0, 8.1f, 2.25f, 12);
                Box(Hull, 0, 1.03f, 0, 8.1f, 2.06f, 12, .1f);
                Box(Pale, 0, 2.155f, 0, 8.12f, .19f, 12, openTop: true);
                // Face bands shade into the parapet. Central insert frames the cover.
                void Slab(int c, float l, float r, float n, float f)
                {
                    Quad(c, V(l, 2.25f, n), V(l, 2.25f, f), V(r, 2.25f, f), V(r, 2.25f, n));
                }
                Slab(Steel, -4.06f, -3.94f, -6, 6);
                Slab(accent, -3.94f, -3.69f, -6, 6);
                Slab(Edge, -3.69f, -3.02f, -6, 6);
                Slab(Deck, -3.02f, -1, -6, 6);
                Slab(Deck, -1, 1.5f, -6, -1.53f);
                Slab(Steel, -1, 1.5f, -1.53f, 1.53f);
                Slab(Deck, -1, 1.5f, 1.53f, 6);
                Slab(Deck, 1.5f, 3.35f, -6, 6);
                Slab(Edge, 3.35f, 4.06f, -6, 6);
                for (int i = -2; i <= 2; ++i)
                {
                    Box(accent, -4.054f, 1.24f, i * 2.4f, .09f, 1.45f, 2.28f);
                    Box(Ink, -4.11f, 1.83f, i * 2.4f, .05f, .14f, 1.87f);
                    Box(Mint, -4.15f, 1.83f, i * 2.4f, .054f, .077f, 1.46f);
                }
                // The higher outer parapet follows both ramps down to the apron.
                Solid(3.94f, 1.98f, 0, .52f, 3.96f, 12);
                Box(Steel, 3.94f, 2.65f, 0, .52f, 2.26f, 12);
                Box(White, 3.94f, 3.87f, 0, .56f, .18f, 12);
                for (int k = -1; k <= 1; k += 2)
                {
                    float length = Mathf.Sqrt(8 * 8 + 2.25f * 2.25f);
                    Quaternion slope = Quaternion.Euler(k * Mathf.Atan2(2.25f, 8) * Mathf.Rad2Deg, 0, 0);
                    Vector3 mid = V(0, 1.125f, k * 10);
                    Vector3 body = mid - slope * Up * 1.2f;
                    HullBox(origin + frame * body, V(5.35f, 2.4f, length), frame * slope);
                    Ramp(k, accent);
                    Vector3 curb = mid + slope * Up * .855f + V(3.94f, 0, 0);
                    HullBox(origin + frame * curb, V(.52f, 1.71f, length + .55f), frame * slope);
                    Rail(Steel, k, .52f, 2.25f, 0, 3.78f, 1.53f);
                    Rail(White, k, .56f, 3.78f, 1.53f, 3.96f, 1.71f);
                    // Low firing lip with an open drop in the middle.
                    Solid(-3.55f, 2.7f, k * 3.65f, .82f, .9f, 3.45f);
                    Box(Hull, -3.55f, 2.62f, k * 3.65f, .82f, .74f, 3.45f, .11f);
                    Box(White, -3.55f, 3.07f, k * 3.65f, .84f, .16f, 3.47f, .11f);
                }
                // Raised windscreen behind the centre of the gallery blocks a vault off the crate.
                Solid(3.94f, 4.91f, 0, .33f, 1.9f, 10.6f);
                Box(Glass, 3.94f, 4.845f, 0, .26f, 1.77f, 10.6f);
                Box(White, 3.94f, 5.8f, 0, .37f, .14f, 10.7f);
                Box(Trim, 3.79f, 4.24f, 0, .085f, .11f, 10.6f);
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
                    Box(Trim, i * 1.15f, 5.45f, -2.045f, 1.03f, .12f, .065f);
                }
                // Deep sun visor above the loading bay.
                Solid(0, 3.94f, -2.82f, 11.9f, .52f, 2.6f);
                Box(Ink, 0, 3.79f, -2.82f, 11.9f, .22f, 2.6f, .23f);
                Box(White, 0, 4.05f, -2.82f, 11.91f, .3f, 2.61f, .23f);
                Box(accent, 0, 4.01f, -4.145f, 11.39f, .125f, .08f);
                for (int j = -2; j <= 2; ++j)
                    Box(Lamp, j * 2.3f, 3.67f, -3.53f, 1.65f, .058f, .1f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(White, k * 4.8f, 1.84f, -1.91f, 1.45f, 3.68f, .47f, .11f);
                    Solid(k * 4.8f, 1.82f, -1.91f, 1.45f, 3.64f, .47f);
                    Box(accent, k * 4.8f, .52f, -2.15f, 1.22f, .85f, .078f);
                    Box(accent, k * 5.56f, 4.97f, -1.94f, .41f, 1.62f, .41f);
                    for (int j = 0; j < 3; ++j)
                        Box(Steel, k * 4.8f, 2.35f + j * .26f, -2.16f, .93f, .105f, .085f);
                    Box(Steel, k * 3.68f, 1.76f, -1.96f, .33f, 3.52f, .36f);
                    Box(Mint, k * 3.68f, 2.24f, -2.15f, .084f, 1.85f, .074f);
                }
                Box(Ink, 0, 1.78f, -1.84f, 6.98f, 3.56f, .12f);
                for (int j = 0; j < 6; ++j)
                    Box(Steel, 0, .25f + j * .48f, -1.902f, 6.68f, .432f, .092f);
                Panel(side == 1 ? "RELAY 09" : "POWER 02", accent, White,
                      0, 1.47f, -2.025f, 6.68f, 1.01f, .115f, 5);
                Box(Lamp, 0, 3.18f, -1.92f, 2.35f, .12f, .094f);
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
                Panel(side == 1 ? "B" : "A", accent, White, -1.77f, 1.85f, -1.695f,
                      3.18f, 3.48f, .14f, 5);
                Box(Ink, 1.66f, 1.92f, -1.62f, 2.89f, 2.92f, .12f);
                for (int i = 0; i < 7; ++i)
                    Box(Edge, 1.66f, .72f + i * .39f, -1.69f, 2.69f, .155f, .24f, 0, Quaternion.Euler(-24, 0, 0));
                Box(Mint, 1.66f, 3.47f, -1.634f, 2.74f, .087f, .108f);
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
                // Recessed modules with substantial rails, no crossing hairline grids.
                int bays = w > 6 ? 6 : 4;
                float pitch = (w - .22f) / bays;
                for (int j = 0; j < bays; j++)
                    Box(Cell, (j - (bays - 1) * .5f) * pitch, .091f, 0,
                        pitch - .068f, .09f, d - .22f);
                origin = last;
                frame = rot;
            }

            void Tower()
            {
                Box(Hull, 0, 4.05f, 0, 3.39f, 8.1f, 3.14f, .36f);
                Box(Orange, 0, 3.79f, -1.53f, 2.55f, 7.42f, .29f, .11f);
                Panel("09", Hull, White, 0, 5.11f, -1.757f, 2.4f, 1.56f, .12f);
                Panel("RELAY", White, Ink, 0, 6.45f, -1.745f, 2.35f, .72f, .11f, 5);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(White, k * 1.66f, 3.86f, 0, .36f, 7.72f, 2.41f, .11f);
                    Box(Teal, k * 1.85f, 4.3f, 0, .1f, 6.32f, 1.19f);
                    Box(Mint, k * 1.37f, 4.35f, -1.55f, .085f, 5.32f, .18f);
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
                        Vector3 shell = Up * .095f;
                        Quad(n % 4 == 0 ? Edge : Steel, a * t + v - shell, b * t + v - shell,
                             b * r + u - shell, a * r + u - shell);
                    }
                    if (n % 8 == 0) Beam(Hull, a * 3.21f + Up, Up * 3.24f, .075f, .075f);
                }
                Ring(Orange, .92f, 3.58f, .26f, .32f, facets);
                Box(Teal, 0, 0, 0, .56f, .28f, .56f);
                Box(Orange, 0, 3.24f, 0, .66f, .74f, .66f, .12f);
                Box(Lamp, 0, 3.67f, 0, .38f, .19f, .38f);
            }

            void Cargo(Vector3 pos, int yaw, int colour)
            {
                Set(pos, yaw);
                Solid(0, 1.34f, 0, 6.2f, 2.68f, 2.68f);
                Box(colour, 0, 1.33f, 0, 6.02f, 2.36f, 2.58f, .08f);
                Box(Hull, 0, .11f, 0, 6.17f, .22f, 2.69f, .074f);
                Box(Steel, 0, 2.57f, 0, 6.17f, .22f, 2.69f, .074f);
                // The ribs run into the end rails and bridge the recessed side walls.
                for (int j = -4; j <= 4; ++j)
                    Box(colour, j * .61f, 1.34f, 0, .195f, 2.31f, 2.705f, .062f);
                for (int i = 0; i < 2; ++i)
                {
                    Set(pos, yaw + 180 * i);
                    Panel("SKY 09", Ink, White, -.97f, 1.45f, -1.425f, 2.78f, .91f, .118f, 4);
                    Panel(">>", Gold, Ink, 2.12f, .72f, -1.421f, .94f, .59f, .12f, 6);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Steel, k * 2.96f, 1.34f, -1.22f, .24f, 2.29f, .31f, .035f);
                        Box(Gold, k * 2.96f, 2.32f, -1.394f, .24f, .19f, .08f);
                        Box(colour, 3.028f, 1.34f, k * .57f, .115f, 2.2f, 1.08f);
                        Box(Edge, 3.103f, 1.34f, k * .35f, .085f, 2.28f, .095f);
                        Box(Ink, 3.146f, 1.2f, k * .5f, .096f, .135f, .49f);
                    }
                }
            }

            void Cover(Vector3 pos, int yaw, float w, float h, float d)
            {
                Set(pos, yaw);
                Solid(0, h * .5f, 0, w, h, d);
                // Distinct shoe, shell and rolled cap meet at shared heights. The
                // highest surface tracks the collision plane exactly, including low cover.
                float shoe = h * .21f, lid = Mathf.Min(.16f, .13f * h);
                float middle = (shoe + h - lid) * .5f, body = h - shoe - lid;
                Box(Hull, 0, shoe * .5f, 0, w, shoe, d, .105f);
                Box(h > 1 ? Pale : White, 0, middle, 0, w - .045f, body, d - .045f, .12f);
                Box(Steel, 0, h - lid * .5f, 0, w + .03f, lid, d + .03f, .11f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Orange, k * (w * .5f - .41f), middle, 0, .24f, body, d + .025f);
                    Box(Hull, 0, middle, k * (d * .5f + .008f), w * .37f, .21f, .106f);
                    Box(Mint, 0, middle, k * (d * .5f + .069f), w * .265f, .073f, .054f);
                    Box(Edge, k * (w * .5f - .004f), middle, 0, .086f, body * .64f, d * .52f, .035f);
                }
            }
        }
    }
}