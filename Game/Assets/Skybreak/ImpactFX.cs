using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    [DefaultExecutionOrder(900)]
    public sealed class ImpactFX : MonoBehaviour
    {
        // The whole arena shares one world-space mesh. Only the live vertex prefix changes.
        const int TraceLimit = 64, HitLimit = 144, BitLimit = 512, PulseLimit = 16;
        const int QuadLimit = 2 * TraceLimit + 7 * HitLimit + 3 * BitLimit + 30 * PulseLimit;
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
            if ((uint)weapon >= 5) weapon = 0;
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

        public void Spawn(Vector3 feet)
        {
            if (isActiveAndEnabled) fx.Pulse(feet, true, Clock());
        }

        public void Explode(Vector3 pos)
        {
            if (!isActiveAndEnabled) return;
            float now = Clock();
            fx.Pulse(pos, false, now);
            fx.Pulse(pos + Vector3.up * 0.45f, true, now);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(1.6f, 1.1f, 1.2f), Vector3.up, false, 1, false, now, true, false);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(-1.5f, 1.3f, 1.1f), Vector3.up, false, 1, false, now, true, false);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(0.4f, 1.4f, -1.7f), Vector3.up, false, 1, false, now, true, false);
            fx.Shot(pos + Vector3.up * 0.15f, pos + new Vector3(-0.9f, 0.9f, -1.3f), Vector3.up, false, 1, false, now, true, false);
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

        enum Ink { Pit, Steel, Nickel, Ceramic, Copper, Honey, Teal, Mint }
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
            const float Tau = 6.2831853f;
            uint seed = 0x95A71C39;
            Vector3 eye, right, up, forward;
            float tanX, tanY;
            int cursor;
            public float flash = .32f;

            public bool Empty => hits.count + bits.count + waves.count + traces.count == 0;

            public void Clear()
            {
                hits.Clear();
                bits.Clear();
                waves.Clear();
                traces.Clear();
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

            // Up to nine pellets may arrive together. Preserve their impacts, but
            // keep at most two faint paths per muzzle per volley.
            public bool AllowPellet(Vector3 muzzle, float now)
            {
                int count = 0;
                for (int i = traces.count - 1; i >= 0; --i)
                {
                    ref Trace r = ref traces.items[i];
                    if (r.weapon == 1 && now - r.born < .03f && (r.muzzle - muzzle).sqrMagnitude < .0064f &&
                        ++count == 2) return false;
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
                bool pellet = weapon == 1, compact = weapon == 2, precision = weapon == 3;
                Vector3 ray = end - muzzle;
                float distance = ray.magnitude;
                Vector3 dir = distance > .0001f ? ray / distance : Vector3.zero;
                if (trace && distance > (mine ? 1.7f : .9f))
                {
                    float skip = mine ? .96f : .29f;
                    // VX finishes before its 69 ms repeat. The suppressed MR
                    // carries a finer streak farther downrange without extra light.
                    float stop = Mathf.Min(distance - .085f, precision ? 31f : compact ? 12f : mine ? 16f : 22f);
                    float stretch = pellet ? .55f : compact ? .62f : precision ? 1.19f : 1f;
                    float span = Mathf.Min((stop - skip) * .36f, (mine ? 1.6f : 3.3f) * stretch);
                    traces.Add(new Trace
                    {
                        muzzle = muzzle, dir = dir, born = now, life = pellet ? .059f : compact ? .048f : precision ? .085f : .076f,
                        start = skip + span + Range(.04f, .24f) * (stop - skip),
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

                int sparks = pellet || compact ? 2 : (armor ? 5 : 4);
                int chips = pellet || compact ? 1 : (armor ? 3 : 2);
                float phase = Range(0, Tau);
                for (int i = 0; i < sparks + chips; ++i)
                {
                    bool spark = i < sparks;
                    Vector3 outDir = Radial(x, y, phase + i * 2.4f) * Range(.45f, 1f) * (precision ? .62f : 1f)
                        + n * Range(.42f, 1.1f) + tangent * .62f;
                    Ink ink = armor ? Ink.Teal : Ink.Copper;
                    if (spark && i == 0 && !compact) ink = armor ? Ink.Mint : Ink.Honey;
                    if (!spark && !armor) ink = Ink.Nickel;
                    Emit(spark ? Kind.Spark : Kind.Chip, ink, end, end + n * .006f,
                        outDir.normalized * (spark ? Range(2.7f, 5.8f) : Range(1.1f, 2.8f)),
                        (spark ? Range(.104f, .18f) : Range(.18f, .34f)) * (compact ? .69f : 1f),
                        (spark ? Range(.006f, .009f) : Range(.012f, .021f)) * (pellet || compact ? .76f : 1f), now);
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
                if (age < .12f && flash > 0)
                {
                    float heat = (1 - Ease(age / .12f)) * flash * alpha * (h.light ? .36f : .68f);
                    Quad(p - y * .26f, p + x * .82f, p + x * .5f + y * .46f, p + y * .32f,
                        Ink.Copper, 0, heat, heat * .72f, 0);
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
                    fade *= accent ? .87f * flash : .55f + .24f * flash;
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
                bool light = r.weapon == 1 || r.weapon == 2;
                float limit = tanY * (r.mine ? .084f : .16f) * (light ? .64f : 1);
                if (span > limit)
                {
                    float k = limit / span;
                    float along = k * zb / (za * (1f - k) + k * zb);
                    a = Vector3.LerpUnclamped(b, a, along);
                    za = Mathf.LerpUnclamped(zb, za, along);
                }

                // Looking directly down the ray should leave the crosshair clear.
                float fade = Ease((span / tanY - .0012f) * 190f) * Ease((depth - .55f) * 1.6f) *
                    (.58f + .42f * Ease(t * 6f)) * (1f - Ease((t - .23f) * 1.3f));
                if (fade < .005f) return;
                float opacity = r.weapon == 2 ? .46f : r.weapon == 1 ? .53f : r.weapon == 3 ? .7f : .78f;
                float alpha = fade * opacity * (.64f + .36f * flash);
                Vector3 side = Vector3.Cross(r.dir, va).normalized;
                float halfWidth = Mathf.Min(.015f, (.3f * za + .7f * zb) * tanY * .00155f);
                Vector3 wide = side * (halfWidth * (light ? .77f : r.weapon == 3 ? .84f : 1));
                Vector3 waist = Vector3.LerpUnclamped(a, b, .7f);
                Ink tint = r.mine ? Ink.Copper : Ink.Teal;
                Quad(a - wide * .09f, waist - wide, waist + wide, a + wide * .09f,
                    tint, 0, alpha, alpha, 0);
                Quad(waist - wide, b - wide * .11f, b + wide * .11f, waist + wide,
                    tint, alpha, alpha * .32f, alpha * .32f, alpha);
            }
        }
    }
}
