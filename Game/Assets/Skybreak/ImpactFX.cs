using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    [DefaultExecutionOrder(900)]
    public sealed class ImpactFX : MonoBehaviour
    {
        // The whole arena shares one world-space mesh. Only the live vertex prefix changes.
        const int TraceLimit = 80, HitLimit = 144, BitLimit = 640, PulseLimit = 16, ShockLimit = 12;
        const int QuadLimit = 2 * TraceLimit + 7 * HitLimit + 3 * BitLimit + 30 * PulseLimit + 40 * ShockLimit;
        const int MaxProbes = 48;
        const int RampHeight = 16; // Exact texel centers even when the shader samples with half UVs.
        const MeshUpdateFlags Upload = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        static readonly Bounds Arena = new Bounds(new Vector3(0, 10, 0), Vector3.one * 240f);
#if ENABLE_PROFILER
        static readonly Unity.Profiling.ProfilerMarker Probe = new Unity.Profiling.ProfilerMarker("ImpactFX.MuzzleProbe");
        static readonly Unity.Profiling.ProfilerMarker Contacts = new Unity.Profiling.ProfilerMarker("ImpactFX.Contacts");
        static readonly Unity.Profiling.ProfilerMarker Waves = new Unity.Profiling.ProfilerMarker("ImpactFX.Waves");
        static readonly Unity.Profiling.ProfilerMarker Fragments = new Unity.Profiling.ProfilerMarker("ImpactFX.Fragments");
        static readonly Unity.Profiling.ProfilerMarker Trails = new Unity.Profiling.ProfilerMarker("ImpactFX.Traces");
        static readonly Unity.Profiling.ProfilerMarker Submit = new Unity.Profiling.ProfilerMarker("ImpactFX.UploadAndSubmit");
#endif

        Mesh mesh;
        Texture2D ramp;
        Material material;
        RenderParams draw;
        readonly Effects fx = new Effects();
        int probes;
        double epoch = double.NaN;

        // Zero leaves the muted gameplay cues. Even at one there is no additive light.
        public float Flash
        {
            get => fx.flash;
            set => fx.flash = float.IsNaN(value) ? 0f : Mathf.Clamp01(value);
        }

        float Clock()
        {
            double now = Time.timeAsDouble;
            if (double.IsNaN(epoch)) epoch = now;
            return (float)(now - epoch);
        }

        public void Init()
        {
            if (mesh || !isActiveAndEnabled) return;
            var shader = RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Unlit", "impact FX");
            if (!shader)
            {
                Debug.LogError("Skybreak ImpactFX requires URP/Unlit.", this);
                enabled = false;
                return;
            }

            // Linear, premultiplied swatches. RGB <= alpha even on a hot edge, so
            // overlapping shotgun pellets cannot add their way to an HDR white patch.
            ramp = new Texture2D(2, RampHeight, TextureFormat.RGBA32, false, true)
            {
                name = "Relay FX / enamel", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            SetInk(Ink.Pit,     .018f, .028f, .041f, .82f);
            SetInk(Ink.Steel,   .048f, .088f, .126f, .88f);
            SetInk(Ink.Nickel,  .34f,  .41f,  .45f,  .71f);
            SetInk(Ink.Ceramic, .59f,  .56f,  .47f,  .79f);
            SetInk(Ink.Copper,  .71f,  .17f,  .036f, .73f);
            SetInk(Ink.Honey,   .94f,  .47f,  .11f,  .79f);
            SetInk(Ink.Teal,    .026f, .44f,  .41f,  .76f);
            SetInk(Ink.Mint,    .16f,  .73f,  .64f,  .74f);
            SetInk(Ink.Gold,    .96f,  .68f,  .18f,  .84f);
            SetInk(Ink.CyanGold,.52f,  .89f,  .86f,  .88f);
            SetInk(Ink.Crimson, .94f,  .22f,  .10f,  .86f);
            SetInk(Ink.Ash,     .14f,  .14f,  .15f,  .56f);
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
            ramp.SetPixel(1, (int)ink, new Color(r * a, g * a, b * a, a));
        }

        public void Shot(Vector3 muzzle, Vector3 end, Vector3 normal, bool flesh, int weapon, bool mine)
        {
            if (!isActiveAndEnabled || weapon >= 6) return;
            float now = Clock();
            if ((uint)weapon >= 6) weapon = 0;
            bool pellet = weapon == 1;
            bool solid = !flesh && normal.sqrMagnitude > .000001f;
            Vector3 ray = end - muzzle;
            float length = ray.magnitude;
            bool trace = length > (mine ? 1.7f : .9f) && (!pellet || fx.AllowPellet(muzzle, now));
            bool stamp = false;

            // Gameplay raycasts start at the eye. Check the actual muzzle-to-impact
            // chord once, since it can cut through the edge of a different wall.
            if ((solid || trace) && length > .001f && probes < MaxProbes)
            {
#if ENABLE_PROFILER
                using var scope = Probe.Auto();
#endif
                ++probes;
                Vector3 dir = ray / length;
                bool blocked = Physics.Raycast(muzzle, dir, out RaycastHit hit, length + .025f,
                    1, QueryTriggerInteraction.Ignore);
                if (blocked && hit.distance < length - .012f) trace = false;
                if (solid)
                {
                    bool sameFace = blocked && (hit.point - end).sqrMagnitude <= .000144f &&
                        Vector3.Dot(hit.normal, normal.normalized) > .999f && Vector3.Dot(dir, hit.normal) < -.025f;
                    trace &= sameFace;
                    if (sameFace && hit.collider is BoxCollider box && !box.attachedRigidbody)
                    {
                        Transform tr = box.transform;
                        Vector3 scale = tr.lossyScale;
                        Vector3 half = Vector3.Scale(box.size, scale) * .5f;
                        Vector3 local = Vector3.Scale(tr.InverseTransformPoint(end) - box.center, scale);
                        stamp = Effects.Supported(half, local, tr.InverseTransformDirection(hit.normal), end);
                    }
                }
            }
            else trace = false;
            fx.Shot(muzzle, end, normal, flesh, weapon, mine, now, trace, stamp);
        }

        public void Eliminate(Vector3 feet)
        {
            if (isActiveAndEnabled) fx.Pulse(feet, false, Clock());
        }

        public void HeadImpact(Vector3 pos, Vector3 normal, int weapon)
        {
            if (!isActiveAndEnabled) return;
            fx.HeadBurst(pos, normal, weapon, Clock());
        }

        public void Spawn(Vector3 feet)
        {
            if (isActiveAndEnabled) fx.Pulse(feet, true, Clock());
        }

        public void Explode(Vector3 pos)
        {
            if (!isActiveAndEnabled) return;
            float now = Clock();
            fx.ExplodeShock(pos, now);
            fx.Pulse(pos, false, now);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(1.8f, 1.1f, 1.3f), Vector3.up, false, 1, false, now, true, false);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(-1.7f, 1.4f, 1.2f), Vector3.up, false, 1, false, now, true, false);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(0.5f, 1.5f, -1.9f), Vector3.up, false, 1, false, now, true, false);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(-1.1f, 1.0f, -1.5f), Vector3.up, false, 1, false, now, true, false);
        }

        // Call on each client before changing the camera or spawning the next round.
        public void ClearAll()
        {
            fx.Clear();
            epoch = double.NaN;
            probes = 0;
            draw.camera = null;
            if (mesh)
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, 0) { bounds = Arena, vertexCount = 0 }, Upload);
        }

        void LateUpdate()
        {
            probes = 0;
            if (fx.Empty) return;
            if (!mesh) Init();
            if (!mesh) return;

            Camera view = draw.camera;
            if (!view || !view.isActiveAndEnabled) view = Camera.main;
            if (!view) { ClearAll(); return; }
            Transform tr = view.transform;
            float halfFov = Mathf.Tan(view.fieldOfView * (.5f * Mathf.Deg2Rad));
            int count = fx.Build(Clock(), tr.position, tr.right, tr.up, halfFov, view.aspect);
            if (count == 0) return;

#if ENABLE_PROFILER
            using var scope = Submit.Auto();
#endif
            mesh.SetVertexBufferData(fx.vertices, 0, 0, count, 0, Upload);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count / 4 * 6)
                { bounds = Arena, vertexCount = count }, Upload);
            draw.camera = view;
            Graphics.RenderMesh(draw, mesh, 0, Matrix4x4.identity);
        }

        void OnDisable() => ClearAll();

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (material) Destroy(material);
            if (ramp) Destroy(ramp);
        }

        enum Ink { Pit, Steel, Nickel, Ceramic, Copper, Honey, Teal, Mint, Gold, CyanGold, Crimson, Ash }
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
            public Vector3 muzzle, dir;
            public float born, life, start, stop, length;
            public int weapon;
            public bool mine;
        }

        struct Contact
        {
            public Vector3 p, normal, x, y;
            public float born, life, radius;
            public bool armor, light;
        }

        struct Bit
        {
            public Vector3 p, velocity, source;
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

        struct Shock
        {
            public Vector3 p;
            public float born, life, maxRadius, angle;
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

            public void Clear() => count = replace = 0;
            public void Remove(int i) => items[i] = items[--count];
        }

        sealed class Effects
        {
            public readonly Vertex[] vertices = new Vertex[QuadLimit * 4];
            readonly Pool<Trace> traces = new Pool<Trace>(TraceLimit);
            readonly Pool<Contact> hits = new Pool<Contact>(HitLimit);
            readonly Pool<Bit> bits = new Pool<Bit>(BitLimit);
            readonly Pool<Wave> waves = new Pool<Wave>(PulseLimit);
            readonly Pool<Shock> shocks = new Pool<Shock>(ShockLimit);
            const float Tau = 6.2831853f;
            uint seed = 0x95A71C39;
            Vector3 eye, right, up, forward;
            float tanX, tanY;
            int cursor;
            public float flash = .32f;

            public bool Empty => hits.count + bits.count + waves.count + traces.count + shocks.count == 0;

            public void Clear()
            {
                hits.Clear();
                bits.Clear();
                waves.Clear();
                traces.Clear();
                shocks.Clear();
                seed = 0x95A71C39;
                cursor = 0;
            }

            // The arena uses layer-zero boxes for collision, but its render mesh has
            // bevels, recessed cargo skins, deck seams and thin glass. A spark alone
            // is preferable to a persistent mark on an unsupported patch.
            public static bool Supported(Vector3 half, Vector3 local, Vector3 n, Vector3 world)
            {
                Vector3 edge = half - new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
                if (Mathf.Abs(half.y - 1.34f) < .01f && Mathf.Abs(Mathf.Max(half.x, half.z) - 3.1f) < .01f)
                    return false; // Ribbed cargo sides can sit several centimetres behind the collision plane.
                if (Mathf.Abs(n.y) > .999f)
                {
                    if (half.y < .28f || Mathf.Abs(edge.y) > .004f || local.y * n.y <= 0 ||
                        edge.x < .15f || edge.z < .15f) return false;
                    if (Mathf.Abs(world.y) < .005f && n.y > 0)
                    {
                        float x = Mathf.Abs(world.x - 4 * Mathf.Round(world.x * .25f));
                        float z = Mathf.Abs(world.z - 4 * Mathf.Round(world.z * .25f));
                        if (x < .05f || z < .05f || x + z < .17f) return false;
                    }
                    return true;
                }
                if (edge.y < .085f) return false;
                if (Mathf.Abs(n.x) > .999f)
                    return half.x >= .28f && Mathf.Abs(edge.x) < .004f && local.x * n.x > 0 && edge.z > .3f;
                return Mathf.Abs(n.z) > .999f && half.z >= .28f && Mathf.Abs(edge.z) < .004f &&
                    local.z * n.z > 0 && edge.x > .3f;
            }

            // Up to nine pellets may arrive together. Preserve their impacts and
            // show up to five short fan streaks per muzzle per volley.
            public bool AllowPellet(Vector3 muzzle, float now)
            {
                int count = 0;
                for (int i = traces.count - 1; i >= 0; --i)
                {
                    ref Trace r = ref traces.items[i];
                    if (r.weapon == 1 && now - r.born < .03f && (r.muzzle - muzzle).sqrMagnitude < .0064f &&
                        ++count == 5) return false;
                }
                return true;
            }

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

            public void Shot(Vector3 muzzle, Vector3 end, Vector3 normal, bool armor, int weapon,
                bool mine, float now, bool trace, bool stamp)
            {
                bool pellet = weapon == 1, compact = weapon == 2, precision = weapon == 3, sniper = weapon == 4, pistol = weapon == 5;
                Vector3 ray = end - muzzle;
                float distance = ray.magnitude;
                Vector3 dir = distance > .0001f ? ray / distance : Vector3.zero;
                if (trace && distance > (mine ? 1.7f : .9f))
                {
                    float skip = mine ? (sniper ? .68f : .96f) : .29f;
                    // 分枪型曳光弹道：
                    // SR-9 狙击枪：0.25s 青金/冷白穿甲长尾迹；
                    // AX-30 / MR-12 / VX-45 / P-19：暖金琥珀清晰弹道；
                    // SG-7 霰弹枪：短促扇形火束。
                    float stop = Mathf.Min(distance - .085f,
                        sniper ? 60f : precision ? 34f : compact ? 14f : pistol ? 18f : mine ? 22f : 26f);
                    float stretch = sniper ? 1.65f : precision ? 1.28f : pellet ? .66f : compact ? .70f : pistol ? .82f : 1.05f;
                    float span = Mathf.Min((stop - skip) * (sniper ? .58f : .38f),
                        (mine ? (sniper ? 4.8f : 1.9f) : (sniper ? 6.4f : 3.6f)) * stretch);
                    float life = sniper ? .25f : precision ? .115f : pellet ? .068f : compact ? .056f : pistol ? .072f : .088f;
                    traces.Add(new Trace
                    {
                        muzzle = muzzle, dir = dir, born = now, life = life,
                        start = skip + span + Range(sniper ? .01f : .04f, sniper ? .12f : .24f) * (stop - skip),
                        stop = stop, length = span, mine = mine, weapon = weapon
                    });
                }
                if (normal.sqrMagnitude < .000001f) return;
                Vector3 n = normal.normalized;
                // Unsupported hard surfaces still need sparks, but they cannot
                // draw a stable mark. Do not retain an invisible Contact or let
                // it suppress a later visible hit on the same frame.
                bool keepContact = armor || stamp;
                if (keepContact)
                {
                    float merge = armor ? .235f : .053f;
                    for (int i = hits.count - 1; i >= 0; --i)
                    {
                        ref Contact old = ref hits.items[i];
                        if (old.armor != armor || now - old.born >= old.life) continue;
                        Vector3 gap = end - old.p;
                        if (gap.sqrMagnitude >= merge * merge || Vector3.Dot(old.normal, n) < (armor ? .88f : .999f) ||
                            Mathf.Abs(Vector3.Dot(gap, n)) > (armor ? .14f : .002f)) continue;
                        if (now - old.born < .028f) return;
                        // Refresh the exact surface point, never average positions across a seam.
                        hits.Remove(i);
                        break;
                    }
                }

                Vector3 x = Vector3.Cross(Mathf.Abs(n.y) < .95f ? Vector3.up : Vector3.forward, n).normalized;
                Vector3 y = Vector3.Cross(n, x);
                Vector3 tangent = dir - Vector3.Dot(dir, n) * n;
                x = tangent.sqrMagnitude > .015f ? tangent.normalized : Radial(x, y, Range(0, Tau));
                y = Vector3.Cross(n, x);
                if (keepContact)
                {
                    hits.Add(new Contact
                    {
                        p = end, normal = n, x = x, y = y, born = now, armor = armor, light = pellet || compact,
                        life = armor ? (compact ? .108f : .155f) :
                            !stamp ? .03f : compact ? Range(.63f, .88f) : Range(1.12f, 1.63f),
                        radius = !stamp ? 0 : pellet ? .013f : compact ? .014f : precision ? .021f : Range(.016f, .021f)
                    });
                }

                int sparks = pellet || compact ? 3 : (armor ? 6 : 5);
                int chips = pellet || compact ? 2 : (armor ? 3 : 2);
                float phase = Range(0, Tau);
                for (int i = 0; i < sparks + chips; ++i)
                {
                    bool spark = i < sparks;
                    Vector3 outDir = Radial(x, y, phase + i * 2.4f) * Range(.45f, 1f) * (precision || sniper ? .68f : 1f)
                        + n * Range(.42f, 1.15f) + tangent * .62f;
                    Ink ink = armor ? (i % 2 == 0 ? Ink.Honey : Ink.Teal) : (i % 2 == 0 ? Ink.Gold : Ink.Copper);
                    if (spark && i == 0 && !compact) ink = armor ? Ink.Mint : Ink.Gold;
                    if (!spark && !armor) ink = Ink.Nickel;
                    Emit(spark ? Kind.Spark : Kind.Chip, ink, end, end + n * .006f,
                        outDir.normalized * (spark ? Range(3.1f, 6.4f) : Range(1.3f, 3.0f)),
                        (spark ? Range(.12f, .21f) : Range(.18f, .34f)) * (compact ? .72f : 1f),
                        (spark ? Range(.007f, .011f) : Range(.013f, .022f)) * (pellet || compact ? .80f : sniper ? 1.18f : 1f), now);
                }
            }

            // 爆头命中高对比度金红星芒与能量碎屑爆发（独立于 hits 池，避免干扰普通接触计数）。
            public void HeadBurst(Vector3 pos, Vector3 normal, int weapon, float now)
            {
                Vector3 n = normal.sqrMagnitude > .0001f ? normal.normalized : Vector3.up;
                Vector3 x = Vector3.Cross(Mathf.Abs(n.y) < .95f ? Vector3.up : Vector3.forward, n).normalized;
                Vector3 y = Vector3.Cross(n, x);
                float phase = Range(0, Tau);
                bool sniper = weapon == 4;
                int sparks = sniper ? 12 : 9;
                int chips = sniper ? 6 : 4;
                for (int i = 0; i < sparks + chips; ++i)
                {
                    bool spark = i < sparks;
                    Vector3 outDir = Radial(x, y, phase + i * (Tau / sparks)) * Range(.55f, 1.0f)
                        + n * Range(.25f, .95f) + Vector3.up * Range(.08f, .45f);
                    Ink ink = spark
                        ? (i % 2 == 0 ? Ink.Crimson : Ink.Gold)
                        : (i % 2 == 0 ? Ink.Gold : Ink.Crimson);
                    Emit(spark ? Kind.Spark : Kind.Chip, ink, pos, pos + n * .015f,
                        outDir.normalized * (spark ? Range(4.2f, 8.2f) : Range(1.9f, 4.0f)),
                        spark ? Range(.22f, .34f) : Range(.26f, .44f),
                        spark ? Range(.013f, .021f) : Range(.020f, .032f), now);
                }
            }

            // HE-1 爆炸扩散冲击波光环（0.30s 迅速放大至 7.8m 并淡出）。
            public void ExplodeShock(Vector3 pos, float now)
            {
                float phase = Range(0, Tau);
                shocks.Add(new Shock
                {
                    p = pos, born = now, life = .30f, maxRadius = 7.8f, angle = phase
                });
                // 额外散发暗灰烟尘与暖橘火星，增强爆炸层次与威慑力。
                for (int i = 0; i < 14; ++i)
                {
                    Vector3 axis = Radial(Vector3.right, Vector3.forward, phase + i * (Tau / 14f));
                    bool spark = i % 2 == 0;
                    Vector3 vel = axis * Range(2.8f, 6.2f) + Vector3.up * Range(1.6f, 4.8f);
                    Emit(spark ? Kind.Spark : Kind.Plate, spark ? Ink.Gold : Ink.Ash,
                        pos + Vector3.up * .3f, pos + axis * .25f + Vector3.up * .25f, vel,
                        spark ? Range(.22f, .36f) : Range(.34f, .52f),
                        spark ? Range(.014f, .024f) : Range(.055f, .11f), now);
                }
            }

            void Emit(Kind kind, Ink ink, Vector3 source, Vector3 p, Vector3 velocity, float life, float size, float now)
            {
                bits.Add(new Bit
                {
                    kind = kind, ink = ink, source = source, p = p, velocity = velocity, life = life, size = size,
                    angle = Range(0, Tau), spin = Range(-16f, 16f), born = now
                });
            }

            public void Pulse(Vector3 feet, bool spawn, float now)
            {
                float phase = Range(0, Tau);
                waves.Add(new Wave { p = feet, born = now, angle = phase, life = spawn ? .58f : .4f, spawn = spawn });
                Vector3 source = feet + Vector3.up * 1.12f;
                int count = spawn ? 14 : 23;
                for (int i = 0; i < count; ++i)
                {
                    Vector3 axis = Radial(Vector3.right, Vector3.forward, phase + i * 2.4f);
                    if (spawn)
                    {
                        Vector3 offset = axis * Range(.37f, .56f);
                        Emit(Kind.Lift, i % 4 == 0 ? Ink.Mint : Ink.Teal, source, feet + offset + Vector3.up * .032f,
                            Vector3.up * Range(.86f, 1.74f) - offset * .53f,
                            Range(.33f, .49f), Range(.006f, .012f), now + Range(0, .078f));
                    }
                    else
                    {
                        Vector3 origin = feet + axis * Range(.12f, .27f) + Vector3.up * Range(.23f, 1.76f);
                        Vector3 velocity = axis * Range(1.16f, 2.56f) + Vector3.up * Range(.18f, 2.33f);
                        if (i % 3 == 0)
                            Emit(Kind.Spark, Ink.Mint, source, origin, velocity * 1.5f, Range(.18f, .27f), .01f, now);
                        else
                            Emit(Kind.Plate, i % 5 == 0 ? Ink.Copper : Ink.Teal, source, origin, velocity,
                                Range(.37f, .59f), Range(.034f, .078f), now);
                    }
                }
            }

            public int Build(float now, Vector3 camera, Vector3 cameraRight, Vector3 cameraUp,
                float halfFov, float aspect)
            {
                cursor = 0;
                eye = camera;
                right = cameraRight;
                up = cameraUp;
                forward = Vector3.Cross(right, up);
                tanY = halfFov;
                tanX = halfFov * aspect;
#if ENABLE_PROFILER
                using (Contacts.Auto())
#endif
                for (int i = hits.count - 1; i >= 0; --i)
                {
                    ref Contact h = ref hits.items[i];
                    float age = now - h.born;
                    if (age >= h.life) hits.Remove(i);
                    else if (age >= 0 && (h.armor || h.radius > 0)) DrawHit(in h, age);
                }
#if ENABLE_PROFILER
                using (Waves.Auto())
#endif
                for (int i = waves.count - 1; i >= 0; --i)
                {
                    ref Wave w = ref waves.items[i];
                    float t = (now - w.born) / w.life;
                    if (t >= 1) waves.Remove(i);
                    else if (t >= 0) DrawWave(in w, t);
                }
                for (int i = shocks.count - 1; i >= 0; --i)
                {
                    ref Shock s = ref shocks.items[i];
                    float t = (now - s.born) / s.life;
                    if (t >= 1) shocks.Remove(i);
                    else if (t >= 0) DrawShock(in s, t);
                }
#if ENABLE_PROFILER
                using (Fragments.Auto())
#endif
                for (int i = bits.count - 1; i >= 0; --i)
                {
                    ref Bit b = ref bits.items[i];
                    float age = now - b.born;
                    if (age >= b.life) bits.Remove(i);
                    else if (age >= 0) DrawBit(in b, age);
                }
#if ENABLE_PROFILER
                using (Trails.Auto())
#endif
                for (int i = traces.count - 1; i >= 0; --i)
                {
                    ref Trace r = ref traces.items[i];
                    float t = (now - r.born) / r.life;
                    if (t >= 1) traces.Remove(i);
                    else if (t >= 0) DrawTrace(in r, t);
                }
                return cursor;
            }

            // Camera-space fades keep first-person deaths, close walls and passing
            // rounds out of the near plane. No delayed flashes when a frame is skipped.
            static float Ease(float t)
            {
                t = Mathf.Clamp01(t);
                return t * t * (3 - 2 * t);
            }

            bool Visible(Vector3 offset, float z, float pad)
            {
                return z > .42f && Mathf.Abs(Vector3.Dot(offset, right)) < z * tanX + pad &&
                    Mathf.Abs(Vector3.Dot(offset, up)) < z * tanY + pad;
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
                Vector3 offset = h.p - eye;
                float z = Vector3.Dot(offset, forward);
                if (!Visible(offset, z, h.armor ? .2f : .04f)) return;
                float facing = -Vector3.Dot(offset, h.normal) / offset.magnitude;
                float alpha = Ease((facing - .23f) * 3.3f) * Ease((z - .52f) * 1.65f);
                if (alpha <= .001f) return;

                if (h.armor)
                {
                    float t = age / h.life;
                    float strength = alpha * (h.light ? .43f : .67f) * (.73f + .27f * flash);
                    float r = Mathf.Min(.052f + .087f * t, .044f * z * tanY);
                    Band(h.p + h.normal * .004f, h.x, h.y, r, r * .145f, .28f * t,
                        Ink.Teal, strength * (1 - Ease(t)), 1);
                    return;
                }

                // Stay within a millimetre of the verified face. Fade before grazing
                // angles or subpixel projection can produce shimmer and parallax.
                float coverage = h.radius / (z * tanY);
                alpha *= Ease((coverage - .00068f) * 1150f) * Ease((h.life - age) * 2.65f);
                if (alpha <= .001f) return;
                Vector3 p = h.p + h.normal * .0008f;
                Vector3 x = h.x * h.radius, y = h.y * h.radius;
                Disc(p, x * 1.28f, y * 1.12f, Ink.Pit, alpha * .84f, 0);
                Quad(p - x, p + y * .74f, p + x * .87f, p - y * .64f,
                    Ink.Pit, alpha * .62f, alpha * .8f, alpha, alpha * .73f);
                Quad(p - x, p - y * .64f, p - y * .79f, p - x * .74f - y * .35f,
                    Ink.Nickel, .05f * alpha, .51f * alpha, .4f * alpha, .07f * alpha);
                if (age < .16f && flash > 0)
                {
                    float heat = (1 - Ease(age / .16f)) * flash * alpha * (h.light ? .45f : .82f);
                    Quad(p - y * .34f, p + x * .95f, p + x * .58f + y * .54f, p + y * .40f,
                        Ink.Gold, 0, heat, heat * .78f, 0);
                }
            }

            // Interrupted six-part scan. Rotate the existing basis rather than
            // evaluating new trigonometric functions for every segment.
            void Band(Vector3 p, Vector3 x, Vector3 y, float r, float width, float phase,
                Ink ink, float power, int steps)
            {
                float cs = Mathf.Cos(phase), sn = Mathf.Sin(phase);
                Vector3 a = x * cs + y * sn, tangent = y * cs - x * sn;
                float step = .72f * (Tau / 6) / steps;
                float c = Mathf.Cos(step), s = Mathf.Sin(step);
                for (int i = 0; i < 6; ++i)
                {
                    Vector3 u = a, v = tangent;
                    for (int j = 0; j < steps; ++j)
                    {
                        Vector3 next = u * c + v * s;
                        float start = j == 0 ? power * .16f : power;
                        Quad(p + u * r, p + next * r, p + next * (r + width), p + u * (r + width),
                            ink, start, power, power, start);
                        v = v * c - u * s;
                        u = next;
                    }
                    Vector3 old = a;
                    a = a * .5f + tangent * .8660254f;
                    tangent = tangent * .5f - old * .8660254f;
                }
            }

            void DrawWave(in Wave w, float t)
            {
                Vector3 offset = w.p + Vector3.up * 1.12f - eye;
                float z = Vector3.Dot(offset, forward);
                if (z <= 1.05f || !Visible(offset, z, 1.65f)) return;
                float fade = Ease((z - 1.05f) * .85f) * Ease(t * 5f) * (1 - Ease((t - .43f) * 1.76f));
                fade *= .53f + .22f * flash;
                float ease = t * (2f - t);
                Vector3 floor = w.p + Vector3.up * .018f;
                if (w.spawn)
                {
                    float radius = .57f - .25f * ease;
                    Band(floor, Vector3.right, Vector3.forward, radius, .022f, w.angle + t, Ink.Teal, fade, 3);
                    Vector3 scan = floor + Vector3.up * (1.74f * t);
                    Band(scan, Vector3.right, Vector3.forward, radius * .81f, .014f, w.angle - 1.25f * t,
                        Ink.Teal, fade * .68f, 2);
                }
                else
                {
                    Vector3 chest = w.p + Vector3.up * 1.04f;
                    Band(chest, Vector3.right, Vector3.forward, .18f + .52f * ease, .022f,
                        w.angle + .67f * t, Ink.Teal, fade, 3);
                }
            }

            void DrawShock(in Shock s, float t)
            {
                Vector3 offset = s.p + Vector3.up * .3f - eye;
                float z = Vector3.Dot(offset, forward);
                if (z <= .8f || !Visible(offset, z, s.maxRadius + 1.2f)) return;
                float ease = 1f - (1f - t) * (1f - t) * (1f - t);
                float alpha = (1f - Ease((t - .15f) / .85f)) * (.68f + .32f * flash);
                if (alpha <= .005f) return;

                // 主扩散冲击波光环（暖金/铜色快速扩张并淡出）。
                float r = .55f + (s.maxRadius - .55f) * ease;
                float width = Mathf.Lerp(.42f, .09f, t);
                Vector3 ground = s.p + Vector3.up * .18f;
                Band(ground, Vector3.right, Vector3.forward, r, width, s.angle + .4f * t, Ink.Gold, alpha * .92f, 2);

                // 外扩烟尘暗环（略滞后于主冲击波，营造厚度与层次）。
                float smokeR = .40f + (s.maxRadius * .80f - .40f) * ease;
                Band(ground + Vector3.up * .32f, Vector3.right, Vector3.forward, smokeR, Mathf.Lerp(.55f, .24f, t),
                    s.angle - .3f * t, Ink.Ash, alpha * .58f, 2);

                // 瞬态暖橘闪光核心（前 38% 生命周期）。
                if (t < .38f && flash > 0f)
                {
                    float ft = t / .38f;
                    float glow = (1f - Ease(ft)) * (.55f + .45f * flash);
                    float fr = Mathf.Lerp(1.85f, .35f, ft);
                    Vector3 x = right * fr, y = up * fr;
                    Disc(s.p + Vector3.up * .48f, x, y, Ink.Honey, glow, 0f);
                }
            }

            void DrawBit(in Bit b, float age)
            {
                float distance2 = (b.source - eye).sqrMagnitude;
                if (distance2 <= .49f) return;
                float t = age / b.life;
                bool lift = b.kind == Kind.Lift;
                float elapsed = age + .009f;
                Vector3 p = lift ? b.p + b.velocity * (t * (1.6f - .6f * t)) :
                    b.p + b.velocity * (elapsed * (1f - .32f * t)) - Vector3.up * (4.905f * elapsed * elapsed);
                Vector3 offset = p - eye;
                float z = Vector3.Dot(offset, forward);
                if (p.y < 0 || !Visible(offset, z, .17f)) return;

                float extent = z * tanY;
                float coverage = b.size / extent;
                float fade = (1 - Ease((t - .23f) * 1.3f)) * Ease((distance2 - .49f) * .55f) *
                    Ease((z - .42f) * 1.7f) * Ease((coverage - .00024f) * 2300f);
                float size = b.size * (1 - t * .4f);
                if (fade < .005f) return;
                if (lift || b.kind == Kind.Spark)
                {
                    // High accents vanish at Flash = 0. The remaining copper/teal
                    // strokes carry direction without a white core or a light sprite.
                    bool accent = b.ink == Ink.Mint || b.ink == Ink.Honey;
                    bool crit = b.ink == Ink.Crimson || b.ink == Ink.Gold;
                    fade *= accent ? .87f * flash : crit ? (.62f + .38f * flash) : (.55f + .24f * flash);
                    if (fade <= .002f) return;
                    Vector3 velocity = lift ? b.velocity : b.velocity * (1 - .64f * t) - Vector3.up * (9.81f * elapsed);
                    Vector3 strand = velocity * (lift ? Mathf.Min(.063f, t) : Mathf.Min(.018f, elapsed * .86f));
                    strand = Vector3.ClampMagnitude(strand, extent * .031f);
                    Vector3 side = Vector3.Cross(strand, offset).normalized * Mathf.Min(size, extent * .002f);
                    Quad(p - strand, p - side, p + strand * .13f, p + side, b.ink, 0, fade, fade, fade);
                    return;
                }

                // A folded facet and narrow contrasting edge give the plates form.
                bool plate = b.kind == Kind.Plate;
                size = Mathf.Min(size, extent * (plate ? .022f : .01f));
                float turn = b.angle + age * b.spin;
                float c = Mathf.Cos(turn), s = Mathf.Sin(turn);
                Vector3 x = (right * c + up * s) * size;
                Vector3 y = (up * c - right * s) * (size * (.22f + .48f * Mathf.Abs(Mathf.Sin(1.7f * turn))));
                Vector3 a = p - x - .4f * y, b1 = p - .62f * x + y;
                Vector3 b2 = p + x + .52f * y, b3 = p + .46f * x - y;
                Quad(a, b1, b2, b3, Ink.Steel, fade, fade, fade, fade);
                if (plate)
                    Quad(a, b1, b2, p + y * .04f, Ink.Ceramic, .29f * fade, .83f * fade, .58f * fade, .26f * fade);
                Quad(a, b3, b3 + y * .36f, a + y * .13f, b.ink, fade, fade, fade, fade);
            }

            void DrawTrace(in Trace r, float t)
            {
                float head = Mathf.LerpUnclamped(r.start, r.stop, t * (1.35f - .35f * t));
                Vector3 b = r.muzzle + r.dir * head;
                Vector3 a = b - r.dir * (r.length * (1f - .38f * t));
                Vector3 va = a - eye, vb = b - eye;
                float za = Vector3.Dot(va, forward), zb = Vector3.Dot(vb, forward);
                float depth = Mathf.Min(za, zb);
                if (depth < .55f || !Visible(vb, zb, r.length + .04f)) return;

                // Limit projected length as well as world length. The perspective
                // correction keeps a passing round on its ray even at high zoom.
                float span = (va / za - vb / zb).magnitude;
                bool light = r.weapon == 1 || r.weapon == 2 || r.weapon == 5;
                bool sniper = r.weapon == 4;
                bool precision = r.weapon == 3;
                float limit = tanY * (sniper ? (r.mine ? .16f : .28f) : (r.mine ? .095f : .18f)) * (light ? .68f : 1f);
                if (span > limit)
                {
                    float k = limit / span;
                    float along = k * zb / (za * (1f - k) + k * zb);
                    a = Vector3.LerpUnclamped(b, a, along);
                    za = Mathf.LerpUnclamped(zb, za, along);
                }

                // Looking directly down the ray should leave the crosshair clear.
                float fade = Ease((span / tanY - .0012f) * 190f) * Ease((depth - .55f) * 1.6f) *
                    (.58f + .42f * Ease(t * 6f)) * (1f - Ease((t - (sniper ? .32f : .23f)) * (sniper ? 1.47f : 1.3f)));
                if (fade < .005f) return;
                float opacity = sniper ? .94f : precision ? .84f : r.weapon == 2 ? .56f : r.weapon == 1 ? .64f : r.weapon == 5 ? .68f : .80f;
                float alpha = fade * opacity * (.68f + .32f * flash);
                Vector3 side = Vector3.Cross(r.dir, va).normalized;
                float halfWidth = Mathf.Min(sniper ? .026f : .017f, (.3f * za + .7f * zb) * tanY * (sniper ? .00245f : .00165f));
                float widthMul = sniper ? 1.55f : precision ? .92f : r.weapon == 1 ? .84f : light ? .76f : 1.02f;
                Vector3 wide = side * (halfWidth * widthMul);
                Vector3 waist = Vector3.LerpUnclamped(a, b, sniper ? .78f : .7f);
                Ink tint = sniper ? Ink.CyanGold : (r.mine ? Ink.Gold : Ink.Copper);
                Quad(a - wide * .09f, waist - wide, waist + wide, a + wide * .09f,
                    tint, 0, alpha, alpha, 0);
                Quad(waist - wide, b - wide * .11f, b + wide * .11f, waist + wide,
                    tint, alpha, alpha * (sniper ? .48f : .34f), alpha * (sniper ? .48f : .34f), alpha);
            }
        }
    }
}
