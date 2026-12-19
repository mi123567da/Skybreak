using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    [DefaultExecutionOrder(900)]
    public sealed class ImpactFX : MonoBehaviour
    {
        // The whole arena shares one world-space mesh. Only the live vertex prefix changes.
        const int TraceLimit = 192, HitLimit = 256, BitLimit = 1024, PulseLimit = 24;
        const int QuadLimit = 6 * TraceLimit + 24 * HitLimit + 3 * BitLimit + 48 * PulseLimit;
        const int RampHeight = 16; // Exact texel centers even when the shader samples with half UVs.
        const MeshUpdateFlags Upload = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        static readonly Bounds Arena = new Bounds(new Vector3(0, 10, 0), Vector3.one * 240f);

        Mesh mesh;
        Texture2D ramp;
        Material material;
        RenderParams draw;
        readonly Effects fx = new Effects();
        readonly Camera[] cameras = new Camera[8];

        public void Init()
        {
            if (mesh || !isActiveAndEnabled) return;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader)
            {
                Debug.LogError("Skybreak ImpactFX requires URP/Unlit.", this);
                enabled = false;
                return;
            }

            // URP Unlit reads UV0, not vertex color. U interpolates from clear black to
            // premultiplied RGBA. Low-alpha HDR rows add light, opaque rows cut dark pits.
            ramp = new Texture2D(2, RampHeight, TextureFormat.RGBAHalf, false, true)
            {
                name = "Relay FX / energy ramp", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            SetInk(Ink.Pit,    .009f, .015f, .022f, .97f);
            SetInk(Ink.Steel,  .057f, .098f, .142f, .96f);
            SetInk(Ink.Nickel, .47f,  .57f,  .62f,  .86f);
            SetInk(Ink.Ivory,  .97f,  .92f,  .77f,  .96f);
            SetInk(Ink.Copper, 1.55f, .19f,  .021f, .69f);
            SetInk(Ink.Gold,   2.85f, 1.16f, .19f,  .66f);
            SetInk(Ink.Flash,  3.2f,  2.57f, 1.41f, .78f);
            SetInk(Ink.Teal,   .016f, 1.18f, 1.04f, .65f);
            SetInk(Ink.Ice,    1.21f, 2.88f, 2.62f, .69f);
            SetInk(Ink.AmberGlow, .81f, .18f, .012f, .035f);
            SetInk(Ink.MintGlow,  .01f, .59f, .51f,  .035f);
            ramp.Apply(false, true);

            material = new Material(shader)
            {
                name = "Relay FX / ion", hideFlags = HideFlags.HideAndDontSave,
                renderQueue = (int)RenderQueue.Transparent + 4
            };
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetFloat("_Surface", 1);
            material.SetFloat("_Blend", 1);
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.SetTexture("_BaseMap", ramp);

            mesh = new Mesh { name = "Relay FX / transient", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            mesh.SetVertexBufferParams(QuadLimit * 4,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            var indices = new ushort[QuadLimit * 6];
            for (int i = 0, v = 0; i < indices.Length; i += 6, v += 4)
            {
                indices[i] = indices[i + 3] = (ushort)v;
                indices[i + 1] = (ushort)(v + 1);
                indices[i + 2] = indices[i + 4] = (ushort)(v + 2);
                indices[i + 5] = (ushort)(v + 3);
            }
            mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Length, Upload);
            mesh.subMeshCount = 1;
            mesh.bounds = Arena;
            draw = new RenderParams(material)
            {
                worldBounds = Arena, shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false, lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off, motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };
        }

        void SetInk(Ink ink, float r, float g, float b, float a)
        {
            ramp.SetPixel(0, (int)ink, Color.clear);
            ramp.SetPixel(1, (int)ink, new Color(r, g, b, a));
        }

        public void Shot(Vector3 muzzle, Vector3 end, Vector3 normal, bool flesh, int weapon, bool mine)
        {
            if (isActiveAndEnabled) fx.Shot(muzzle, end, normal, flesh, weapon == 1, mine, Time.time);
        }

        public void Eliminate(Vector3 feet)
        {
            if (isActiveAndEnabled) fx.Pulse(feet, false, Time.time);
        }

        public void Spawn(Vector3 feet)
        {
            if (isActiveAndEnabled) fx.Pulse(feet, true, Time.time);
        }

        void LateUpdate()
        {
            if (fx.Empty) return;
            if (!mesh) Init();
            if (!mesh) return;

            Camera view = Camera.main;
            if (!view && Camera.allCamerasCount <= cameras.Length && Camera.GetAllCameras(cameras) > 0)
                view = cameras[0];
            if (!view) { fx.Clear(); return; }
            Transform tr = view.transform;
            int count = fx.Build(Time.time, tr.position, tr.right, tr.up);
            if (count == 0) return;

            mesh.SetVertexBufferData(fx.vertices, 0, 0, count, 0, Upload);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count / 4 * 6)
                { bounds = Arena, vertexCount = count }, Upload);
            draw.camera = view;
            Graphics.RenderMesh(draw, mesh, 0, Matrix4x4.identity);
        }

        void OnDisable() => fx.Clear();

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (material) Destroy(material);
            if (ramp) Destroy(ramp);
        }

        enum Ink { Pit, Steel, Nickel, Ivory, Copper, Gold, Flash, Teal, Ice, AmberGlow, MintGlow }
        enum Kind { Spark, Chip, Plate, Lift }

        struct Vertex
        {
            public Vector3 p;
            public Vector2 uv;
            public Vertex(Vector3 position, float row, float intensity)
            {
                p = position;
                uv = new Vector2(.25f + .5f * intensity, row);
            }
        }

        struct Trace
        {
            public Vector3 a, delta;
            public float born, life, head;
            public bool mine, pellet;
        }

        struct Contact
        {
            public Vector3 p, normal, x, y;
            public float born, life, radius;
            public bool armor, pellet;
        }

        struct Bit
        {
            public Vector3 p, velocity;
            public float born, life, size, angle, spin;
            public Kind kind;
            public Ink ink;
        }

        struct Wave
        {
            public Vector3 p;
            public float born, life, angle;
            public bool spawn;
        }

        // Dense pools use swap removal. A burst above the budget recycles slots in rotation.
        sealed class Pool<T> where T : struct
        {
            public readonly T[] items;
            public int count;
            int replace;

            public Pool(int capacity) { items = new T[capacity]; }

            public void Add(T item)
            {
                if (count < items.Length) items[count++] = item;
                else
                {
                    items[replace] = item;
                    if (++replace == items.Length) replace = 0;
                }
            }

            public void Remove(int i) => items[i] = items[--count];
        }

        sealed class Effects
        {
            public readonly Vertex[] vertices = new Vertex[QuadLimit * 4];
            readonly Pool<Trace> traces = new Pool<Trace>(TraceLimit);
            readonly Pool<Contact> hits = new Pool<Contact>(HitLimit);
            readonly Pool<Bit> bits = new Pool<Bit>(BitLimit);
            readonly Pool<Wave> waves = new Pool<Wave>(PulseLimit);
            const float Tau = 6.2831853f;
            uint seed = 0x95A71C39;
            Vector3 eye, right, up;
            int cursor;

            public bool Empty => hits.count + bits.count + waves.count + traces.count == 0;
            public void Clear() => hits.count = bits.count = waves.count = traces.count = 0;

            // Keep cosmetic variation independent of gameplay spread and bot decisions.
            float Range(float a, float b)
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                return a + (b - a) * ((seed & 0xFFFFFF) * (1f / 16777216f));
            }

            static Vector3 Radial(Vector3 x, Vector3 y, float angle) =>
                x * Mathf.Cos(angle) + y * Mathf.Sin(angle);

            public void Shot(Vector3 muzzle, Vector3 end, Vector3 normal, bool armor, bool pellet, bool mine, float now)
            {
                Vector3 ray = end - muzzle;
                float distance = ray.magnitude;
                Vector3 dir = distance > .0001f ? ray / distance : Vector3.zero;
                if (distance > .12f)
                {
                    float length = Mathf.Min(76f, distance);
                    float skip = Mathf.Min(length * .24f, mine ? .62f : .16f);
                    traces.Add(new Trace
                    {
                        a = muzzle + dir * skip, delta = dir * (length - skip),
                        born = now, life = pellet ? Range(.042f, .061f) : Range(.061f, .078f),
                        head = pellet ? Range(.48f, .92f) : Range(.78f, .98f), pellet = pellet, mine = mine
                    });
                }
                if (normal.sqrMagnitude < .000001f) return;
                Vector3 n = normal.normalized;
                Vector3 x = Vector3.Cross(Mathf.Abs(n.y) < .95f ? Vector3.up : Vector3.forward, n).normalized;
                Vector3 y = Vector3.Cross(n, x);
                Vector3 tangent = dir - Vector3.Dot(dir, n) * n;
                if (tangent.sqrMagnitude > .015f) x = tangent.normalized;
                else x = Radial(x, y, Range(0, Tau));
                y = Vector3.Cross(n, x);

                // Keep the anchor on the original face. Never bridge a seam or mix armor and walls.
                float merge = armor ? .19f : .058f;
                int match = -1;
                for (int i = hits.count - 1; i >= 0; --i)
                {
                    ref Contact old = ref hits.items[i];
                    if (old.armor != armor || now - old.born >= old.life) continue;
                    Vector3 gap = end - old.p;
                    if (gap.sqrMagnitude >= merge * merge || Vector3.Dot(old.normal, n) < .94f ||
                        Mathf.Abs(Vector3.Dot(gap, n)) > (armor ? .08f : .006f)) continue;
                    if (now - old.born < .025f)
                    {
                        old.radius = Mathf.Min(old.radius + .0025f, .043f);
                        return;
                    }
                    match = i;
                    break;
                }

                float radius = pellet ? Range(.018f, .024f) : Range(.027f, .034f);
                if (match >= 0)
                {
                    ref Contact old = ref hits.items[match];
                    old.born = now;
                    old.radius = Mathf.Min(.043f, Mathf.Max(old.radius, radius) + .003f);
                    old.pellet = pellet;
                }
                else
                {
                    hits.Add(new Contact
                    {
                        p = end, normal = n, x = x * (1 + .35f * tangent.sqrMagnitude), y = y,
                        radius = radius, born = now, life = armor ? .145f : Range(2.1f, 3.1f),
                        armor = armor, pellet = pellet
                    });
                }

                // A shallow hit throws a forward fan. A square hit distributes sparks radially.
                int sparks = pellet ? 3 : (armor ? 8 : 7);
                int chips = pellet ? 1 : (armor ? 4 : 3);
                float phase = Range(0, Tau);
                for (int i = 0; i < sparks + chips; ++i)
                {
                    bool spark = i < sparks;
                    Vector3 outDir = Radial(x, y, phase + i * 2.4f) * Range(.45f, 1f)
                        + n * Range(.3f, 1.1f) + tangent * .76f;
                    Ink ink = spark ? (armor ? (i % 3 == 0 ? Ink.Ice : Ink.Teal) :
                        (i % 3 == 0 ? Ink.Flash : Ink.Gold)) : (armor ? Ink.Teal : Ink.Nickel);
                    Emit(spark ? Kind.Spark : Kind.Chip, ink, end + n * .008f,
                        outDir.normalized * (spark ? Range(3.3f, 8.7f) : Range(1.3f, 3.8f)),
                        spark ? Range(.079f, .188f) : Range(.19f, .39f),
                        (spark ? Range(.005f, .011f) : Range(.012f, .026f)) * (pellet ? .73f : 1f), now);
                }
            }

            void Emit(Kind kind, Ink ink, Vector3 p, Vector3 velocity, float life, float size, float now)
            {
                bits.Add(new Bit
                {
                    kind = kind, ink = ink, p = p, velocity = velocity, life = life, size = size,
                    angle = Range(0, Tau), spin = Range(-22f, 22f), born = now
                });
            }

            public void Pulse(Vector3 feet, bool spawn, float now)
            {
                float phase = Range(0, Tau);
                waves.Add(new Wave { p = feet, born = now, angle = phase, life = spawn ? .63f : .38f, spawn = spawn });
                int count = spawn ? 22 : 36;
                for (int i = 0; i < count; ++i)
                {
                    Vector3 axis = Radial(Vector3.right, Vector3.forward, phase + i * 2.4f);
                    if (spawn)
                    {
                        Vector3 offset = axis * Range(.37f, .64f);
                        Emit(Kind.Lift, i % 4 == 0 ? Ink.Ice : Ink.Teal, feet + offset + Vector3.up * .032f,
                            Vector3.up * Range(1.05f, 2.06f) - offset * .64f,
                            Range(.31f, .55f), Range(.005f, .014f), now + Range(0, .095f));
                    }
                    else
                    {
                        Vector3 origin = feet + axis * Range(.12f, .27f) + Vector3.up * Range(.23f, 1.76f);
                        Vector3 velocity = axis * Range(1.3f, 3.65f) + Vector3.up * Range(.26f, 2.95f);
                        if (i % 3 == 0)
                            Emit(Kind.Spark, Ink.Ice, origin, velocity * 1.7f, Range(.16f, .31f), .012f, now);
                        else
                            Emit(Kind.Plate, i % 5 == 0 ? Ink.Copper : Ink.Teal, origin, velocity,
                                Range(.36f, .67f), Range(.034f, .091f), now);
                    }
                }
            }

            public int Build(float now, Vector3 camera, Vector3 cameraRight, Vector3 cameraUp)
            {
                cursor = 0;
                eye = camera;
                right = cameraRight;
                up = cameraUp;
                for (int i = hits.count - 1; i >= 0; --i)
                {
                    ref Contact h = ref hits.items[i];
                    float age = now - h.born;
                    if (age >= h.life) hits.Remove(i);
                    else if (Vector3.Dot(eye - h.p, h.normal) > 0 || h.armor) DrawHit(in h, Mathf.Max(0, age));
                }
                for (int i = waves.count - 1; i >= 0; --i)
                {
                    ref Wave w = ref waves.items[i];
                    float t = (now - w.born) / w.life;
                    if (t >= 1) waves.Remove(i);
                    else DrawWave(in w, Mathf.Max(0, t));
                }
                for (int i = bits.count - 1; i >= 0; --i)
                {
                    ref Bit b = ref bits.items[i];
                    float age = now - b.born;
                    if (age >= b.life) bits.Remove(i);
                    else if (age >= 0) DrawBit(in b, age);
                }
                for (int i = traces.count - 1; i >= 0; --i)
                {
                    ref Trace r = ref traces.items[i];
                    float t = (now - r.born) / r.life;
                    if (t >= 1) traces.Remove(i);
                    else DrawTrace(in r, Mathf.Max(0, t));
                }
                return cursor;
            }

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Ink ink,
                float va, float vb, float vc, float vd)
            {
                float row = ((int)ink + .5f) / RampHeight;
                vertices[cursor++] = new Vertex(a, row, va);
                vertices[cursor++] = new Vertex(b, row, vb);
                vertices[cursor++] = new Vertex(c, row, vc);
                vertices[cursor++] = new Vertex(d, row, vd);
            }

            // Four pairs of triangles share a center, leaving a clean octagonal silhouette.
            void Disc(Vector3 p, Vector3 x, Vector3 y, Ink ink, float center, float edge)
            {
                Vector3 a = (x + y) * .7071f, b = (y - x) * .7071f;
                Quad(p, p + x, p + a, p + y, ink, center, edge, edge, edge);
                Quad(p, p + y, p + b, p - x, ink, center, edge, edge, edge);
                Quad(p, p - x, p - a, p - y, ink, center, edge, edge, edge);
                Quad(p, p - y, p - b, p + x, ink, center, edge, edge, edge);
            }

            void DrawHit(in Contact h, float age)
            {
                Vector3 p = h.p + h.normal * .0035f;
                if (!h.armor)
                {
                    float fade = Mathf.Clamp01((h.life - age) * 2.1f);
                    float size = h.radius * (.65f + .35f * fade);
                    Vector3 x = h.x * size, y = h.y * size;
                    Disc(p, x * 1.65f, y * 1.6f, Ink.Pit, .73f * fade, 0);
                    Disc(p, x, y, Ink.Nickel, .5f * fade, .68f * fade);
                    Disc(p + y * .09f - x * .054f, x * .88f, y * .81f, Ink.Pit, fade, .9f * fade);
                }

                float t = age / (h.armor ? .145f : .096f);
                if (t >= 1) return;
                float power = (1 - t) * (h.pellet ? .65f : 1f) * Mathf.Clamp01((p - eye).sqrMagnitude * 4f);
                float radius = (h.armor ? .19f : .145f) * (h.pellet ? .72f : 1f) * (1 + .42f * t);
                Disc(p, right * radius, up * radius, h.armor ? Ink.MintGlow : Ink.AmberGlow, power, 0);
                Disc(p, right * (radius * .74f), up * (radius * .164f), h.armor ? Ink.Ice : Ink.Flash, power, 0);
                if (h.armor)
                {
                    float r = radius * (.37f + t);
                    Band(p, h.x, h.y, r, .018f * (1 - t), t * .57f, Ink.Teal, power, 1);
                }
                else
                {
                    Disc(p, h.x * .04f, h.y * .035f, Ink.Copper, power, 0);
                }
            }

            // Interrupted six-part scan, with one bright leading edge per sector.
            void Band(Vector3 p, Vector3 x, Vector3 y, float r, float width, float phase, Ink ink, float power, int steps)
            {
                float span = Tau / 6f;
                for (int i = 0; i < 6; ++i)
                {
                    float angle = phase + i * span;
                    Vector3 a = Radial(x, y, angle);
                    for (int j = 1; j <= steps; ++j)
                    {
                        Vector3 b = Radial(x, y, angle + span * .79f * j / steps);
                        float start = j == 1 ? power * .24f : power;
                        Quad(p + a * r, p + b * r, p + b * (r + width), p + a * (r + width),
                            ink, start, power, power, start);
                        a = b;
                    }
                }
            }

            void DrawWave(in Wave w, float t)
            {
                float ease = t * (2f - t);
                float fade = 1f - t * t;
                Vector3 floor = w.p + Vector3.up * .023f;
                if (w.spawn)
                {
                    float radius = .73f - .41f * ease;
                    Band(floor, Vector3.right, Vector3.forward, radius, .03f * fade, w.angle + t, Ink.Teal, fade, 4);
                    Vector3 scan = floor + Vector3.up * (1.91f * t);
                    Band(scan, Vector3.right, Vector3.forward, radius * .84f, .017f,
                        w.angle - 1.8f * t, Ink.Ice, fade * .69f, 4);
                }
                else
                {
                    Vector3 chest = w.p + Vector3.up * 1.03f;
                    float radius = .19f + .79f * ease;
                    Band(chest, Vector3.right, Vector3.forward, radius, .045f * fade,
                        w.angle + .77f * t, Ink.Teal, fade, 4);
                    float light = (1 - t) * (1 - t);
                    Disc(chest, right * .57f, up * .69f, Ink.MintGlow, light, 0);
                    Disc(chest, right * radius, up * .095f, Ink.Ice, light, 0);
                }
            }

            Vector3 Side(Vector3 p, Vector3 direction)
            {
                Vector3 s = Vector3.Cross(direction, eye - p);
                return s.sqrMagnitude > .0000001f ? s.normalized : right;
            }

            void DrawBit(in Bit b, float age)
            {
                float t = age / b.life;
                float fade = 1 - t * t;
                bool lift = b.kind == Kind.Lift;
                float elapsed = age + .012f;
                Vector3 p = lift ? b.p + b.velocity * (t * (1.6f - .6f * t)) :
                    b.p + b.velocity * (elapsed * (1f - .32f * t)) - Vector3.up * (4.905f * elapsed * elapsed);
                float size = b.size * (1 - t * .54f);
                if ((p - eye).sqrMagnitude < .065f) return;
                if (lift || b.kind == Kind.Spark)
                {
                    Vector3 velocity = lift ? b.velocity : b.velocity * (1 - .64f * t) - Vector3.up * (9.81f * elapsed);
                    Vector3 tail = p - velocity * (lift ? Mathf.Min(.1f, t) : Mathf.Min(.022f, elapsed * .9f));
                    Vector3 side = Side(p, velocity) * size;
                    Quad(tail, p - side, p + velocity * .003f, p + side, b.ink, 0, fade, fade, fade);
                    return;
                }

                // Tumble a clipped plate. Its narrow split edge stays readable while the face turns.
                float turn = b.angle + age * b.spin;
                Vector3 x = Radial(right, up, turn) * size;
                Vector3 y = Radial(up, -right, turn) * (size * (.22f + .48f * Mathf.Abs(Mathf.Sin(1.7f * turn))));
                Vector3 a = p - x - .4f * y, c = p + x + .52f * y;
                Vector3 d = p + .46f * x - y, e = p - .62f * x + y;
                Quad(a, e, c, d, Ink.Steel, fade, fade, fade, fade);
                Quad(a, e, c, p + y * .04f, b.kind == Kind.Plate ? Ink.Ivory : Ink.Nickel,
                    .48f * fade, fade, .72f * fade, .48f * fade);
                Quad(a, d, d + y * .29f, a + y * .1f, b.ink, fade, fade, fade, fade);
            }

            void DrawTrace(in Trace r, float t)
            {
                float head = Mathf.Lerp(r.head, 1f, t * 2f);
                float tail = t * (2f - t);
                Vector3 a = r.a + r.delta * tail, b = r.a + r.delta * head;
                float strength = (1 - t * t) * (r.pellet ? .65f : .91f);
                float scale = r.pellet ? .66f : 1f;
                Ink core = r.mine ? Ink.Flash : Ink.Gold;
                float da = (eye - a).magnitude, db = (eye - b).magnitude;
                Vector3 side = Vector3.Cross(r.delta, eye - a);
                if (side.sqrMagnitude < .000009f * r.delta.sqrMagnitude)
                {
                    // A ribbon viewed precisely end-on has no projected area.
                    float glint = Mathf.Min(.06f, db * .0019f) * scale;
                    Disc(b, right * glint, up * glint, core, strength, 0);
                    return;
                }
                side.Normalize();
                float w0 = Mathf.Min(da * .0023f, Mathf.Clamp(da * .00092f, .0019f, .016f)) * scale;
                float w1 = Mathf.Min(db * .0023f, Mathf.Clamp(db * .00092f, .0055f, .018f)) * scale;
                Vector3 crest = Vector3.LerpUnclamped(a, b, .83f);
                Vector3 waist = side * Mathf.LerpUnclamped(w0, w1, .83f);
                Ribbon(a, crest, side * (.37f * w0), waist, core, strength * .17f, strength);
                Ribbon(crest, b, waist, side * (.12f * w1), core, strength, strength * .29f);
            }

            void Ribbon(Vector3 a, Vector3 b, Vector3 u, Vector3 v, Ink core, float tail, float tip)
            {
                float f = tail * .45f, g = tip * .45f;
                Quad(a - u * 3.6f, b - v * 3.6f, b - v, a - u, Ink.AmberGlow, 0, 0, g, f);
                Quad(a + u, b + v, b + v * 3.6f, a + u * 3.6f, Ink.AmberGlow, f, g, 0, 0);
                Quad(a - u, b - v, b + v, a + u, core, tail, tip, tip, tail);
            }
        }
    }
}
