using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    /// <summary>Camera-local presentation only. The controller owns aiming, hits, ammo and timing.</summary>
    public sealed class ViewGun : MonoBehaviour
    {
        const int GunLayer = 8;
        const float Mm = .001f;

        // Geometry is authored in millimetres around the optical centre, transforms in metres.
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Vector3 M(float x, float y, float z) => V(x, y, z) * Mm;

        sealed class Rig
        {
            public Transform root, bolt, magazine, foreEnd, muzzle, flash, dot;
            public Vector3 magSocket, support;
        }

        readonly List<Object> owned = new List<Object>();
        readonly Rig[] rigs = new Rig[2];
        Rig active;
        Transform supportHand, leftArm, rightArm;
        Material metal, fabric, lightInk, glass;
        float gait, run, movement, swayX, swayY, shotTime, impulse, swap;
        int shotNumber, shotFrame;

        public Vector3 Muzzle => active != null ? active.muzzle.position : transform.position;

        public void Init(Camera view)
        {
            if (active != null) return;
            if (transform.parent == null && view != null && view.transform != transform)
                transform.SetParent(view.transform, false);
            gameObject.layer = GunLayer;
            transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.localScale = Vector3.one;

            BuildMaterials();
            rigs[0] = BuildGun(false);
            rigs[1] = BuildGun(true);
            active = rigs[0];
            rigs[1].root.gameObject.SetActive(false);
            supportHand = BuildHand(true);
            BuildHand(false);
            leftArm = BuildSleeve(true);
            rightArm = BuildSleeve(false);
            shotTime = 10f;
            shotFrame = -1;
            Pose(0, 0f, 0f, -1f, 0f, 0f, false);
        }

        public void Fire()
        {
            if (active == null) return;
            shotTime = 0f;
            shotFrame = Time.frameCount;
            impulse = Mathf.Min(1.24f, 1f + impulse * .26f);
            ++shotNumber;
            active.flash.localRotation = Quaternion.Euler(0f, 0f, (shotNumber * 137) % 360);
            active.flash.localScale = Vector3.one;
            active.flash.gameObject.SetActive(true);
        }

        static float Ease(float a, float b, float t)
        {
            float u = Mathf.Clamp01((t - a) / (b - a));
            return u * u * (3f - 2f * u);
        }

        public void Pose(int weapon, float ads, float speed, float reload,
                         float deltaYaw, float deltaPitch, bool sprint)
        {
            if (active == null) return;
            bool scatter = weapon == 1;
            Rig gun = rigs[scatter ? 1 : 0];
            if (gun != active)
            {
                active.flash.gameObject.SetActive(false);
                active.root.gameObject.SetActive(false);
                active = gun;
                active.root.gameObject.SetActive(true);
                shotTime = 10f;
                impulse = 0f;
                swap = 1f;
            }

            float dt = Mathf.Min(.1f, Time.deltaTime);
            float follow = 1f - Mathf.Exp(-13f * dt);
            speed = Mathf.Clamp01(speed);
            movement += (speed - movement) * follow;
            run += ((sprint ? speed : 0f) - run) * follow;
            float turn = 1f / Mathf.Max(.003f, dt * 60f);
            swayX += (Mathf.Clamp(deltaYaw * turn, -4f, 4f) - swayX) * follow;
            swayY += (Mathf.Clamp(deltaPitch * turn, -4f, 4f) - swayY) * follow;
            gait = (gait + dt * (6.7f + 3.6f * movement + 2.4f * run)) % (2f * Mathf.PI);
            float step = Mathf.Sin(gait), bounce = Mathf.Cos(gait * 2f);
            float breath = Mathf.Sin(Time.time * 1.77f);
            float t = Mathf.Clamp01(reload);
            float work = Ease(0f, .19f, t) * (1f - Ease(.76f, 1f, t));
            float aim = Mathf.Clamp01(ads) * (1f - work);
            float free = 1f - aim;
            float dash = run * (1f - work);
            swap = Mathf.MoveTowards(swap, 0f, dt * 5.7f);
            float raise = swap * swap;

            if (shotFrame != Time.frameCount) shotTime += dt;
            float age = shotTime / (scatter ? .075f : .049f);
            if (gun.flash.gameObject.activeSelf)
            {
                if (age >= 1f) gun.flash.gameObject.SetActive(false);
                else gun.flash.localScale = V(1f - age * age, 1f - age * age, 1f - .55f * age);
            }

            impulse *= Mathf.Exp(-(scatter ? 10.5f : 17f) * dt);
            float kick = impulse * (scatter ? 1.85f : 1f);
            float side = (shotNumber & 1) == 0 ? 1f : -1f;
            float pump = scatter ? Ease(.075f, .21f, shotTime) * (1f - Ease(.23f, .38f, shotTime)) : 0f;
            float seat = Ease(.665f, .707f, t) * (1f - Ease(.707f, .78f, t));
            float rack = Ease(.76f, .825f, t) * (1f - Ease(.825f, .88f, t));
            float cycle = Mathf.Max(rack, scatter ? pump : impulse);
            gun.bolt.localPosition = M(0, 0, -36f * cycle);
            Vector3 slide = M(0, 0, -57f * Mathf.Max(pump, scatter ? rack : 0f));
            if (scatter) gun.foreEnd.localPosition = slide;

            Vector3 hip = M(scatter ? 163 : 154, scatter ? -101 : -96, scatter ? 368 : 349);
            hip += M(step * movement * (6f + 10f * dash) - 1.95f * swayX + 1.45f * breath,
                     bounce * movement * (3.7f + 5.5f * dash) + 1.55f * swayY + 1.9f * breath,
                     step * movement * 3.5f);
            hip += M(7, -37, 20) * dash + M(13, -121, 4) * raise;
            hip += M(-50, 108, 49) * work + M(0, 6, 0) * seat;
            Vector3 angles = V(-3.4f + .4f * movement * bounce + .39f * swayY,
                               -10.6f - .54f * swayX + .6f * movement * step,
                               -5.5f + .47f * swayX - 1.3f * movement * step);
            angles += V(8, -21, 28) * dash + V(14, -7, -12) * raise;
            angles += V(5, -13, -37) * work + V(-2, 0, 2) * seat;

            // No lateral displacement at full ADS. Even recoil rotates around the dot.
            Vector3 pivot = Vector3.Lerp(hip, M(0, 0, scatter ? 355 : 331), aim);
            pivot += M(1.5f * side * free, 4f * free, -21f) * kick;
            angles = angles * free + V(-3.8f + 2.74f * aim, .53f * side, 1.05f * side) * kick;
            Quaternion rotation = Quaternion.Euler(angles);
            transform.SetLocalPositionAndRotation(pivot, rotation);
            AimDot(gun.dot, pivot, rotation, aim);

            ReloadHand(gun, t, slide, seat, scatter);
            // Sleeves meet the animated wrists and disappear below the camera, even in ADS.
            Vector3 cuff = supportHand.localPosition + supportHand.localRotation * M(-75, -50, -63);
            FitSleeve(leftArm, cuff, M(-245, -374, 135));
            FitSleeve(rightArm, M(54, -171, -104), M(287, -356, 65));
        }

        // Intersect the camera's forward ray with the lens plane, even during the raise.
        // Fade at the eye box boundary before the projected dot can escape the bezel.
        static void AimDot(Transform dot, Vector3 pivot, Quaternion rotation, float aim)
        {
            float visible = Ease(.77f, .94f, aim);
            Vector3 hit = Vector3.zero;
            if (visible > 0 && aim < 1f)
            {
                Quaternion inverse = Quaternion.Inverse(rotation);
                Vector3 ray = inverse * Vector3.forward;
                Vector3 offset = inverse * V(pivot.x, pivot.y, 0);
                hit = ray * (offset.z / ray.z) - offset;
                float edge = Mathf.Max(Mathf.Abs(hit.x), 1.25f * Mathf.Abs(hit.y));
                visible *= 1f - Ease(.014f, .020f, edge);
            }
            if (dot.gameObject.activeSelf != (visible > 0f))
                dot.gameObject.SetActive(visible > 0f);
            if (visible > 0f)
            {
                dot.localPosition = hit;
                dot.localScale = Vector3.one * visible;
            }
        }

        void ReloadHand(Rig gun, float t, Vector3 slide, float seat, bool scatter)
        {
            float grasp = Ease(.045f, .227f, t) * (1f - Ease(.727f, .919f, t));
            float pull = Ease(.232f, .387f, t) * (1f - Ease(.571f, .701f, t));
            float low = Ease(.325f, .462f, t) * (1f - Ease(.48f, .609f, t));
            float approach = Mathf.Sin(Mathf.PI * grasp);
            Vector3 mag = gun.magSocket + M(-16, -149, 24) * pull
                        + M(94, -326, -61) * low + M(0, 4, 0) * seat;
            Quaternion tilt = Quaternion.Euler(-12f * pull, 13f * pull, -9f * pull);
            gun.magazine.SetLocalPositionAndRotation(mag, tilt);
            Vector3 grip = mag + tilt * M(scatter ? -14 : 0, scatter ? -71 : -89, 13);
            Vector3 hand = Vector3.Lerp(gun.support + slide, grip, grasp) + M(-50, -46, 1) * approach;
            supportHand.SetLocalPositionAndRotation(hand, Quaternion.Slerp(Quaternion.identity,
                tilt * Quaternion.Euler(5, -11, -24), grasp));
        }

        void FitSleeve(Transform arm, Vector3 wrist, Vector3 elbow)
        {
            Vector3 axis = Quaternion.Inverse(transform.localRotation) * (elbow - transform.localPosition) - wrist;
            arm.SetLocalPositionAndRotation(wrist, Quaternion.LookRotation(axis, Vector3.up));
            arm.localScale = V(1, 1, axis.magnitude / .36f);
        }

        void OnDestroy()
        {
            foreach (Object asset in owned)
                if (asset != null) Destroy(asset);
            owned.Clear();
        }

        // One point-sampled palette shared by all parts. The tiny swatches also carry glass alpha.
        enum Ink
        {
            Void, Gasket, Navy, Blue, Steel, Nickel, Cream, White,
            Rust, Orange, Sun, Gold, Weave, Glove, Pad, Seam,
            Cyan, Red, Hot, Lemon, Fire, Lens, Glint
        }

        void BuildMaterials()
        {
            uint[] colors = {
                0x0A111CFF, 0x16202DFF, 0x23344AFF, 0x405872FF, 0x70879AFF, 0xA7BAC1FF, 0xDDDCCFFF, 0xFFF8E5FF,
                0xAC3C1AFF, 0xFF601CFF, 0xFF9F37FF, 0xDBA662FF, 0x243C4EFF, 0x192938FF, 0x395368FF, 0x6D8993FF,
                0x37FFF0FF, 0xFF102DFF, 0xFFF6BBFF, 0xFFBB3CFF, 0xFF5410FF, 0x189EC512, 0x9AFFFF52
            };
            var map = new Texture2D(32, 1, TextureFormat.RGBA32, false, false)
            {
                name = "Relay / enamel", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[32];
            for (int i = 0; i < colors.Length; i++)
            {
                uint c = colors[i];
                pixels[i] = new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
            }
            map.SetPixels32(pixels);
            map.Apply(false, true);
            owned.Add(map);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            Material Surface(string label, Shader shader)
            {
                var mat = new Material(shader) { name = "Relay / " + label };
                mat.SetTexture("_BaseMap", map);
                owned.Add(mat);
                return mat;
            }
            metal = Surface("ceramic alloy", lit);
            metal.SetFloat("_Smoothness", .41f);
            metal.SetFloat("_Metallic", .28f);
            metal.SetFloat("_ReceiveShadows", 0f);
            metal.EnableKeyword("_RECEIVE_SHADOWS_OFF");
            fabric = Surface("ripstop", lit);
            fabric.SetFloat("_Smoothness", .18f);
            fabric.SetFloat("_ReceiveShadows", 0f);
            fabric.EnableKeyword("_RECEIVE_SHADOWS_OFF");
            lightInk = Surface("diodes", unlit);
            lightInk.SetColor("_BaseColor", new Color(1.75f, 1.75f, 1.75f, 1f));
            glass = Surface("coating", unlit);
            glass.SetOverrideTag("RenderType", "Transparent");
            glass.SetFloat("_Surface", 1);
            glass.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            glass.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            glass.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            glass.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            glass.SetInt("_ZWrite", 0);
            glass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            glass.renderQueue = (int)RenderQueue.Transparent;
        }

        static Transform Node(Transform parent, string label)
        {
            GameObject child = new GameObject(label) { layer = GunLayer };
            child.transform.SetParent(parent, false);
            return child.transform;
        }

        Transform Bake(Part part, Transform parent, string label, bool soft = false)
        {
            Transform child = Node(parent, label);
            var mesh = new Mesh { name = label };
            owned.Add(mesh);
            mesh.SetVertices(part.vertices);
            mesh.SetUVs(0, part.uv);
            var materials = new List<Material>(3);
            for (int i = 0; i < part.indices.Length; ++i)
            {
                if (part.indices[i].Count == 0) continue;
                materials.Add(i == 0 ? (soft ? fabric : metal) : i == 1 ? lightInk : glass);
                mesh.subMeshCount = materials.Count;
                mesh.SetTriangles(part.indices[i], materials.Count - 1, false);
            }
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            child.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            return child;
        }

        // Flat faces keep the silhouette crisp. All static details are baked together per joint.
        sealed class Part
        {
            public readonly List<Vector3> vertices = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int>[] indices = { new List<int>(), new List<int>(), new List<int>() };

            void Point(Vector3 p, Ink color)
            {
                vertices.Add(p * Mm);
                uv.Add(new Vector2(((int)color + .5f) / 32f, .5f));
            }

            public void Face(Ink color, Vector3 a, Vector3 b, Vector3 c, Vector3? d = null)
            {
                int k = vertices.Count;
                var tris = indices[(int)color < (int)Ink.Cyan ? 0 : (int)color < (int)Ink.Lens ? 1 : 2];
                Point(a, color); Point(b, color); Point(c, color);
                tris.Add(k); tris.Add(k + 1); tris.Add(k + 2);
                if (d.HasValue)
                {
                    Point(d.Value, color);
                    tris.Add(k); tris.Add(k + 2); tris.Add(k + 3);
                }
            }

            public void Band(Ink color, Vector3[] a, Vector3[] b)
            {
                for (int i = 0; i < a.Length; i++)
                {
                    int j = (i + 1) % a.Length;
                    Face(color, a[i], a[j], b[j], b[i]);
                }
            }

            public void Cap(Ink color, Vector3[] ring, bool back)
            {
                for (int i = 2; i < ring.Length; ++i)
                    Face(color, ring[0], ring[back ? i : i - 1], ring[back ? i - 1 : i]);
            }

            public void Loft(Ink color, params Vector3[][] rings)
            {
                Cap(color, rings[0], true);
                for (int i = 1; i < rings.Length; ++i) Band(color, rings[i - 1], rings[i]);
                Cap(color, rings[rings.Length - 1], false);
            }

            public static Vector3[] Section(float x, float y, float z, float w, float h, float bevel)
            {
                float l = x - w * .5f, r = x + w * .5f, b = y - h * .5f, t = y + h * .5f;
                float e = Mathf.Min(bevel, Mathf.Min(w, h) * .46f);
                if (e <= 0) return new[] { V(l,b,z), V(r,b,z), V(r,t,z), V(l,t,z) };
                return new[] { V(l+e,b,z), V(r-e,b,z), V(r,b+e,z), V(r,t-e,z),
                               V(r-e,t,z), V(l+e,t,z), V(l,t-e,z), V(l,b+e,z) };
            }

            public void Box(Ink color, float x, float y, float z, float w, float h, float length,
                            float bevel = 0, float end = 0)
            {
                float l = z - length * .5f, r = z + length * .5f;
                if (end <= 0)
                {
                    Loft(color, Section(x,y,l,w,h,bevel), Section(x,y,r,w,h,bevel));
                    return;
                }
                float e = Mathf.Min(end, .44f * Mathf.Min(w, Mathf.Min(h, length)));
                Loft(color, Section(x,y,l,w-2*e,h-2*e,bevel*.72f), Section(x,y,l+e,w,h,bevel),
                            Section(x,y,r-e,w,h,bevel), Section(x,y,r,w-2*e,h-2*e,bevel*.72f));
            }

            // Side profiles use pairs of (z,y), ordered counterclockwise in that plane.
            public void Side(Ink color, float x, float width, params float[] zy)
            {
                int count = zy.Length / 2;
                var a = new Vector3[count];
                var b = new Vector3[count];
                for (int i = 0; i < count; ++i)
                {
                    a[i] = V(x + width * .5f, zy[2*i+1], zy[2*i]);
                    b[i] = V(x - width * .5f, zy[2*i+1], zy[2*i]);
                }
                Loft(color, a, b);
            }

            public void Stripe(Ink color, float x, float y, float z,
                               float depth, float h, float w, float rake)
            {
                Side(color, x, depth, z-w*.5f-rake*.5f,y-h*.5f, z+w*.5f-rake*.5f,y-h*.5f,
                                      z+w*.5f+rake*.5f,y+h*.5f, z-w*.5f+rake*.5f,y+h*.5f);
            }

            public static Vector3[] Circle(Vector3 center, Vector3 axis, float radius,
                                           int n, float oval = 1f, float phase = 0f)
            {
                Vector3 guide = Mathf.Abs(axis.y) < .92f ? Vector3.up : Vector3.forward;
                Vector3 u = Vector3.Cross(guide, axis).normalized;
                Vector3 v = Vector3.Cross(axis, u).normalized;
                var ring = new Vector3[n];
                for (int i = 0; i < n; ++i)
                {
                    float a = (i + phase) * 2f * Mathf.PI / n;
                    ring[i] = center + (u * Mathf.Cos(a) + v * (Mathf.Sin(a) * oval)) * radius;
                }
                return ring;
            }

            public void Rod(Ink color, Vector3 a, Vector3 b, float radius, int n = 10,
                            float tip = -1f, float oval = 1f)
            {
                Vector3 axis = (b - a).normalized;
                Loft(color, Circle(a,axis,radius,n,oval,.5f), Circle(b,axis,tip > 0 ? tip : radius,n,oval,.5f));
            }

            public void Barrel(Ink color, float y, float start, float end, float radius, int sides = 12)
                => Rod(color, V(0,y,start), V(0,y,end), radius, sides);

            public void Fastener(float x, float y, float z, float r)
            {
                float s = Mathf.Sign(x);
                Rod(Ink.Gasket, V(x-s,y,z), V(x+s*.7f,y,z), r, 10);
                Rod(Ink.Steel, V(x+s*.68f,y,z), V(x+s*1.15f,y,z), r*.73f, 6);
                Rod(Ink.Void, V(x+s*1.12f,y,z), V(x+s*1.4f,y,z), r*.34f, 6);
            }

            // Inlaid segmented type, no font dependency. On the left flank, the eye looks along +X and right is -Z.
            public void Number(int value, Vector3 center, float h, Ink color, bool flank)
            {
                const int mask0 = 63, mask1 = 6, mask2 = 91, mask9 = 111;
                for (int index = 0; index < 2; index++)
                {
                    int digit = index == 0 ? value / 10 : value % 10;
                    int bits = digit == 0 ? mask0 : digit == 1 ? mask1 : digit == 2 ? mask2 : mask9;
                    for (int k = 0; k < 7; ++k)
                    {
                        if ((bits & (1 << k)) == 0) continue;
                        bool flat = k == 0 || k == 3 || k == 6;
                        float u = (index - .5f) * .78f + (flat ? 0f : k < 3 ? .25f : -.25f);
                        float v = k == 6 ? 0f : k == 0 ? .44f : k == 3 ? -.44f : k == 1 || k == 5 ? .22f : -.22f;
                        float w = (flat ? .42f : .13f) * h, height = (flat ? .12f : .396f) * h;
                        Vector3 p = center + V(flank ? 0 : u*h, v*h, flank ? -u*h : 0);
                        Box(color,p.x,p.y,p.z,flank ? .62f : w,height,flank ? w : .62f);
                    }
                }
            }
        }

        Rig BuildGun(bool scatter)
        {
            var gun = new Rig { root = Node(transform, scatter ? "Aster 12" : "Kite 09") };
            gun.magSocket = M(0, -105, scatter ? 105 : 99);
            gun.support = M(0, scatter ? -98 : -86, scatter ? 267 : 261);
            Part frame = new Part();
            Receiver(frame, scatter);
            Optic(frame, scatter);
            if (scatter) Scattergun(frame, gun);
            else Carbine(frame);
            Bake(frame, gun.root, "Upper / reflex");

            var carrier = new Part();
            carrier.Box(Ink.Steel, -32, -74, 26, 9, 12, 120, 2, 1);
            carrier.Box(Ink.Gasket, -38, -74, 4, 11, 14, 25, 2, 2);
            carrier.Box(Ink.Navy, -46, -74, 4, 10, 17, 29, 3, 2);
            for (int i = 0; i < 4; i++)
                carrier.Box(i == 0 ? Ink.Orange : Ink.Blue, -51, -74, i * 5 - 4, 2, 12, 2);
            gun.bolt = Bake(carrier, gun.root, "Reciprocating latch");
            gun.magazine = Magazine(gun.root, scatter);
            gun.muzzle = Node(gun.root, "Port");
            gun.muzzle.localPosition = M(0, -76, scatter ? 444 : 524);
            gun.flash = Flash(gun.muzzle, scatter);
            gun.dot = Reticle(gun.root, scatter);
            return gun;
        }

        static void Receiver(Part p, bool scatter)
        {
            Ink trim = scatter ? Ink.Orange : Ink.Cream;
            int id = scatter ? 12 : 9;
            // Recessed spine and stepped end cap, visible below the window in ADS.
            p.Box(Ink.Gasket, 0,-79,-4, 64,73,295,10,5);
            p.Box(Ink.Navy, 0,-78,-7, 69,65,263,11,4);
            p.Box(Ink.Blue, 0,-75,-139, 67,58,23,10,3);
            p.Box(Ink.Void, 0,-75,-151, 56,49,6,9,1);
            p.Box(Ink.Navy, 0,-74,-155, 51,44,6,8,1.6f);
            p.Box(Ink.Steel, 0,-56,-158.3f, 28,1.3f,1);
            p.Number(id, V(0,-66,-158.18f), 10, Ink.Cream, false);
            for (int i = -1; i <= 1; ++i)
                p.Box(i == -1 ? Ink.Orange : Ink.Steel, i*6,-76,-158.3f, 4,1.7f,1);

            // Stock attachment, grip, trigger guard and safety.
            p.Box(Ink.Gasket, 0,-98,-168, 50,39,39,8,2);
            p.Box(Ink.Navy, 0,-103,-196, 53,40,30,9,2);
            p.Box(trim, 0,-95,-180, 54,22,9,5,1);
            p.Box(Ink.Gasket,0,-103,-211, 43,30,4,7,1);
            p.Box(Ink.Blue,0,-103,-213, 36,24,3,5,1);
            p.Box(Ink.Void,0,-103,-215, 30,12,2,3);
            p.Box(trim,0,-103,-216, 17,2,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Fastener(s*26.5f,-103,-196,5);
                p.Rod(Ink.Gasket,V(18*s,-67,-158),V(18*s,-67,-158.8f),3.7f,10);
                p.Rod(Ink.Steel,V(18*s,-67,-158.7f),V(18*s,-67,-159.1f),2.3f,6);
                p.Box(Ink.Void,18*s,-67,-159.3f,2.6f,.6f,.55f);
            }
            p.Side(Ink.Gasket,0,35, -99,-210, -93,-217, -61,-217, -53,-210, -25,-104, -70,-104);
            p.Side(Ink.Navy,0,37, -92,-198, -86,-204, -65,-204, -59,-199, -38,-129, -73,-129);
            p.Box(Ink.Blue,0,-213,-76, 42,13,51,4,3);
            p.Box(Ink.Gasket,0,-220,-76, 36,5,43,2,1);
            p.Stripe(Ink.Orange,-21,-213,-69,1.5f,3,17,1);
            for (int i = 0; i < 4; ++i)
                p.Stripe(Ink.Weave,-19,-196+13*i,-75+3*i,2,4,23,2);
            p.Box(Ink.Navy, 0,-113,0, 55,19,172,4,3);
            p.Box(Ink.Blue, 0,-126,41, 24,46,8,2);
            p.Box(Ink.Blue, 0,-149,0, 24,6,86,2);
            p.Rod(Ink.Orange,V(0,-120,4),V(0,-139,-6),4,8,2.5f);

            // Ceramic skins, narrow undercuts and the factory stripe wrap over both shoulders.
            p.Box(Ink.Void,0,-54,0, 63,20,270,5,3);
            p.Box(trim,0,-54,-72, 70,24,111,6,3);
            p.Box(trim,0,-54,72, 70,24,144,6,3);
            p.Box(Ink.Blue,0,-54,-8, 70,24,15,5,2);
            p.Box(Ink.Orange,0,-54,-23, 71,25,5,6,1);
            p.Box(Ink.Gasket,0,-44,22, 34,8,298,2);
            for (int i = 0; i < 20; ++i)
            {
                float z = -120 + i * 14;
                if (z < -40 || z > 53) p.Box(Ink.Blue,0,-39,z, 37,7,9,1.4f,1);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Void,s*34,-74,5, 4,16,160,3,1);
                p.Box(Ink.Gasket,s*34,-96,-45, 5,23,183,4,2);
                p.Side(trim,s*35,5, -122,-103, -69,-103, -56,-92, -64,-84, -122,-84);
                p.Side(Ink.Blue,s*35,5, -51,-104, 39,-104, 49,-86, -51,-86);
                p.Box(Ink.Navy,s*35,-94,1, 6,13,57,2);
                p.Box(Ink.Cyan,s*38,-94,-2, 1,2.1f,43);
                p.Fastener(s*37.5f,-94,-111,4.6f);
                p.Fastener(s*37.5f,-94,34,4.6f);
                p.Fastener(s*35,-54,-115,3.8f);
                p.Fastener(s*35,-54,126,3.8f);
                for (int k = 0; k < 3; k++)
                    p.Stripe(k == 2 ? Ink.Navy : scatter ? Ink.White : Ink.Orange, s*35,-54,-47-k*9,1,12,5,7);
                p.Box(Ink.Gasket,s*35,-54,61, 1,5,112);
                p.Box(Ink.Cyan,s*35.6f,-54,46, 1,1.7f,72);
            }
            p.Number(id,V(-35.27f,-54,-85),11,Ink.Gasket,true);
            p.Box(Ink.Navy,0,-111,99, 70,37,97,8,3);
            p.Box(Ink.Gasket,0,-129,99, 76,10,103,3,2);
            p.Box(trim,0,-118,99, 74,10,100,3,1);
            p.Fastener(-35,-101,125,5);
        }

        // The two window profiles share a stepped, hollow bezel. Nothing spans the sight line.
        static Vector3[] Window(bool scatter, float margin, float z)
        {
            if (!scatter) return Part.Section(0,1,z,56+2*margin,45+2*margin,7+margin*.52f);
            float r = 30f + margin, bottom = -22f - margin;
            var ring = new Vector3[13];
            ring[0] = V(-r+6,bottom,z);
            ring[1] = V(r-6,bottom,z);
            ring[2] = V(r,bottom+6,z);
            for (int i = 0; i <= 8; ++i)
            {
                float a = Mathf.PI * i / 8;
                ring[i+3] = V(r*Mathf.Cos(a), 2 + (25 + margin)*Mathf.Sin(a), z);
            }
            ring[12] = V(-r,bottom+6,z);
            return ring;
        }

        static void Optic(Part p, bool scatter)
        {
            Ink shell = scatter ? Ink.Navy : Ink.Cream;
            Ink mark = scatter ? Ink.Cream : Ink.Orange;
            p.Box(Ink.Gasket,0,-34,4, 60,16,82,4,3);
            p.Box(Ink.Blue,0,-31,1, 65,14,63,4,2);
            p.Box(Ink.Navy,0,-28,0, 71,11.4f,42,4,2);
            p.Box(Ink.Void,0,-32,-38, 50,10,5,2,1);
            for (int i = -2; i <= 2; ++i)
                p.Box(i == 2 ? Ink.Orange : Ink.Cyan,5*i,-32,-40.7f, 3.1f,1.6f,1);
            p.Box(Ink.Steel,0,-28,-26, 30,1,6);
            p.Box(Ink.Gasket,0,-22.5f,-19, 19,3,9,1);
            p.Box(Ink.Red,0,-21.1f,-18,4,1,3);

            Vector3[] rim = Window(scatter,0,-8);
            void Step(Ink color, float margin, float z)
            {
                Vector3[] next = Window(scatter,margin,z);
                p.Band(color,rim,next);
                rim = next;
            }
            Step(Ink.Blue,1,-10.2f);
            Step(Ink.Void,2.5f,-10.2f);
            Step(Ink.Steel,3,-10.8f);
            Step(Ink.Navy,5.9f,-10.8f);
            Step(shell,7.9f,-8);
            Step(shell,7.9f,-1);
            Step(Ink.Gasket,7.5f,0);
            Step(mark,7.5f,3);
            Step(Ink.Gasket,7.5f,4);
            Step(Ink.Blue,7,11);
            Step(Ink.Navy,6,13);
            Step(Ink.Gasket,1.5f,13);
            Step(Ink.Blue,0,10);
            Step(Ink.Gasket,0,-8);
            // Coating and slanted glints are confined to the periphery so the centre stays clear.
            p.Band(Ink.Lens,Window(scatter,-3.3f,5),Window(scatter,0,5));
            float x = scatter ? 29.9f : 27.9f;
            p.Face(Ink.Glint,V(-x,7,4),V(-x,12,4),V(-x+8,20,4),V(-x+13,20,4));
            p.Face(Ink.Glint,V(x,-10,4),V(x,-14,4),V(x-7,-20,4),V(x-10,-20,4));
            for (int s = -1; s <= 1; s += 2)
            {
                float edge = s * (scatter ? 34 : 32);
                p.Box(Ink.Gasket,edge,-16,1, 11,24,26,4,2);
                p.Box(shell,edge,-17,-2, 12,17,22,3,1);
                p.Rod(Ink.Navy,V(edge,-17,-12.8f),V(edge,-17,-13.7f),4.1f,10);
                p.Rod(Ink.Steel,V(edge,-17,-13.6f),V(edge,-17,-14.1f),2.6f,6);
                p.Box(Ink.Void,edge,-17,-14.24f,3,.8f,.45f);
                p.Box(Ink.Cyan,edge,0,-10.95f, 2,1.5f,.7f);
                p.Box(Ink.Gasket,s*32,-32,7, 8,12,48,2,1);
                for (int k = 0; k < 3; ++k) p.Stripe(Ink.Steel,s*36,-32,14-k*6,1,6,2,2);
            }
            p.Box(Ink.Orange,0,scatter ? 31.4f : 28,-10.9f, 8,1.7f,.65f);
            // Knurled windage drum with a copper index line.
            p.Rod(Ink.Navy,V(-33,-19,0),V(-44,-19,0),13,14);
            p.Rod(Ink.Orange,V(-43,-19,0),V(-46,-19,0),12,14);
            p.Rod(Ink.Gasket,V(-46,-19,0),V(-54,-19,0),12,16);
            for (int k = 0; k < 14; ++k)
            {
                float a = k * Mathf.PI / 7, y = -19 + 11.6f * Mathf.Cos(a), z = 11.6f * Mathf.Sin(a);
                p.Rod(Ink.Blue,V(-46.4f,y,z),V(-53,y,z),1.2f,5);
            }
            p.Fastener(-54,-19,0,8f);
        }

        Transform Reticle(Transform root, bool scatter)
        {
            var p = new Part();
            p.Cap(Ink.Red, Part.Circle(Vector3.zero, Vector3.forward, .91f, 18), true);
            if (scatter)
            {
                for (int i = 0; i < 4; i++)
                {
                    Vector3 Tick(float angle, float radius)
                        => V(Mathf.Cos(angle)*radius, Mathf.Sin(angle)*radius, 0);
                    float a = (i * .5f + .15f) * Mathf.PI;
                    for (int k = 0; k < 5; k++, a += .125f)
                        p.Face(Ink.Red, Tick(a,4.8f), Tick(a+.125f,4.8f), Tick(a+.125f,5.18f), Tick(a,5.18f));
                }
            }
            Transform dot = Bake(p,root,"Collimator");
            dot.gameObject.SetActive(false);
            return dot;
        }

        static void Carbine(Part p)
        {
            // Long vented handguard with exposed dark ribs in the gaps between ceramic ribs.
            p.Barrel(Ink.Gasket,-76,134,498,15);
            p.Box(Ink.Navy,0,-75,241, 51,62,211,10,4);
            p.Box(Ink.Blue,0,-53,241, 48,20,214,5,3);
            p.Box(Ink.Gasket,0,-74,240, 54,29,206,7,3);
            p.Box(Ink.Navy,0,-101,238, 54,20,181,6,2);
            for (int i = 0; i < 12; ++i)
                p.Box(Ink.Blue,0,-40,163+15*i, 34,7,10,2,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Cream,s*26,-54,238, 9,16,192,3,2);
                p.Box(Ink.Cream,s*26,-89,235, 9,13,185,3,2);
                for (int i = 0; i < 8; ++i)
                    p.Stripe(i < 2 ? Ink.Orange : Ink.Cream,s*26.8f,-71,155+i*24,8,25,10,11);
                p.Box(Ink.Cyan,s*30.5f,-53,229, 1.2f,2.2f,110);
                p.Fastener(s*30,-54,156,4);
                p.Fastener(s*30,-54,316,4);
            }
            p.Box(Ink.Orange,0,-75,340, 66,68,20,11,3);
            p.Box(Ink.Navy,0,-75,356, 57,66,16,11,2);
            p.Box(Ink.Blue,0,-55,381, 25,14,43,4,1);
            p.Barrel(Ink.Steel,-76,358,414,19);
            p.Barrel(Ink.Orange,-76,398,405,20);
            p.Barrel(Ink.Blue,-76,415,468,14);
            for (int i = 0; i < 5; ++i) p.Barrel(Ink.Gasket,-76,419+8*i,423+8*i,16);
            p.Barrel(Ink.Steel,-76,460,469,19);
            p.Barrel(Ink.Navy,-76,469,520,22,10);
            for (int i = 0; i < 3; ++i)
            {
                p.Box(Ink.Void,0,-55,478+13*i,13,2,7);
                p.Box(Ink.Void,-21,-76,478+13*i,2,13,7);
            }
            p.Barrel(Ink.Gasket,-76,519,524,21,10);
        }

        void Scattergun(Part p, Rig gun)
        {
            p.Box(Ink.Navy,0,-80,145, 77,87,62,13,4);
            p.Box(Ink.Cream,0,-78,162, 79,84,13,12,2);
            p.Barrel(Ink.Gasket,-76,166,435,25,16);
            p.Barrel(Ink.Blue,-120,165,385,17);
            p.Barrel(Ink.Steel,-120,373,390,18);
            p.Barrel(Ink.Orange,-120,390,399,18);
            p.Barrel(Ink.Navy,-120,399,405,16);
            p.Box(Ink.Gasket,0,-50,264, 33,14,193,5,2);
            for (int i = 0; i < 11; i++)
                p.Box(Ink.Steel,0,-43,180+16*i,29,4,5,1);
            p.Box(Ink.Orange,0,-93,362, 63,90,24,13,3);
            p.Box(Ink.Gasket,0,-93,376, 58,87,10,10,2);
            p.Fastener(-31,-85,362,6);
            p.Barrel(Ink.Blue,-76,381,436,31,12);
            p.Barrel(Ink.Orange,-76,391,398,32,12);
            for (int i = 0; i < 3; i++) p.Barrel(Ink.Gasket,-76,401+i*12,408+i*12,31.5f,12);
            p.Barrel(Ink.Steel,-76,436,444,31,12);

            // Three bright reserve capsules in the receiver saddle.
            p.Box(Ink.Gasket,-43,-88,87,14,38,81,4,2);
            for (int i = 0; i < 3; ++i)
            {
                float z = 62 + 25 * i;
                p.Rod(Ink.Rust,V(-50,-112,z),V(-50,-63,z),10);
                p.Rod(Ink.Orange,V(-50,-98,z),V(-50,-66,z),10.4f);
                p.Rod(Ink.Gold,V(-50,-67,z),V(-50,-57,z),10.6f);
                p.Rod(Ink.Nickel,V(-50,-59,z),V(-50,-56,z),11.2f);
                p.Rod(Ink.Gasket,V(-50,-56,z),V(-50,-55,z),4);
                p.Rod(Ink.Gold,V(-50,-55,z),V(-50,-54.6f,z),2.5f);
            }
            p.Box(Ink.Navy,-59,-91,87, 7,15,81,3,2);
            p.Box(Ink.Orange,-63,-91,87, 2,2,61);

            Part pump = new Part();
            pump.Box(Ink.Gasket,0,-99,271, 63,71,144,10,5);
            pump.Box(Ink.Orange,0,-99,272, 66,67,126,11,3);
            pump.Box(Ink.Blue,0,-99,336, 74,74,18,13,2);
            for (int i = 0; i < 7; i++) pump.Box(Ink.Navy,0,-103,224+15*i, 73,64,8,11,2);
            for (int s = -1; s <= 1; s += 2)
                pump.Box(Ink.Cyan,s*32,-76,269, 3,2.2f,95);
            gun.foreEnd = Bake(pump,gun.root,"Action slide");
        }

        Transform Magazine(Transform parent, bool scatter)
        {
            var p = new Part();
            if (scatter)
            {
                // Transverse drum with recessed end plates and a radial count wheel.
                p.Box(Ink.Steel,0,-26,0, 54,62,65,4,2);
                p.Box(Ink.Gasket,0,4,0,43,7,61,2,1);
                p.Rod(Ink.Orange,V(0,6,-23),V(0,6,21),10,10);
                p.Rod(Ink.Gold,V(0,6,-25),V(0,6,-18),10.5f,10);
                p.Rod(Ink.Navy,V(-51,-77,4),V(51,-77,4),58,16);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 Ax(float x) => V(s*x,-77,4);
                    p.Rod(Ink.Orange,Ax(44),Ax(53),59,16);
                    p.Rod(Ink.Gasket,Ax(53),Ax(56),52,16);
                    p.Rod(Ink.Blue,Ax(56),Ax(58),43,12);
                    p.Rod(Ink.Navy,Ax(58),Ax(60),29,12);
                    p.Rod(Ink.Steel,Ax(60),Ax(63),17,8);
                    p.Rod(Ink.Gasket,Ax(63),Ax(66),10,6);
                    for (int i = 0; i < 12; ++i)
                    {
                        float a = i * Mathf.PI / 6;
                        Vector3 off = V(0, 36*Mathf.Cos(a), 36*Mathf.Sin(a));
                        p.Rod(i < 3 ? Ink.Orange : Ink.Gasket, Ax(57)+off, Ax(60)+off, 4,6);
                    }
                }
            }
            else
            {
                p.Side(Ink.Navy,0,49, -23,-151, 52,-151, 40,-9, -35,-9);
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int i = 0; i < 3; ++i)
                        p.Stripe(Ink.Blue,s*24,-86,-14+i*20,5,93,9,-8);
                    p.Stripe(Ink.Gasket,s*26,-77,6,2,57,5,-5);
                    p.Stripe(Ink.Steel,s*25,-117,10,6,5,36,0);
                    p.Stripe(Ink.Orange,s*25,-36,6,5,3,41,0);
                    for (int i = 0; i < 3; ++i)
                        p.Stripe(Ink.Gold,s*27,-62-i*11,5+i,1.4f,6,3,0);
                }
                p.Box(Ink.Orange,0,-135,13,55,15,77,3,1);
                p.Box(Ink.Gasket,0,-150,15,57,18,84,4,2);
                p.Box(Ink.Steel,0,-6,2,45,14,66,3,1);
                p.Box(Ink.Gasket,0,0,2,34,6,61,2,1);
                p.Rod(Ink.Gold,V(0,3,-23),V(0,3,16),8,10);
                p.Rod(Ink.Rust,V(0,3,16),V(0,3,28),8,10,1);
            }
            return Bake(p,parent,"Feed");
        }

        // Swept, tapered cross-sections keep the finger joints continuous as they curl.
        static void Seam(Part p, Ink color, Vector3 guide, float oval, params (Vector3 point, float r)[] path)
        {
            var rings = new Vector3[path.Length][];
            for (int i = 0; i < path.Length; ++i)
            {
                Vector3 a = path[i == 0 ? 0 : i-1].point;
                Vector3 b = path[i == path.Length-1 ? i : i+1].point;
                Vector3 axis = (b-a).normalized;
                Vector3 u = Vector3.Cross(guide,axis).normalized;
                Vector3 v = Vector3.Cross(axis,u);
                guide = v;
                rings[i] = new Vector3[8];
                for (int j = 0; j < 8; j++)
                {
                    float angle = (j + .5f) * Mathf.PI / 4f;
                    rings[i][j] = path[i].point + path[i].r *
                                  (u*Mathf.Cos(angle) + v*(Mathf.Sin(angle)*oval));
                }
            }
            p.Loft(color,rings);
        }

        Transform BuildHand(bool support)
        {
            Part p = new Part();
            if (support)
            {
                Seam(p,Ink.Glove,Vector3.up,1.52f,
                    (V(-79,-52,-68),18), (V(-65,-37,-46),21), (V(-48,-20,-17),21),
                    (V(-40,-18,18),19), (V(-37,-23,38),16), (V(-32,-27,45),10));
                Seam(p,Ink.Pad,Vector3.up,1.59f,
                    (V(-77,-33,-46),7), (V(-70,-24,-29),11), (V(-64,-19,-6),10), (V(-56,-22,9),6));
                p.Side(Ink.Weave,-75,6, -40,-32, -22,-30, -18,-17, -33,-10, -40,-16);
                for (int i = 0; i < 3; i++) p.Stripe(i == 0 ? Ink.Orange : Ink.Seam,-78,-21,-35+i*5,1.7f,9,2,3);
                for (int i = 0; i < 4; ++i)
                {
                    float z = 32 - i * 19, curl = i == 3 ? -7 : 0;
                    Seam(p,Ink.Glove,Vector3.forward,.93f,
                        (V(-45,-27,z),11), (V(-30,-39,z),11), (V(6,-41,z),10.5f),
                        (V(29,-36,z),10), (V(39,-23,z),10), (V(38,-5+curl,z),9),
                        (V(32,3+curl,z),6));
                    p.Rod(Ink.Pad,V(-41,-33,z),V(-23,-43,z),10.7f,8,9.2f);
                    p.Rod(Ink.Pad,V(40,-26,z),V(41,-13+curl,z),9.7f,8,9.1f);
                    p.Rod(Ink.Weave,V(-54,-21,z),V(-53,-33,z),10,8,8);
                }
                // Thumb rides the left shoulder of the fore-end.
                Seam(p,Ink.Glove,Vector3.up,1.12f,
                    (V(-63,-24,-42),15), (V(-55,2,-21),16), (V(-48,17,-3),14),
                    (V(-44,26,18),12.7f), (V(-38,31,41),11), (V(-35,30,50),7));
                Seam(p,Ink.Pad,Vector3.up,.8f,
                    (V(-64,7,-19),8), (V(-57,21,-5),10), (V(-52,29,11),8));
                p.Rod(Ink.Seam,V(-45,25,14),V(-44,26,16),14,8);
                p.Rod(Ink.Weave,V(-44,31,24),V(-40,34,41),9,8,8);
            }
            else
            {
                Seam(p,Ink.Glove,Vector3.up,1.55f,
                    (V(51,-168,-116),18), (V(43,-163,-86),24), (V(32,-166,-57),26),
                    (V(28,-167,-32),21), (V(22,-162,-22),17));
                for (int i = 0; i < 3; ++i)
                {
                    float y = -158-i*19, z = -28-i*6;
                    Seam(p,Ink.Glove,Vector3.up,.94f,
                        (V(32,y,z-18),10.5f), (V(21,y,z+1),11), (V(2,y,z+3),10.5f),
                        (V(-18,y,z),10), (V(-26,y,z-14),10), (V(-23,y,z-31),7));
                    p.Rod(Ink.Pad,V(-22,y,z-1),V(-28,y,z-12),10,8,9);
                    p.Rod(Ink.Weave,V(-27,y,z-12),V(-26,y,z-29),9,8,8);
                    p.Rod(Ink.Seam,V(-27,y,z-14),V(-27,y,z-16),9.3f,8);
                }
                Seam(p,Ink.Pad,Vector3.up,1f,
                    (V(32,-151,-44),11), (V(29,-134,-19),10.5f), (V(18,-132,5),9),
                    (V(4,-134,12),9), (V(-7,-137,7),6));
                Seam(p,Ink.Glove,Vector3.up,1.17f,
                    (V(29,-152,-94),17), (V(2,-141,-92),16), (V(-21,-137,-84),14),
                    (V(-28,-129,-61),13), (V(-29,-128,-39),9));
                p.Rod(Ink.Pad,V(-31,-132,-75),V(-34,-127,-51),10,8,9);
            }
            return Bake(p,transform,support ? "Left / cradle" : "Right / trigger",true);
        }

        Transform BuildSleeve(bool left)
        {
            var p = new Part();
            Vector3[] Fold(float x, float y, float z, float r, float twist)
                => Part.Circle(V(x,y,z),Vector3.forward,r,10,.88f,twist);
            p.Loft(Ink.Weave, Fold(0,0,14,36,.2f),Fold(0,0,37,43,.35f),Fold(2,-1,64,48,.04f),
                            Fold(-1,0,75,44,.15f),Fold(0,0,93,51,.32f),Fold(3,1,137,53,.15f),
                            Fold(0,-2,177,50,.32f),Fold(0,0,203,56,.02f),Fold(0,0,360,64,.2f));
            p.Rod(Ink.Glove,V(0,0,-18),V(0,0,23),32,12,38,.89f);
            p.Rod(Ink.Pad,V(0,0,-6),V(0,0,17),38,12,40,.89f);
            p.Rod(Ink.Gasket,V(0,0,13),V(0,0,27),42,12,44,.89f);
            p.Rod(Ink.Orange,V(0,0,27),V(0,0,40),45,12,48,.89f);
            p.Rod(Ink.Cream,V(0,0,42),V(0,0,46),49,12,50,.89f);
            p.Rod(Ink.Pad,V(0,0,77),V(0,0,83),48,10,49,.89f);
            // Tailored trim and raised stitching following the top of the cuff.
            p.Box(Ink.Pad,0,42,122, 28,11,70,4,4);
            p.Box(Ink.Glove,0,47,122, 20,4,60,1,1);
            for (int i = 0; i < 4; ++i)
                p.Box(i == 0 ? Ink.Sun : Ink.Seam,0,49,104+7*i, 11,1.3f,2);
            p.Box(Ink.Gasket,0,35,13, 45,13,42,5,3);
            p.Box(Ink.Blue,0,41,14, 36,8,35,3,2);
            p.Box(Ink.Void,0,45,13, 26,3,23,1,1);
            for (int s = -1; s <= 1; s += 2)
                p.Rod(Ink.Nickel,V(s*16,43,26),V(s*16,45.6f,26),1.3f,6);
            for (int i = 0; i < 3; ++i)
                p.Box(i == 2 ? Ink.Orange : Ink.Cream,-7+i*7,47,13,4,2,12);
            return Bake(p,transform,left ? "Left / pressure cuff" : "Right / pressure cuff",true);
        }

        Transform Flash(Transform muzzle, bool scatter)
        {
            var p = new Part();
            float r = scatter ? 43f : 31f;
            p.Rod(Ink.Hot,V(0,0,-2),V(0,0,29),r*.44f,9,r);
            p.Rod(Ink.Lemon,V(0,0,28),V(0,0,scatter ? 180 : 145),r,9,1.2f);
            for (int i = 0; i < 9; ++i)
            {
                float a = i*2f*Mathf.PI/9;
                Vector3 dir = V(Mathf.Cos(a),Mathf.Sin(a),0);
                float length = r * (1.73f + (i*7 % 5)*.36f);
                Vector3 basePoint = dir*(r*.43f) + V(0,0,12);
                Vector3 shoulder = dir*(r*1.15f) + V(0,0,22);
                Vector3 tip = dir*length + V(0,0,46 + i*6);
                p.Rod(Ink.Hot,basePoint,shoulder,r*.44f,5,r*.31f);
                p.Rod((i&1) == 0 ? Ink.Lemon : Ink.Fire,shoulder,tip,r*.31f,5,.6f);
                if (i % 3 == 0)
                    p.Rod(Ink.Lemon,tip+dir*11,tip+dir*26+V(0,0,28),2.5f,4,.4f);
            }
            Transform result = Bake(p,muzzle,"Corona");
            result.gameObject.SetActive(false);
            return result;
        }
    }
}
