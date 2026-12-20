using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    /// <summary>Runtime backdrop for Relay 09. All distances are in world metres.</summary>
    public static class Skyline
    {
        static readonly Vector3 Sun = new Vector3(-0.62f, 0.68f, -0.39f).normalized;
        static readonly Vector3 Wind = new Vector3(0.5f, 0, -0.8660254f);
        static readonly Vector3 Up = Vector3.up;
        const string RootName = "Relay 09 | Cloud shelf";

        public static void Build(Transform parent, Camera cam)
        {
            if (cam)
            {
                cam.farClipPlane = Mathf.Max(520, cam.farClipPlane);
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.backgroundColor = new Color(0.76f, 0.85f, 0.88f);
            }

            var existing = parent ? parent.Find(RootName) : null;
            if (existing && existing.GetComponent<SkylineAssets>()) return;

            var root = new GameObject(RootName);
            root.transform.SetParent(parent, true);
            var assets = root.AddComponent<SkylineAssets>();
            var shader = RuntimeAssetCache.Optional<Shader>("SkyDome", "skyline");
            if (!shader) shader = Shader.Find("Skybreak/SkyDome");
            if (shader && shader.isSupported)
            {
                assets.sky = new Material(shader) { name = "Relay | Clear afternoon" };
                assets.sky.SetVector("_SunDir", Sun);
                RenderSettings.skybox = assets.sky;
            }
            ConfigureDaylight(root.transform);
            if (!shader)
            {
                Debug.LogError("[ASSETS][MISSING] Resources/SkyDome.shader or supported Skybreak/SkyDome shader " +
                    "is required by skyline.");
                return;
            }
            if (!assets.sky)
            {
                // 无头渲染（NullGfxDevice）下 shader.isSupported 为 false，并非 Resources 缺失。
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    Debug.LogWarning($"Relay 09 shader Skybreak/SkyDome is unsupported on {SystemInfo.graphicsDeviceType}; skipping cloud shelf and canyon.");
                return;
            }

            assets.paint = SceneryMaterial(shader, "Relay | Distant scenery", "RELAY_SCENERY");
            assets.motion = SceneryMaterial(shader, "Relay | Air traffic", "RELAY_MOTION");
            new Landscape(assets).Generate();
        }

        // Keep the sky, baked distant silhouettes and the directional shadow in agreement.
        // Switch materials in place so previewing the five maps does not rebuild the canyon.
        public static void SetDaylight(Transform parent, int index)
        {
            var rig = parent.Find(RootName);
            if (!rig || !rig.TryGetComponent<SkylineAssets>(out var assets) || !assets.sky) return;
            Vector3 sun = Sun;
            int horizon, mid, high, rock, sky, fill, ground, sunTint;
            float kelvin, power, fogStart, fogEnd, shadowStrength, reflection;
            switch (index)
            {
                case 1: // Last casting shift. Copper sky above long violet shadows.
                    sun = V(-.68f,.46f,-.61f).normalized;
                    horizon=0xffc493; mid=0xd38571; high=0x634d77; rock=0x945548;
                    sky=0xc7b8bf; fill=0x96868c; ground=0xba724b; sunTint=0xffd09c;
                    kelvin=4050; power=1.19f; fogStart=42; fogEnd=248; shadowStrength=.86f; reflection=.39f;
                    break;
                case 2: // Salt haze. Rim light across the loading stacks.
                    sun = V(.34f,.76f,-.56f).normalized;
                    horizon=0xc2ece6; mid=0x419fbe; high=0x214780; rock=0x486577;
                    sky=0xaccfea; fill=0x92abb6; ground=0x6e888f; sunTint=0xfff2d0;
                    kelvin=6150; power=1.08f; fogStart=30; fogEnd=214; shadowStrength=.78f; reflection=.55f;
                    break;
                case 3: // Early light on the greenhouse and a cool green canopy.
                    sun = V(-.26f,.61f,.75f).normalized;
                    horizon=0xffe5bc; mid=0x8ecad6; high=0x4d80b6; rock=0x639787;
                    sky=0xc2d4d6; fill=0x95ada4; ground=0x929165; sunTint=0xffe8bd;
                    kelvin=4950; power=1.14f; fogStart=56; fogEnd=278; shadowStrength=.88f; reflection=.44f;
                    break;
                case 4: // Cool skylights balance the honey-coloured lock indicators.
                    horizon=0x9dacc8; mid=0x64789d; high=0x364972; rock=0x576789;
                    sky=0xacbede; fill=0x909cba; ground=0x786975; sunTint=0xffe5c0;
                    kelvin=7000; power=1.07f; fogStart=44; fogEnd=238; shadowStrength=.82f; reflection=.41f;
                    break;
                default:
                    horizon=0xc2dcec; mid=0x4d9dd5; high=0x234d92; rock=0xb8745b;
                    sky=0xb1cde5; fill=0x91a7bd; ground=0x8f7e70; sunTint=0xffe8bf;
                    kelvin=5450; power=1.08f; fogStart=72; fogEnd=326; shadowStrength=.94f; reflection=.49f;
                    break;
            }
            void SetSky(Material m)
            {
                if (!m) return;
                m.SetVector("_SunDir",sun);
                m.SetColor("_Horizon", Paint((uint)horizon));
                m.SetColor("_MidSky", Paint((uint)mid));
                m.SetColor("_Zenith", Paint((uint)high));
                m.SetColor("_Escarpment", Paint((uint)rock));
                m.SetColor("_SunTint", Paint((uint)sunTint));
            }
            SetSky(assets.sky);
            SetSky(assets.paint);
            SetSky(assets.motion);
            RenderSettings.ambientSkyColor=Paint((uint)sky);
            RenderSettings.ambientEquatorColor=Paint((uint)fill);
            RenderSettings.ambientGroundColor=Paint((uint)ground);
            RenderSettings.fogColor=Paint((uint)horizon);
            RenderSettings.fogStartDistance=fogStart;
            RenderSettings.fogEndDistance=fogEnd;
            RenderSettings.reflectionIntensity=reflection;
            var key = RenderSettings.sun;
            if (key)
            {
                key.transform.rotation=Quaternion.LookRotation(-sun, Up);
                key.colorTemperature=kelvin;
                key.intensity=power;
                key.shadowStrength=shadowStrength;
            }
            DynamicGI.UpdateEnvironment();
        }

        static Material SceneryMaterial(Shader shader, string name, string keyword)
        {
            var mat = new Material(shader) { name = name, renderQueue = (int)RenderQueue.Geometry + 400 };
            mat.EnableKeyword(keyword);
            mat.SetVector("_SunDir", Sun);
            mat.SetVector("_WindDir", Wind);
            mat.SetFloat("_WriteDepth", 1);
            mat.SetFloat("_Faces", (float)CullMode.Back);
            mat.SetOverrideTag("RenderType", "Opaque");
            return mat;
        }

        static void ConfigureDaylight(Transform root)
        {
            // Lift shaded walls without bleaching the upward-facing deck.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.69f, 0.79f, 0.89f);
            RenderSettings.ambientEquatorColor = new Color(0.59f, 0.67f, 0.735f);
            RenderSettings.ambientGroundColor = new Color(0.565f, 0.505f, 0.46f);
            RenderSettings.ambientIntensity = 1;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.49f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.735f, 0.825f, 0.87f);
            RenderSettings.fogStartDistance = 55;
            RenderSettings.fogEndDistance = 315;

            Light key = RenderSettings.sun;
            if (!key || key.type != LightType.Directional || !key.isActiveAndEnabled)
            {
                key = null;
                foreach (var light in Object.FindObjectsByType<Light>())
                {
                    if (light.type == LightType.Directional && light.isActiveAndEnabled &&
                        light.gameObject.scene == root.gameObject.scene)
                    {
                        key = light;
                        break;
                    }
                }
            }
            if (!key)
            {
                key = new GameObject("Relay | Afternoon sun").AddComponent<Light>();
                key.transform.SetParent(root, false);
                // The host controls all shadow tuning. Only enable a newly created sun.
                key.shadows = LightShadows.Soft;
            }
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.LookRotation(-Sun, Up);
            key.color = Color.white;
            key.useColorTemperature = true;
            key.colorTemperature = 5850;
            key.intensity = 0.99f;
            // Keep broad stylized walls readable without shadow acne on the deck.
            // Per-map shadowStrength is configured by SetDaylight().
            key.shadowBias = .045f;
            key.shadowNormalBias = .32f;
            key.shadowNearPlane = .1f;
            RenderSettings.sun = key;
        }

        static Color32 Paint(uint rgb, byte kind = 255)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, kind);
        }

        static readonly Color32
            Iron = Paint(0x3c5163), Shadow = Paint(0x293f51), Alloy = Paint(0x667d8b),
            White = Paint(0xe5e4d9), Orange = Paint(0xcd7852), Panel = Paint(0x385777),
            Glass = Paint(0x3b7688), Mint = Paint(0x80cccf, 80), Beacon = Paint(0xe29369, 80),
            CloudBase = Paint(0x000000, 0), CloudSide = Paint(0x590000, 0),
            CloudRim = Paint(0xd90000, 0), CloudTop = Paint(0xff0000, 0);

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Vector3 Bearing(float degrees, float radius, float height = 0)
        {
            float a = degrees * Mathf.Deg2Rad;
            return V(radius * Mathf.Sin(a), height, radius * Mathf.Cos(a));
        }

        // Only animated batches allocate a pivot/rate channel. Static meshes share one material.
        sealed class Batch
        {
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Color32> colors = new List<Color32>();
            readonly List<Vector4> motion;
            readonly List<int> indices = new List<int>();
            public Vector4 movement;

            public Batch(bool animated = false)
            {
                if (animated) motion = new List<Vector4>();
            }

            void Point(Vector3 position, Vector3 normal, Color32 color)
            {
                points.Add(position);
                normals.Add(normal);
                colors.Add(color);
                motion?.Add(movement);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 color)
                => Quad(a, b, c, d, color, color);

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 lower, Color32 upper)
                => Quad(a, b, c, d, lower, upper, upper, lower);

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                             Color32 ca, Color32 cb, Color32 cc, Color32 cd)
            {
                int first = points.Count;
                Vector3 normal = Vector3.Cross(c - a, d - b).normalized;
                Point(a, normal, ca); Point(b, normal, cb);
                Point(c, normal, cc); Point(d, normal, cd);
                indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
            }

            // Rings run from +X towards +Z around a vertical extrusion.
            public void Join(Vector3[] lower, Vector3[] upper, Color32 color)
                => Join(lower, upper, color, color);

            public void Join(Vector3[] lower, Vector3[] upper, Color32 low, Color32 high)
            {
                int last = lower.Length - 1;
                for (int i = 0; i < lower.Length; last = i++)
                    Quad(lower[last], upper[last], upper[i], lower[i], low, high);
            }

            public void Cap(Vector3[] ring, Vector3 center, Color32 color, bool bottom = false)
            {
                int last = ring.Length - 1;
                for (int i = 0; i < ring.Length; last = i++)
                {
                    Vector3 a = ring[bottom ? last : i], b = ring[bottom ? i : last];
                    Vector3 n = Vector3.Cross(a - center, b - center).normalized;
                    int first = points.Count;
                    Point(center, n, color); Point(a, n, color); Point(b, n, color);
                    indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                }
            }

            // Rectangular spar. Supply its two half-widths so any face may be tilted.
            public void Spar(Vector3 a, Vector3 b, Vector3 u, Vector3 v, Color32 color, float taper = 1)
            {
                if (Vector3.Dot(Vector3.Cross(u, v), b - a) > 0) v = -v;
                Vector3 x = u + v, z = u - v, tx = x * taper, tz = z * taper;
                Quad(a - x, b - tx, b + tz, a + z, color);
                Quad(a + z, b + tz, b + tx, a + x, color);
                Quad(a + x, b + tx, b - tz, a - z, color);
                Quad(a - z, b - tz, b - tx, a - x, color);
                Quad(a - x, a + z, a + x, a - z, color);
                Quad(b - tx, b - tz, b + tx, b + tz, color);
            }

            public void Box(Vector3 c, float x, float y, float z, Color32 color)
            {
                Vector3 h = Up * (y * 0.5f);
                Spar(c - h, c + h, V(x * 0.5f, 0, 0), V(0, 0, z * 0.5f), color);
            }

            public void Beam(Vector3 a, Vector3 b, float width, Color32 color, float taper = 1)
            {
                Vector3 axis = (b - a).normalized;
                Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.96f ? Vector3.forward : Up).normalized;
                Spar(a, b, u * (width * 0.5f), Vector3.Cross(u, axis) * (width * 0.5f), color, taper);
            }

            public void Cylinder(Vector3 a, Vector3 b, float r0, float r1, Color32 color, int sides = 8)
            {
                Vector3 axis = (b - a).normalized;
                Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.96f ? Vector3.forward : Up).normalized;
                Vector3 v = Vector3.Cross(u, axis);
                var start = new Vector3[sides];
                var end = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float t = i * (2 * Mathf.PI / sides);
                    Vector3 d = u * Mathf.Cos(t) + v * Mathf.Sin(t);
                    start[i] = a + d * r0;
                    end[i] = b + d * r1;
                }
                Join(start, end, color);
                Cap(start, a, color, true);
                Cap(end, b, color);
            }

            // A billow shares its perimeter vertices. The broad top and cool underside
            // interpolate continuously while the nine-sided outline stays faceted.
            public void Billow(Vector3 center, float height, Vector3[] brim, Vector3[] side, Vector3[] rim)
            {
                int bottom = points.Count;
                Point(center - Up * (height * 0.21f), -Up, CloudBase);
                Point(center + Up * height, Up, CloudTop);
                int start = points.Count;
                for (int i = 0; i < brim.Length; i++)
                {
                    Vector3 radial = brim[i] - center;
                    radial.y = 0;
                    radial = radial.normalized;
                    Point(brim[i], (radial - Up).normalized, CloudBase);
                    Point(side[i], radial, CloudSide);
                    Point(rim[i], (radial + Up).normalized, CloudRim);
                }
                void Triangle(int a, int b, int c)
                {
                    indices.Add(a); indices.Add(b); indices.Add(c);
                }
                int last = start + (brim.Length - 1) * 3;
                for (int next = start; next < points.Count; next += 3)
                {
                    Triangle(bottom, last, next);
                    for (int k = 0; k < 2; k++)
                    {
                        Triangle(last + k, last + k + 1, next + k + 1);
                        Triangle(last + k, next + k + 1, next + k);
                    }
                    Triangle(bottom + 1, next + 2, last + 2);
                    last = next;
                }
            }

            public void Finish(SkylineAssets owner, string name)
            {
                var mesh = new Mesh { name = name };
                if (points.Count >= 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(points);
                mesh.SetNormals(normals);
                mesh.SetColors(colors);
                if (motion != null) mesh.SetUVs(0, motion);
                mesh.SetTriangles(indices, 0);
                if (motion != null) mesh.bounds = new Bounds(V(0, 36, 0), V(400, 150, 400));
                mesh.UploadMeshData(true);
                owner.meshes.Add(mesh);
                var go = new GameObject(name);
                go.transform.SetParent(owner.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = motion == null ? owner.paint : owner.motion;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            }
        }

        sealed class Landscape
        {
            readonly SkylineAssets owner;
            readonly System.Random rng = new System.Random(91573);
            readonly Batch moving = new Batch(true);
            Batch land;

            public Landscape(SkylineAssets assets) { owner = assets; }
            float Range(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());

            public void Generate()
            {
                // Sector boundaries are only for frustum culling. Leave windows to the cloud sea.
                for (int sector = 0; sector < 4; sector++)
                {
                    land = new Batch();
                    float start = sector * 90 - 45;
                    for (int i = 0; i < 7; i++)
                    {
                        float angle = start + i * 13 + Range(-3, 3);
                        float height = Range(23, 82) * (i % 3 == 0 ? 0.5f : 1);
                        Mesa(Bearing(angle, Range(236, 312), height), Range(23, 51), Range(20, 45), false);
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        float angle = start + 3 + i * 24 + Range(-7, 7);
                        float rise = Range(10, 50);
                        // Keep a clear shaft of blue between the two suspension anchors.
                        if (angle > 6 && angle < 33) rise *= 0.07f;
                        Vector3 center = Bearing(angle, Range(150, 205), rise);
                        Mesa(center, Range(12, 27), Range(14, 29), true);
                        Mesa(center + Bearing(angle + 90, 22, -rise * 0.39f), 9, 13, false);
                    }
                    for (int i = 0; i < 5; i++)
                    {
                        float a = start + i * 18 + Range(-6, 6);
                        Bank(Bearing(a, Range(74, 108), Range(-33, -27)), a, Range(12, 20), false);
                    }
                    for (int i = 0; i < 3; i++)
                    {
                        float a = start + 7 + i * 31 + Range(-9, 9);
                        Bank(Bearing(a, Range(294, 344), Range(51, 93)), a, Range(26, 46), true);
                    }
                    // Leave the western sky around the sun open.
                    switch (sector)
                    {
                        case 0:
                            Cirrus(-35, 39, 179, 14, -12);
                            Cirrus(31, 35, 170, 23, 11);
                            Cirrus(35, 22, 195, 7, 8);
                            break;
                        case 1:
                            Cirrus(87, 48, 215, 28, 19);
                            Cirrus(105, 19, 185, 9, 5);
                            break;
                        case 2:
                            Cirrus(158, 37, 175, 18, -13);
                            Cirrus(179, 45, 233, 20, -12);
                            break;
                        case 3:
                            Cirrus(-72, 27, 204, 19, -16);
                            break;
                    }
                    land.Finish(owner, "Relay | Rim " + (sector + 1));
                }

                land = new Batch();
                // Deliberately asymmetric skyline. The nearest silhouettes are below the flight lanes.
                Bluff(-18, 94, 7, 12, 15);
                Bluff(-87, 85, 6, 13, 18);
                Bluff(-115, 112, 27, 19, 23);
                Bluff(-139, 91, 12, 13, 18);
                Bluff(176, 101, 4, 12, 21);
                Bluff(111, 112, 25, 14, 19);
                Bluff(94, 87, 8, 11, 13);
                Bluff(61, 104, 15, 15, 14);
                Windmill(-36, 120, 15, 29, 13);
                Windmill(-50, 106, 9, 24, 11);
                Windmill(-65, 143, 17, 27, 12);
                Windmill(132, 123, 11, 28, 13);
                Windmill(149, 103, 6, 22, 10);
                Windmill(160, 152, 19, 30, 14);
                land.Finish(owner, "Relay | Wind farms");

                land = new Batch();
                Harbour();
                Cableway();
                land.Finish(owner, "Relay | Suspended docks");

                Airship(-21, 66, 25);
                Shuttle(203, 62, 17, 0.009f, 1.24f);
                moving.Finish(owner, "Relay | Wind rotors and traffic");
            }

            void Bluff(float angle, float radius, float y, float width, float depth)
            {
                Vector3 c = Bearing(angle, radius, y);
                Mesa(c, width, depth, true);
                Mesa(c + Bearing(angle + 77, width * 0.92f, -Range(4, 12)), width * 0.48f, depth * 0.61f, true);
            }

            // A single irregular footprint runs through every stratum. The lower courses flare
            // into scree, while the hard, pale cap projects past a recessed red seam.
            void Mesa(Vector3 crown, float rx, float rz, bool detailed)
            {
                int sides = detailed ? 13 : 9;
                var rim = new Vector3[sides];
                var dip = new float[sides];
                float turn = Range(0, 2 * Mathf.PI);
                float tilt = Range(-0.85f, 0.85f);
                float shade = Range(0.85f, 1.06f);
                float erosion = Mathf.Sin(crown.x * 0.237f + crown.z * 0.103f);
                float shelf = 0.88f + 0.11f * erosion;
                for (int i = 0; i < sides; i++)
                {
                    float a = turn + (i + Range(-0.21f, 0.21f)) * 2 * Mathf.PI / sides;
                    float k = Range(0.81f, 1.14f);
                    rim[i] = V(rx * k * Mathf.Cos(a), 0, rz * k * Mathf.Sin(a));
                    dip[i] = tilt * Mathf.Cos(a) + Range(-0.26f, 0.26f);
                }

                Vector3[] prev = null;
                void Course(float y, float scale, uint rgb)
                {
                    var ring = new Vector3[sides];
                    for (int i = 0; i < sides; i++)
                    {
                        float wear = Range(-0.032f, 0.032f);
                        ring[i] = crown + rim[i] * (scale + wear) + Up * (y + dip[i]);
                    }
                    Color32 rock = Paint(rgb, 180);
                    rock.r = (byte)Mathf.Min(255, rock.r * shade);
                    rock.g = (byte)Mathf.Min(255, rock.g * shade);
                    rock.b = (byte)Mathf.Min(255, rock.b * shade);
                    if (prev != null) land.Join(prev, ring, rock);
                    prev = ring;
                }

                // At the far rim a narrow cap projects to less than a pixel. Group its
                // sediment into a single broad ledge without changing the footprint.
                float h = crown.y + 42;
                bool far = crown.sqrMagnitude > 180 * 180;
                Course(-h, 1.43f, 0);
                Course(-h * (0.56f + erosion * 0.07f), 1.05f, 0xaf5052);
                if (detailed)
                {
                    Course(-h * (0.40f + erosion * 0.04f), 1.00f, 0xd46853);
                    Course(-h * (0.38f + erosion * 0.04f), 1.03f, 0xff9767);
                    Course(-h * 0.28f, 0.94f, 0xc9584b);
                }
                Course(-h * (0.17f + erosion * 0.045f), shelf + 0.04f, 0xe57654);
                Course(-h * (0.14f + erosion * 0.04f), shelf, erosion < 0 ? 0xeb875bu : 0xfaaa70u);
                float band = far ? Mathf.Min(h * 0.03f, 1.55f) : 1;
                Course(-2.75f * band, shelf - 0.02f, 0xe0785a);
                Course(-1.86f * band, shelf + 0.04f, far ? 0xd47758u : 0xb45449u);
                Course(-0.72f * band, shelf + 0.05f, 0xe48360);
                Course(0, shelf - 0.04f, 0xeaa276);
                land.Cap(prev, crown, Paint(0xf7a169, 180));
                if (!detailed || far) return;

                // Split buttresses cut across the bedding, broad at the foot and sharply
                // chamfered at their heads. Only build the camera-facing half of each mesa.
                for (int i = 0; i < sides; i += 3)
                {
                    Vector3 d = rim[i];
                    if (Vector3.Dot(crown, d) > 0) continue;
                    float f = 0.5f + 0.5f * Mathf.Sin(crown.x + i * 4.2f);
                    Vector3 side = Vector3.Cross(Up, d) * (0.09f + 0.15f * f);
                    Vector3 head = crown - Up * (3.5f + (1 - f) * h * 0.36f);
                    Vector3 shoulder = head + d * (shelf + 0.16f);
                    Vector3 foot = crown + d * (1.38f + f * 0.22f) - Up * h;
                    Vector3 nose = shoulder - Up * 1.4f + d * 0.065f;
                    land.Spar(foot, nose, side * 1.35f, d * 0.24f, Paint(0xc95742, 180), 0.74f);
                    land.Spar(nose, shoulder, side, d * 0.18f, Paint(0xff9361, 180), 0.88f);
                    land.Spar(shoulder, head + d * (shelf - 0.03f) + Up * 1.7f,
                              side * 0.88f, d * 0.16f, Paint(0xffaf73, 180), 0.75f);
                }
            }

            // Shallow curved ribbons sit beyond the cumulus. A tapered profile fades on
            // both sides of the crest, keeping the high clouds broad and quiet in motion.
            void Cirrus(float bearing, float span, float y, float height, float slope)
            {
                const int segments = 16;
                Color32 edge = Paint(0, 46);
                Vector3 bottom = default, crest = default, top = default;
                Color32 previous = edge;
                for (int i = 0; i <= segments; i++)
                {
                    float t = i / (float)segments;
                    float swell = 6.75f * (1 - t) * (1 - t) * t;
                    float width = 0.1f + height * swell;
                    Vector3 p = Bearing(bearing + (t - 0.5f) * span, 368 + 11 * swell,
                                        y + slope * (2 * t - 1) + 4 * swell);
                    Vector3 low = p - Up * (width * 0.59f);
                    Vector3 high = p + Up * (width * 0.41f);
                    Color32 bright = new Color32((byte)(61 * swell), 0, 0, 46);
                    if (i > 0)
                    {
                        land.Quad(bottom, crest, p, low, edge, previous, bright, edge);
                        land.Quad(crest, top, high, p, previous, edge, edge, bright);
                    }
                    bottom = low;
                    crest = p;
                    top = high;
                    previous = bright;
                }
            }

            void Bank(Vector3 center, float bearing, float size, bool high)
            {
                Vector3 along = Bearing(bearing + 90, size);
                for (int i = -3; i <= 3; i++)
                {
                    float r = size * (1.15f - 0.17f * Mathf.Abs(i)) * Range(0.72f, 1.22f);
                    Vector3 p = center + along * (i * 0.58f) + Bearing(bearing, Range(-0.4f, 0.4f) * size);
                    float rise = r * (high ? Range(0.36f, 0.89f) : Range(0.50f, 0.74f));
                    Puff(p, r, rise);
                    if (i % 2 == 0) Puff(p - Bearing(bearing, r * 0.74f), r * 0.6f, rise * 0.44f);
                }
            }

            void Puff(Vector3 center, float radius, float height)
            {
                const int n = 9;
                var baseRing = new Vector3[n];
                var middle = new Vector3[n];
                var top = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Vector3 offset = Bearing(-360f * i / n, radius * Range(0.88f, 1.10f));
                    baseRing[i] = center + offset * 0.81f - Up * height * 0.12f;
                    middle[i] = center + offset + Up * height * Range(0.17f, 0.37f);
                    top[i] = center + offset * 0.61f + Up * height * Range(0.68f, 0.88f);
                }
                land.Billow(center, height, baseRing, middle, top);
            }

            void Windmill(float angle, float distance, float y, float height, float radius)
            {
                Vector3 foot = Bearing(angle, distance, y);
                Mesa(foot, Range(11, 18), Range(12, 20), true);
                Vector3 head = foot + height * Up;
                Vector3 hub = head + Wind * 2.15f;
                land.Cylinder(foot - Up, foot + 1.8f * Up, 3.5f, 2.9f, Iron);
                land.Cylinder(foot + 1.8f * Up, foot + 3 * Up, 2.6f, 2.2f, Orange);
                land.Cylinder(foot + 3 * Up, head, 0.95f, 0.46f, White);
                land.Cylinder(head - Wind * 3.5f, head + Wind * 1.7f, 0.78f, 1.12f, White);
                land.Cylinder(head - Wind * 3.55f, head - Wind * 2.5f, 0.82f, 0.97f, Orange);
                land.Cylinder(head + Wind * 1.7f, hub + Wind * 1.25f, 1.15f, 0.38f, Iron);
                land.Cylinder(hub + Wind * 1.22f, hub + Wind * 1.4f, 0.41f, 0.25f, Mint);

                moving.movement = new Vector4(hub.x, hub.y, hub.z, Range(0.105f, 0.155f));
                float phase = Range(0, 2 * Mathf.PI);
                for (int i = 0; i < 3; i++)
                {
                    float a = phase + i * (2 * Mathf.PI / 3);
                    Vector3 span = Up * Mathf.Cos(a) + Vector3.Cross(Wind, Up) * Mathf.Sin(a);
                    Vector3 sweep = Vector3.Cross(Wind, span);
                    Vector3 elbow = hub + span * (0.29f * radius);
                    Vector3 stripe = hub + (span * 0.83f - sweep * 0.05f) * radius;
                    Vector3 tip = hub + (span - sweep * 0.082f) * radius;
                    // No overlapping segment caps, and a broad, muted tip instead of a bright pinprick.
                    Vector3[] Blade(Vector3 p, float w)
                    {
                        Vector3 u = sweep * w, v = -Wind * (0.35f * w);
                        return new[] { p - u - v, p + u - v, p + u + v, p - u + v };
                    }
                    var root = Blade(hub, 0.46f);
                    var chord = Blade(elbow, 0.73f);
                    var outer = Blade(stripe, 0.49f);
                    var end = Blade(tip, 0.36f);
                    moving.Join(root, chord, White);
                    moving.Join(chord, outer, White);
                    moving.Join(outer, end, Paint(0xc89878));
                    moving.Cap(end, tip, Paint(0xc89878));
                }
            }

            void Cable(Vector3 a, Vector3 b, float sag, float width)
            {
                // A continuous square section avoids coincident end caps along the catenary.
                Vector3 axis = (b - a).normalized;
                Vector3 u = Vector3.Cross(axis, Up).normalized * (width * 0.5f);
                Vector3 v = Vector3.Cross(u, axis);
                Vector3[] prev = null;
                for (int i = 0; i <= 10; i++)
                {
                    float t = i * 0.1f;
                    Vector3 p = Vector3.Lerp(a, b, t) - Up * (4 * sag * t * (1 - t));
                    var ring = new[] { p - u - v, p + u - v, p + u + v, p - u + v };
                    if (prev != null) land.Join(prev, ring, Alloy);
                    prev = ring;
                }
            }

            void Pylon(Vector3 p, float height)
            {
                land.Cylinder(p - Up * 1.4f, p + Up, 4.4f, 3.6f, Iron);
                land.Beam(p + Up, p + Up * height, 2.6f, White, 0.6f);
                land.Box(p + Up * (height - 1), 2.25f, 3, 2.25f, Orange);
                land.Box(p + Up * height, 3.3f, 0.84f, 8, Iron);
                land.Box(p + Up * (height + 0.72f), 0.8f, 0.7f, 0.8f, Beacon);
            }

            void Harbour()
            {
                // Two anchored saddles support the deck and the underslung cargo cradles.
                Vector3 west = V(-9, 31, 113), east = V(85, 38, 109);
                Mesa(west, 11, 17, true);
                Mesa(west + V(-9, -14, -7), 7, 11, true);
                Mesa(east, 19, 21, true);
                Mesa(east + V(-13, -24, -12), 6, 11, true);
                Pylon(west, 13);
                Pylon(east, 14);
                Vector3 deck = V(35, 19, 99);
                // Four heavier stays read clearly without two layers of crossing one-pixel lines.
                Cable(west + V(0, 13, -3.2f), deck + V(-23, 0, -5.5f), 1.5f, 0.66f);
                Cable(west + V(0, 13, 3.2f), deck + V(-6, 0, 5.5f), 3.4f, 0.56f);
                Cable(east + V(0, 14, -3.2f), deck + V(21, 0, -5.5f), 1.8f, 0.66f);
                Cable(east + V(0, 14, 3.2f), deck + V(6, 0, 5.5f), 4, 0.56f);

                void Box(float x, float y, float z, float w, float h, float d, Color32 c)
                    => land.Box(deck + V(x, y, z), w, h, d, c);

                Box(0, 0, 0, 49, 1.5f, 13, Iron);
                Box(0, 0.88f, 0, 48, 0.38f, 12.4f, White);
                Box(-1, -2, 0, 42, 2.7f, 11.8f, Alloy);
                Box(-1, -3.9f, 0, 33, 1.4f, 9.7f, Shadow);
                Box(-1, -4.7f, -4.4f, 30, 0.55f, 0.78f, Alloy);
                for (int i = -3; i <= 3; i++)
                {
                    float x = i * 6;
                    Box(x, -1.7f, -6, 5.6f, 1.58f, 1, i % 3 == 0 ? Orange : White);
                    if (i % 3 == 0) Box(x, 0, -6.68f, 4, 0.52f, 0.66f, Mint);
                    land.Beam(deck + V(x - 2, -3.5f, -5), deck + V(x + 1, -5.8f, -4), 0.6f, Iron);
                    Box(x + 1, -5.9f, -1, 4.7f, 2.4f, 6.1f, i % 2 == 0 ? Orange : Alloy);
                }

                // Cantilevered flight control cab, a continuous window and an orange service core.
                Box(-7, 5, 0, 6, 8.3f, 7, Orange);
                // A single broad mark avoids a second tiny '09' in the player's aiming lane.
                Box(-8.3f, 4.1f, -3.6f, 1.5f, 3.7f, 0.46f, White);
                Box(-7, 7, 0, 11, 1.45f, 9.6f, Iron);
                Box(-7, 8.75f, 0, 10.5f, 2.1f, 9, Glass);
                Box(-7, 9.94f, 0, 12.8f, 0.84f, 10.6f, White);
                Box(-7, 10.6f, 0, 7.8f, 0.5f, 8, Iron);
                for (int i = 0; i < 3; i++)
                    Box(-11.35f + i * 4.35f, 8.8f, -4.64f, 0.51f, 2.1f, 0.6f, Iron);
                Box(-9, 13.6f, 0, 0.57f, 6, 0.57f, Alloy);
                Box(-9, 16.6f, 0, 0.55f, 0.56f, 0.55f, Beacon);
                Box(-9, 14, 0, 2.6f, 0.54f, 0.89f, White);
                Box(-16, 2, 0, 7.6f, 2, 8, White);
                for (int i = 0; i < 4; i++)
                {
                    float x = -19 + 1.94f * i;
                    land.Spar(deck + V(x, 3.2f, -3.9f), deck + V(x, 5.25f, 3.9f),
                              V(0.88f, 0, 0), Up * 0.13f, Panel);
                }

                // The loading boom holds its cargo clear of the deck.
                Box(15, 6, 0, 1.6f, 11, 1.8f, White);
                Box(15, 10, 0, 2.6f, 2.3f, 2.5f, Iron);
                Vector3 hook = deck + V(27, 12, -2);
                land.Beam(deck + V(9, 8, 1), hook, 1.42f, Orange, 0.5f);
                land.Beam(deck + V(15, 4, 0), deck + V(21, 10.5f, -1), 0.61f, Iron);
                land.Beam(hook, hook - 9 * Up, 0.48f, Alloy);
                Box(27, 2.6f, -2, 3.4f, 2, 2.5f, Orange);
                Box(27, 3.76f, -2, 3.8f, 0.42f, 2.8f, Iron);
                for (int i = 0; i < 3; i++)
                    Box(3 + i * 3.3f, 2.22f, 1, 3.05f, 2.2f, 6, i == 1 ? Orange : White);
            }

            void Cableway()
            {
                Vector3 a = Bearing(-115, 112, 27);
                Vector3 b = Bearing(-139, 91, 12);
                Pylon(a, 8);
                Pylon(b, 8);
                a += Up * 8; b += Up * 8;
                Cable(a, b, 5.5f, 0.56f);
                for (int i = 0; i < 3; i++)
                {
                    float t = 0.17f + i * 0.3f;
                    Vector3 p = Vector3.Lerp(a, b, t) - Up * (22 * t * (1 - t));
                    land.Beam(p, p - Up * 2.5f, 0.53f, Alloy);
                    land.Box(p - Up * 2, 3.6f, 0.53f, 3.5f, Iron);
                    land.Box(p - Up * 3.65f, 3.4f, 2.7f, 3.3f, i == 1 ? White : Orange);
                    land.Box(p - Up * 3, 3.5f, 0.5f, 3.4f, Glass);
                }
            }

            // Local +X runs along the tangent of each flight lane, local +Z points outwards.
            void Airship(float heading, float radius, float y)
            {
                moving.movement = new Vector4(0, 0, 0, -0.0045f);
                Vector3 c = Bearing(heading, radius, y);
                Vector3 x = Bearing(heading + 90, 1), z = Bearing(heading, 1);
                Vector3 P(float a, float b, float d) => c + x * a + Up * b + z * d;
                float[] stations = { -12, -9, -6.3f, -5.35f, 2.2f, 2.65f, 6.8f, 9.5f, 11 };
                float[] radii = { 0.54f, 1.62f, 2.54f, 2.76f, 3, 2.98f, 2.53f, 1.75f, 0.61f };
                Color32[] paint = { Iron, Orange, Iron, White, Orange, White, Orange, White };
                Vector3[] last = null;
                for (int i = 0; i < stations.Length; i++)
                {
                    var ring = new Vector3[12];
                    for (int j = 0; j < 12; j++)
                    {
                        float a = j * (Mathf.PI / 6);
                        ring[j] = P(stations[i], radii[i] * Mathf.Sin(a), radii[i] * Mathf.Cos(a));
                    }
                    if (last == null) moving.Cap(ring, P(stations[i], 0, 0), Iron, true);
                    else moving.Join(last, ring, paint[i - 1]);
                    last = ring;
                }
                moving.Cap(last, P(11, 0, 0), Glass);
                moving.Spar(P(-4, -2.9f, 0), P(4.5f, -2.9f, 0), Up * 0.8f, z, Iron, 0.76f);
                moving.Spar(P(2, -3.3f, 0), P(4.1f, -3.3f, 0), Up * 0.27f, z * 1.05f, Mint);
                moving.Spar(P(-8, 0, 0), P(-10.8f, 4.1f, 0), x * 2.2f, z * 0.38f, Orange, 0.35f);
                for (int s = -1; s <= 1; s += 2)
                {
                    moving.Spar(P(-7, 0, 0), P(-10, 0.2f, s * 4.3f), x * 1.7f, Up * 0.24f, White, 0.55f);
                    moving.Beam(P(-3, -1, s * 1.5f), P(-3, -2, s * 3.6f), 0.42f, Alloy);
                    moving.Cylinder(P(-5, -2, s * 3.6f), P(-1.2f, -2, s * 3.6f), 0.71f, 0.48f, Iron);
                    moving.Cylinder(P(-5.2f, -2, s * 3.6f), P(-5, -2, s * 3.6f), 0.55f, 0.65f, Mint);
                }
            }

            void Shuttle(float heading, float radius, float y, float rate, float scale)
            {
                moving.movement = new Vector4(0, 0, 0, -rate);
                Vector3 c = Bearing(heading, radius, y);
                Vector3 x = Bearing(heading + 90, scale), z = Bearing(heading, scale);
                Vector3 P(float a, float b, float d) => c + x * a + Up * (b * scale) + z * d;
                moving.Cylinder(P(-3.6f, 0, 0), P(2, 0, 0), scale, 0.85f * scale, White);
                moving.Cylinder(P(2, 0, 0), P(4.3f, -0.18f, 0), 0.86f * scale, 0.32f * scale, Glass);
                moving.Spar(P(-1, -0.92f, 0), P(2.7f, -0.92f, 0), Up * (0.41f * scale), z * 0.78f, Orange, 0.74f);
                for (int s = -1; s <= 1; s += 2)
                {
                    moving.Spar(c, P(-1.42f, 0.31f, s * 3.12f), x * 1.45f, Up * (0.23f * scale), Alloy, 0.62f);
                    moving.Spar(P(-2.6f, 0, s * 0.46f), P(-3.9f, 1.82f, s * 1.4f), x, z * 0.16f, Orange, 0.44f);
                    moving.Cylinder(P(-3.1f, 0.3f, s * 3), P(0, 0.3f, s * 3), 0.6f * scale, 0.4f * scale, Iron);
                    moving.Cylinder(P(-3.35f, 0.3f, s * 3), P(-3.1f, 0.3f, s * 3), 0.45f * scale, 0.56f * scale, Mint);
                }
            }
        }
    }

    // Own only objects allocated during Build, including across repeated match loads.
    internal sealed class SkylineAssets : MonoBehaviour
    {
        internal Material sky, paint, motion;
        internal readonly List<Mesh> meshes = new List<Mesh>();

        void OnDestroy()
        {
            if (sky && RenderSettings.skybox == sky) RenderSettings.skybox = null;
            foreach (var mesh in meshes) Destroy(mesh);
            if (paint) Destroy(paint);
            if (sky) Destroy(sky);
            if (motion) Destroy(motion);
        }
    }
}
