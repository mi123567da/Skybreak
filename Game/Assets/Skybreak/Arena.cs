using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    public static partial class Arena
    {
        // Menu shot in arena space: (8, 1.9, -8.5) looking at (1.4, 7.4, 6), vertical FOV 60.
        public static Vector3[] Build(Transform parent, int variant = 0)
        {
            return new Station(parent, variant).Generate();
        }

        // Each stage uses the same UV layout with its own baked colour scheme.
        const int Ink = 0, Hull = 1, Steel = 2, Edge = 3, Deck = 4, Tile = 5,
                  Pale = 6, White = 7, Rust = 8, Orange = 9, Gold = 10, Teal = 11,
                  Glass = 12, Cell = 13, Trim = 14, Mint = 15, Lamp = 16, Red = 17;
        static readonly int[] Paint = {
            0x263542, 0x354b5d, 0x52697a, 0x738896, 0x8b9ba3, 0x92a1a7,
            0xb8c5c7, 0xe6deca, 0xb45435, 0xe7793b, 0xedaf57, 0x247c90,
            0x28546a, 0x305478, 0x648fa0, 0x86d6d0, 0xf2d7a1, 0xf17956
        };

        static readonly int[] Graphite = {
            0x292b30, 0x414044, 0x5b5554, 0x716967, 0x807975, 0x897e76,
            0xb7afa1, 0xeadcc0, 0x994a32, 0xe99438, 0xf1b85a, 0xb45d40,
            0x4a4240, 0x695248, 0xb27651, 0xffbf68, 0xffdb9d, 0xf07245
        };
        static readonly int[] Marine = {
            0x1d3040, 0x2b445a, 0x3f6076, 0x65808c, 0x819da5, 0x92abb0,
            0xb9c8c3, 0xe8dfc8, 0xa96344, 0x41a793, 0xe2ac61, 0x23687a,
            0x1f5264, 0x23526e, 0x73a899, 0x8de2ce, 0xf8d9a2, 0xf1865b
        };

        static readonly int[] Conservatory = {
            0x263835, 0x385249, 0x4f7063, 0x788d7e, 0x9eaa95, 0xaeb79e,
            0xcad2b6, 0xeee6ce, 0xae6844, 0x69a163, 0xdfb25f, 0x31816a,
            0x315a58, 0x436b5a, 0x87ae82, 0xb5ebae, 0xffe1a1, 0xe78156
        };
        static readonly int[] Warehouse = {
            0x252938, 0x383d50, 0x52586a, 0x706f78, 0x83808a, 0x908e95,
            0xbdbcc1, 0xe2ddce, 0x995353, 0xcc704b, 0xe4b552, 0x44778a,
            0x364868, 0x404868, 0x7388a6, 0x9ecde2, 0xffd291, 0xea715f
        };

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Quaternion Turn(float y) => Quaternion.Euler(0, y, 0);
        static Vector3 Rad(float a) => V(Mathf.Cos(a), 0, Mathf.Sin(a));

#if UNITY_EDITOR
        // Closed, opaque architectural volumes, only used while baking. A triangle can be
        // removed if a single convex volume covers it AND the side it would be seen from.
        readonly struct Occluder
        {
            readonly Vector3 center,half,span;
            readonly Quaternion inverse;
            readonly float bevel,lip,under;
            public Occluder(Vector3 p, Quaternion q, Vector3 extent, float cut, float top, bool bottom)
            {
                center=p;inverse=Quaternion.Inverse(q);half=extent;
                bevel=cut;lip=top;under=bottom?top:0;
                var x=q*Vector3.right*extent.x;
                var y=q*Vector3.up*extent.y;
                var z=q*Vector3.forward*extent.z;
                span=Abs(x)+Abs(y)+Abs(z)+Vector3.one*.0001f;
            }
            static Vector3 Abs(Vector3 v)=>V(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
            bool Inside(Vector3 world)
            {
                const float eps=.00004f;
                var v=inverse*(world-center);
                float inset=Mathf.Max(0,Mathf.Max(v.y+lip,-v.y+under)-half.y);
                float x=half.x-Mathf.Abs(v.x),z=half.z-Mathf.Abs(v.z);
                return Mathf.Abs(v.y)<=half.y+eps && x+eps>=inset && z+eps>=inset &&
                       x+z+eps>=bevel+1.41421356f*inset;
            }
            public bool Hides(Vector3 a,Vector3 b,Vector3 c, Vector3 probe)
            {
                Vector3 delta=Abs(a-center);
                if(delta.x>span.x || delta.y>span.y || delta.z>span.z)return false;
                return Inside(a+probe) && Inside(b+probe) && Inside(c+probe)
                    && Inside(a) && Inside(b) && Inside(c);
            }
        }
#endif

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
                points.Add(a); points.Add(b); points.Add(c);
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                if (!triangle)
                {
                    points.Add(d);
                    indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
                }
                for (; i < points.Count; i++) normals.Add(n);
                HullFinish.Append(uv, paint, a, b, c, d, triangle, foot, crown);
            }

            // A single chamfer strip catches a soft highlight without inserting extra
            // radial segments. Keep the broad wall and roof normals completely flat.
            public void Lip(int paint, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 up, bool bottom)
            {
                int first=points.Count;
                Face(paint,a,b,c,d,false);
                Vector3 side=Vector3.Cross(up,d-a).normalized;
                Vector3 cap=bottom ? -up : up;
                Vector3 near=(side+.23f*cap).normalized, far=(cap+.23f*side).normalized;
                normals[first]=normals[first+3]=bottom ? far : near;
                normals[first+1]=normals[first+2]=bottom ? near : far;
            }

            public void Corner(int paint, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float foot)
            {
                int first=points.Count;
                Face(paint,a,b,c,d,false,foot,1);
                var n=normals[first];
                var tangent=(d-a).normalized*.64f;
                normals[first]=normals[first+1]=(n-tangent).normalized;
                normals[first+2]=normals[first+3]=(n+tangent).normalized;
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

            // Eight boundary vertices and six upward triangles. All triangles share
            // the same planar UV transform and the very same rim as the bevel.
            public void Cap(Vector3[] ring, RectInt rect, float cutX, float cutZ)
            {
                Polygon(ring, Vector3.zero, Vector3.up, cutX, cutZ,
                    new Vector2(rect.x, rect.y) / Sheet, new Vector2(rect.width, 0) / Sheet,
                    new Vector2(0, rect.height) / Sheet, false);
            }

            // Share the eight boundary vertices. A single planar UV projection keeps the
            // bevel continuous through the six triangles even at grazing angles.
            public void BoxCaps(int paint, Vector3[] ring, Vector3 rise, Vector3 normal,
                Vector3 across, Vector3 along, float cutX, float cutZ, bool openTop,
                Vector3[] inset, Vector2 innerCut, bool underside, bool onFloor)
            {
                int i = uv.Count;
                HullFinish.Append(uv, paint, Vector3.zero, along, across + along, across, false);
                Vector2 o = uv[i], du = uv[i+3] - o, dv = uv[i+1] - o;
                uv.RemoveRange(i, 4);
                if (!onFloor)
                    Polygon(underside ? inset : ring, Vector3.zero, -normal,
                        underside ? innerCut.x : cutX, underside ? innerCut.y : cutZ, o, du, dv, true);
                if (!openTop) Polygon(inset, rise, normal, innerCut.x, innerCut.y, o, du, dv, false);
            }

            void Polygon(Vector3[] ring, Vector3 rise, Vector3 normal, float cutX, float cutZ,
                Vector2 origin, Vector2 du, Vector2 dv, bool reverse)
            {
                int first = points.Count;
                for (int i = 0; i < 8; ++i)
                {
                    float x = i == 0 || i == 5 ? cutX : i == 1 || i == 4 ? 1 - cutX : i < 4 ? 1 : 0;
                    float z = i < 2 ? 0 : i == 2 || i == 7 ? cutZ : i == 3 || i == 6 ? 1 - cutZ : 1;
                    points.Add(ring[i] + rise);
                    normals.Add(normal);
                    uv.Add(origin + x * du + z * dv);
                }
                for (int i = 1; i < 7; i++)
                {
                    indices.Add(first);
                    indices.Add(first + i + (reverse ? 0 : 1));
                    indices.Add(first + i + (reverse ? 1 : 0));
                }
            }

#if UNITY_EDITOR
            public int TrimBuried(List<Occluder> solids)
            {
                if(solids.Count==0 || indices.Count==0)return 0;
                int kept=0;
                for(int i=0;i<indices.Count;i+=3){
                    var a=points[indices[i]];var b=points[indices[i+1]];var c=points[indices[i+2]];
                    var probe=Vector3.Cross(b-a,c-a).normalized*.001f;
                    if(probe.sqrMagnitude<.0000005f)continue;
                    bool hidden=false;
                    foreach(var volume in solids){
                        if(!volume.Hides(a,b,c,probe))continue;
                        hidden=true;break;
                    }
                    if(hidden)continue;
                    indices[kept++]=indices[i];indices[kept++]=indices[i+1];indices[kept++]=indices[i+2];
                }
                int removed=(indices.Count-kept)/3;
                if(removed==0)return 0;
                indices.RemoveRange(kept,indices.Count-kept);
                var remap=new int[points.Count];
                foreach(var i in indices)remap[i]=1;
                int n=0;
                for(int i=0;i<points.Count;i++){
                    if(remap[i]==0)continue;
                    points[n]=points[i];normals[n]=normals[i];uv[n]=uv[i];remap[i]=n++;
                }
                for(int i=0;i<indices.Count;++i)indices[i]=remap[indices[i]];
                points.RemoveRange(n,points.Count-n);
                normals.RemoveRange(n,normals.Count-n);
                uv.RemoveRange(n,uv.Count-n);
                return removed;
            }
#endif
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
                mesh.UploadMeshData(!Application.isEditor);
                var go = new GameObject(id);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = mat;
                if (skipCasting) renderer.shadowCastingMode = ShadowCastingMode.Off;
                root.GetComponent<RuntimeStageAssets>()?.Own(mesh);
                points.Clear(); normals.Clear(); uv.Clear(); indices.Clear();
            }
        }

        // 2048-square atlas, with 1920 x 1600 reserved for the apron and a
        // 320 px strip for signs and pressings. The 18 x 2 V2 lookup is unchanged.
        const int Scale = 40, Sheet = 2048, FloorPixels = 48 * Scale, Apron = 40 * Scale;

        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        sealed partial class Station
        {
            readonly int variant;
            readonly int[] enamel;
            readonly Transform root;
            readonly GameObject solids;
            readonly Batch[] batches = { new Batch(), new Batch(), new Batch() };
            readonly Material[] surfaces = new Material[3];
            // Temporary staging buffer. Nothing static retains a scene or a texture.
            readonly Color32[] pixels = new Color32[Sheet * Sheet];
            readonly Batch print = new Batch(), casework = new Batch();
            readonly Dictionary<(string, int, int), RectInt> labels = new Dictionary<(string, int, int), RectInt>();
            readonly Dictionary<int, RectInt> freightSkins = new Dictionary<int, RectInt>();
            readonly Vector3[] lower = new Vector3[8], upper = new Vector3[8];
            const int FootRadius = 16;
            readonly float[] footShade = new float[FootRadius * FootRadius];
            readonly Vector3[] rim = new Vector3[8], insetRim = new Vector3[8];
            Vector3 origin;
            Quaternion frame = Quaternion.identity;
            static readonly Vector3 Up = Vector3.up;

            Color32 Swatch(int c, float light = 1)
            {
                int h = enamel[c];
                return new Color32((byte)((h >> 16) * light), (byte)(((h >> 8) & 255) * light),
                    (byte)((h & 255) * light), 255);
            }

            public Station(Transform parent, int variant)
            {
                this.variant = variant;
                enamel = variant == 1 ? Graphite : variant == 2 ? Marine :
                         variant == 3 ? Conservatory : variant == 4 ? Warehouse : Paint;
                root = new GameObject(variant == 1 ? "FOUNDRY 17" : variant == 2 ? "HARBOR 24" :
                    variant == 3 ? "EDEN 31" : variant == 4 ? "VAULT 05" :
                    "RELAY 09  /  Heliostat field").transform;
                root.SetParent(parent, false);
                var owned = root.gameObject.AddComponent<RuntimeStageAssets>();
                solids = new GameObject("Static hulls");
                solids.transform.SetParent(root, false);
                solids.layer = 0;
                for (int i = 0; i < footShade.Length; ++i)
                {
                    float t = 1 - Mathf.Sqrt(i) / FootRadius;
                    footShade[i] = 1 - .24f * t * t;
                }
                var palette = RuntimeAssetCache.Required<Texture2D>(RuntimeAssetCache.HullKey(variant),
                    "Arena stage " + variant);
                Shader lit = RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Lit",
                    "Arena stage " + variant);
                Shader unlit = RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Unlit",
                    "Arena stage " + variant);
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
                    owned.Own(m);
                }
            }

#if UNITY_EDITOR
            readonly List<Occluder> closed=new List<Occluder>();
            int buried,beveled;
#endif
            void Finish(string name)
            {
#if UNITY_EDITOR
                for(int i=0;i<2;i++)buried+=batches[i].TrimBuried(closed);
                closed.Clear();
#endif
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
                     float bevel = 0, Quaternion? tilt = null, bool openFront = false, bool openTop = false,
                     float lip = 0, bool underside = false)
            {
                Vector3 p = P(x, y, z);
                Quaternion q = tilt.HasValue ? frame * tilt.Value : frame;
                float a = w * .5f, b = d * .5f;
                Vector3 u = q * Up * h;
                p -= u * .5f;
                bevel = Mathf.Min(bevel, .92f * Mathf.Min(a, b));
                // Open caps have their own matching printed surface. Inset only closed boxes.
                var up=q*Up;
                bool onFloor=Mathf.Abs(p.y)<.0001f && up.y>.99999f;
                underside &= !onFloor;
                lip = openTop || openFront ? 0 : Mathf.Clamp(lip,0,
                    Mathf.Min(bevel*.92f,h*(underside?.42f:.8f)));
                underside &= lip>0;
#if UNITY_EDITOR
                if(lip>0)beveled++;
                if(!openTop && !openFront && c<Mint && Mathf.Min(w,d)>.07f)
                    closed.Add(new Occluder(p+u*.5f,q,V(a,h*.5f,b),bevel,lip,underside));
#endif
                int count = bevel > 0 ? 8 : 4;
                if (count == 4)
                {
                    rim[0] = p + q * V(-a, 0, -b); rim[1] = p + q * V(a, 0, -b);
                    rim[2] = p + q * V(a, 0, b); rim[3] = p + q * V(-a, 0, b);
                }
                else
                {
                    Profile(rim,p,q,a,b,bevel);
                }
                Batch batch = Surface(c);
                float foot = h < .3f || tilt.HasValue ? 1 : p.y <= .03f ? .12f : .55f;
                var inner=rim;
                var innerCut=new Vector2(bevel/w,bevel/d);
                Vector3 hi=u-up*lip,lo=underside ? up*lip : Vector3.zero;
                if(lip>0){
                    // Offset all eight planes by the same distance, including the 45 degree corners.
                    float cut=bevel-(2-Mathf.Sqrt(2))*lip;
                    inner=insetRim;
                    Profile(inner,p,q,a-lip,b-lip,cut);
                    innerCut=new Vector2(cut/(w-2*lip),cut/(d-2*lip));
                }
                for (int i = 0; i < count; ++i)
                {
                    if (openFront && i==0)continue;
                    int j=(i+1)%count;
                    Vector3 v=rim[i],t=rim[j];
                    if(lip>0 && (i&1)==1)
                        batch.Corner(c,v+lo,v+hi,t+hi,t+lo,foot);
                    else batch.Face(c,v+lo,v+hi,t+hi,t+lo,false,foot,1);
                    if(lip<=0)continue;
                    batch.Lip(c,v+hi,inner[i]+u,inner[j]+u,t+hi,up,false);
                    if(underside)batch.Lip(c,inner[i],v+lo,t+lo,inner[j],up,true);
                }
                if (count == 8)
                    batch.BoxCaps(c, rim, u, q * Up, q * V(w, 0, 0), q * V(0, 0, d),
                        bevel / w, bevel / d, openTop, inner, innerCut, underside, onFloor);
                else
                {
                    if (!onFloor) batch.Face(c, rim[0], rim[1], rim[2], rim[3], false);
                    if (!openTop) batch.Face(c, rim[3] + u, rim[2] + u, rim[1] + u, rim[0] + u, false);
                }
            }

            static void Profile(Vector3[] ring,Vector3 p,Quaternion q,float a,float b,float cut)
            {
                float ax=a-cut, bz=b-cut;
                ring[0]=p+q*V(-ax,0,-b); ring[1]=p+q*V(ax,0,-b);
                ring[2]=p+q*V(a,0,-bz); ring[3]=p+q*V(a,0,bz);
                ring[4]=p+q*V(ax,0,b); ring[5]=p+q*V(-ax,0,b);
                ring[6]=p+q*V(-a,0,bz); ring[7]=p+q*V(-a,0,-bz);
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
                ['3']="1E01010E01011E", ['4']="02060A121F0202", ['5']="1F10101E01011E",
                ['6']="0E10101E11110E", ['7']="1F010204080808", ['8']="0E11110E11110E",
                ['G']="0F10101711110F", ['J']="0702020212120C", ['M']="111B1515111111",
                ['Q']="0E11111115120D", ['V']="111111110A0A04", ['X']="11110A040A1111",
                ['Z']="1F01020408101F", ['/']="01010204081010", ['<']="01020408040201",
                ['9']="0E1111110F011E", ['A']="0E11111F111111", ['B']="1E11111E11111E",
                ['C']="0F10101010100F", ['D']="1E11111111111E", ['E']="1F10101E10101F",
                ['F']="1F10101E101010", ['H']="1111111F111111", ['I']="0E04040404040E",
                ['K']="11121418141211", ['L']="1010101010101F", ['N']="11191915131311",
                ['O']="0E11111111110E", ['P']="1E11111E101010", ['R']="1E11111E141211",
                ['S']="0F10100E01011E", ['T']="1F040404040404", ['U']="1111111111110E",
                ['W']="1111111515150A", ['Y']="11110A04040404", ['-']="0000001F000000", ['>']="10080402040810"
            };

            static int X(float x) => Mathf.RoundToInt(x * Scale) + FloorPixels / 2;
            static int Z(float z) => Mathf.RoundToInt(z * Scale) + Apron / 2;

            void Fill(int x, int y, int w, int h, Color32 colour)
            {
                for (int row = 0; row < h; ++row)
                    System.Array.Fill(pixels, colour, (y + row) * Sheet + x, w);
            }

            void Stripe(float x, float z, float w, float d, int colour)
            {
                int x0 = Mathf.Max(0, X(x - w * .5f)), x1 = Mathf.Min(FloorPixels, X(x + w * .5f));
                int y0 = Mathf.Max(0, Z(z - d * .5f)), y1 = Mathf.Min(Apron, Z(z + d * .5f));
                if (x1 > x0 && y1 > y0) Fill(x0, y0, x1 - x0, y1 - y0, Swatch(colour));
            }

            // Soften the material at the foot of solid objects, independent of sunlight.
            // Only visit the footprint and a narrow margin, never the sign atlas.
            void Contact(float x, float z, float w, float d)
            {
                int x0 = X(x - w * .5f), x1 = X(x + w * .5f);
                int z0 = Z(z - d * .5f), z1 = Z(z + d * .5f);
                const int radius = FootRadius;
                for (int j = Mathf.Max(0, z0 - radius); j < Mathf.Min(Apron, z1 + radius); j++)
                {
                    int dz = Mathf.Max(0, Mathf.Max(z0 - j, j - z1));
                    int end = Mathf.Min(FloorPixels, x1 + radius);
                    for (int i = Mathf.Max(0, x0 - radius); i < end; i++)
                    {
                        int dx = Mathf.Max(0, Mathf.Max(x0 - i, i - x1));
                        int dist = dx * dx + dz * dz;
                        if (dist >= radius * radius) continue;
                        float a = footShade[dist];
                        int index = j * Sheet + i;
                        Color32 p = pixels[index];
                        pixels[index] = new Color32((byte)(p.r * a), (byte)(p.g * a), (byte)(p.b * a), 255);
                    }
                }
            }

            void Stencil(string text, int c, int x, int y, int unit, int direction = 1)
            {
                Color32 ink = Swatch(c);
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

            partial void Decorate(RectInt area, int patch, int layer);
            partial void EndDecoration();
            int labelX, labelRow;

            // The four returns of the panel meet its printed face. No floating glyphs.
            void Panel(string text, int back, int ink, float x, float y, float z,
                       float w, float h, float depth, int unit = 6)
            {
                var key = (text, back, ink);
                if (!labels.TryGetValue(key, out RectInt r))
                {
                    int width = Mathf.Clamp(Mathf.RoundToInt(56 * w / h), 48, 288);
                    int advance = width + 32;
                    if (labelX + advance > 960) { labelX = 0; ++labelRow; }
                    if (labelRow >= 4)
                    {
                        // Protect neighbouring skins if a future map exhausts the strip.
                        Box(back, x, y, z + depth * .5f, w, h, depth);
                        return;
                    }
                    int x0 = labelX + 16, y0 = Apron + 16 + labelRow * 80;
                    r = new RectInt(x0, y0 + 12, width, 56);
                    Fill(labelX, y0, advance, 80, Swatch(back));
                    Decorate(r, 7, 2);
                    int fit = Mathf.Clamp((width - 4) / Mathf.Max(1, 6 * text.Length - 1), 1, 7);
                    if (6 * text.Length - 1 <= width)
                        Stencil(text, ink, x0 + width / 2, y0 + 40, Mathf.Clamp(unit, 1, fit));
                    labels.Add(key, r);
                    labelX += advance;
                }
                Box(back, x, y, z + depth * .5f, w, h, depth, openFront: true);
                float l = x - w * .5f, b = y - h * .5f;
                print.Printed(P(l, b, z), P(l, b + h, z), P(l + w, b + h, z), P(l + w, b, z),
                              r.x, r.y, r.width, r.height);
            }

            // Broad, object-locked tool marks. There is no per-pixel noise function.
            void Scuff(int x, int y, int run, int sign, int strength)
            {
                for (int j = 0; j < 3; j++)
                for (int i = j * 3; i < run - 2 * j; i++)
                {
                    int index = (y + j + sign * (i / 5)) * Sheet + x + i;
                    Color32 p = pixels[index];
                    int amount = (j == 2 ? -strength : strength) * Mathf.Min(5, Mathf.Min(i, run - i)) / 5;
                    pixels[index] = new Color32((byte)Mathf.Clamp(p.r + amount, 0, 255),
                        (byte)Mathf.Clamp(p.g + amount, 0, 255), (byte)Mathf.Clamp(p.b + amount, 0, 255), 255);
                }
            }

            void Chamfer(int x, int y, int w, int h, int cut, Color32 c)
            {
                for (int row = 0; row < h; row++)
                {
                    int inset = Mathf.Max(0, cut - Mathf.Min(row, h - row - 1));
                    Fill(x + inset, y + row, w - inset * 2, 1, c);
                }
            }

            // Pressed metal with a shadow line, bevel, inset field and rolled lower edge.
            void Emboss(int x, int y, int w, int h, int c)
            {
                Chamfer(x, y, w, h, 7, Swatch(c, .63f));
                Chamfer(x + 2, y + 2, w - 4, h - 4, 6, Swatch(c));
                Chamfer(x + 3, y + 5, w - 6, h - 8, 5, Swatch(c, .76f));
                Chamfer(x + 5, y + 5, w - 10, h - 11, 3, Swatch(c, .91f));
            }

            static RectInt Skin(int slot) =>
                new RectInt(976 + slot % 3 * 192, Apron + 32 + slot / 3 * 160, 160, 128);

            void Pressings()
            {
                RectInt r = Skin(0);
                int x = r.x, y = r.y;
                Fill(x - 16, y - 16, 192, 160, Swatch(Steel));
                Emboss(x + 8, y + 10, 144, 108, Edge);
                for (int j = 0; j < 2; j++)
                {
                    int left = x + 18 + 67 * j;
                    Emboss(left, y + 24, 57, 80, Edge);
                    for (int k = 0; k < 2; k++)
                    {
                        int top = y + 13 + k * 94;
                        Chamfer(left + 8, top, 41, 8, 2, Swatch(Hull));
                        Fill(left + 12, top + 2, 33, 4, Swatch(Steel));
                    }
                    Scuff(left + 12, y + 44 + j * 24, 29, 1, 7);
                    Scuff(left + 16, y + 49 + j * 24, 17, 1, 5);
                    Decorate(new RectInt(left + 5, y + 29, 47, 69), 3, 1);
                }
                for (int i = 0; i < 2; i++)
                {
                    r = Skin(1 + i);
                    x = r.x; y = r.y;
                    int c = i == 0 ? White : Pale;
                    Fill(x - 16, y - 16, 192, 160, Swatch(c, .8f));
                    for (int j = 0; j < 128; ++j)
                    {
                        float shade = .8f + .19f * Mathf.Min(1, j / 36f) - .14f * Mathf.Max(0, j - 107) / 21f;
                        Fill(x, y + j, 160, 1, Swatch(c, shade));
                        for (int k = 0; k < 2; ++k)
                            Fill(x + 12 + k * 124, y + j, 12, 1, Swatch(Orange, shade));
                    }
                    Emboss(x + 29, y + 12, 102, 104, c);
                    Decorate(new RectInt(x + 34, y + 17, 92, 93), c, 1);
                    Chamfer(x + 48, y + 53, 64, 23, 4, Swatch(Hull));
                    Chamfer(x + 54, y + 58, 52, 13, 3, Swatch(Ink));
                    Fill(x + 60, y + 62, 40, 5, Swatch(Mint));
                    for (int j = 0; j < 3; ++j) Fill(x + 91 + j * 8, y + 26, 5, 7, Swatch(Edge));
                    Scuff(x + 41, y + 37, 31, -1, 9);
                    Scuff(x + 44, y + 42, 21, -1, 5);
                }
            }

            RectInt FreightSkin(int c)
            {
                if (freightSkins.TryGetValue(c, out RectInt r)) return r;
                if (freightSkins.Count == 3) return default;
                r = Skin(3 + freightSkins.Count);
                int x = r.x, y = r.y;
                Fill(x - 16, y - 16, 192, 160, Swatch(c, .71f));
                for (int j = 0; j < 6; ++j)
                {
                    int left = x + 3 + 26 * j;
                    // A deep shadow, turned lip and diffuse falloff above the kick rail.
                    Chamfer(left, y + 4, 24, 120, 5, Swatch(c, .92f));
                    Chamfer(left + 2, y + 7, 20, 115, 4, Swatch(c, .65f));
                    for (int row = 0; row < 108; ++row)
                    {
                        float shade = .7f + .17f * Mathf.Min(1, row / 32f);
                        Fill(left + 3, y + 12 + row, 16, 1, Swatch(c, shade));
                        Fill(left + 19, y + 12 + row, 2, 1, Swatch(c));
                    }
                    Scuff(left + 3, y + 20 + (j * 7) % 19, 15, 1, 11);
                    Scuff(left + 4, y + 26 + (j * 7) % 19, 12, 1, 7);
                }
                Decorate(r, Mathf.Clamp(c, 0, 14), 1);
                Fill(x + 116, y + 94, 29, 12, Swatch(White));
                Fill(x + 119, y + 97, 13, 6, Swatch(Hull));
                freightSkins.Add(c, r);
                return r;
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
                    pixels[(Apron / 2 + j) * Sheet + FloorPixels / 2 + i] = Swatch(c);
                }
                for (int s = -1; s <= 1; s += 2)
                    Stencil("09", Pale, X(0), Z(-s * 1.5f), 3, s);
            }

            public Vector3[] Generate()
            {
                Decking();
                Finish("Apron");
                Vector3[] starts;
                if (variant == 1) starts = Foundry();
                else if (variant == 2) starts = Harbor();
                else if (variant == 3) starts = Garden();
                else if (variant == 4) starts = Vault();
                else
                {
                    Halo();
                    Collector();
                    Finish("Sun gate");
                    starts = new Vector3[10];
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
                }

                if (variant==1)
                {
                    // The kiln's eight apertures cast a warm pool on the inside lane.
                    for (int iz=Z(-6);iz<Z(6);iz++)
                    for (int ix=X(-6);ix<X(6);ix++)
                    {
                        float x=(ix-X(0))/(float)Scale, z=(iz-Z(0))/(float)Scale;
                        float a=Mathf.Atan2(z,x);
                        float t=Mathf.Clamp01(1-Mathf.Abs(Mathf.Sqrt(x*x+z*z)-3.58f)/2.32f);
                        float light=t*t*(.72f+.28f*Mathf.Cos(8*a));
                        int slot=iz*Sheet+ix;
                        Color32 p=pixels[slot];
                        pixels[slot]=new Color32((byte)Mathf.Min(255,p.r+light*60),
                            (byte)Mathf.Min(255,p.g+light*12),(byte)(p.b*(1-.14f*light)),255);
                    }
                }
                // A map partial may leave a final group in the shared buffers.
                Finish("Station");
#if UNITY_EDITOR
                Debug.Log($"[BEVEL] stage={variant} profiled={beveled} buriedTriangles={buried}");
#endif
                batches[2].Flush(root, surfaces[2], "Station", true);
                for (int row = 0; row < Apron; ++row)
                    Fill(FloorPixels, row, 16, 1, pixels[row * Sheet + FloorPixels - 1]);
                for (int i = 0; i < 16; i++)
                    System.Array.Copy(pixels, (Apron - 1) * Sheet, pixels, (Apron + i) * Sheet, Sheet);
                EndDecoration();
                var baked = new Texture2D(Sheet, Sheet, TextureFormat.RGBA32, true, false)
                {
                    name = "Station / enamel and plates", filterMode = FilterMode.Trilinear,
                    anisoLevel = 4, wrapMode = TextureWrapMode.Clamp
                };
                baked.SetPixelData(pixels, 0);
                baked.Apply(true, !Application.isEditor);
                var coating = new Material(surfaces[0]) { name = "Printed enamel" };
                coating.SetTexture("_BaseMap", baked);
                coating.SetFloat("_Smoothness", .12f);
                root.GetComponent<RuntimeStageAssets>()?.Own(baked);
                root.GetComponent<RuntimeStageAssets>()?.Own(coating);
                casework.Flush(root, coating, "Embossed panels", false);
                print.Flush(root, coating, "Apron & lettering", true);
                for (int i = 0; i < starts.Length; ++i) starts[i] = root.TransformPoint(starts[i]);
                return starts;
            }

            void RelayFloor()
            {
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
                                 10, 1, Swatch(Gold));
                    }
                }
            }

            void FloorPlates()
            {
                const int size = 4 * Scale;
                for (int i = 0; i < 12; ++i)
                for (int j = 0; j < 10; ++j)
                {
                    int x = i * size, y = j * size;
                    int seed = (i * 97 + 37 * j + 17 * i * j + 9 * variant) & 255;
                    int tone = i == 2 || i == 9 || j == 0 || j == 9 ? Edge :
                               seed % 4 == 0 ? Tile : Deck;
                    if (variant == 1 && (j == 4 || j == 5)) tone = Edge;
                    if (variant == 2 && (i == 0 || i == 11)) tone = Tile;
                    if (variant == 3) tone = (i + j) % 3 == 0 ? Tile : Deck;
                    if (variant == 4 && i % 3 == 1) tone = Edge;
                    Fill(x, y, size, size, Swatch(tone, .71f));
                    Fill(x + 1, y + 1, size - 2, size - 2, Swatch(tone, .92f));
                    float light = .965f + .005f * (seed % 8);
                    Fill(x + 2, y + 2, size - 3, size - 3, Swatch(tone, light));
                    if (variant == 2 || (variant == 4 && i % 3 == 1))
                    {
                        // Drainage channels in long wharf planks or warehouse tracks.
                        for (int k = 1; k < 4; ++k)
                        {
                            Fill(x + k * Scale, y + 3, 2, size - 6, Swatch(tone, .86f));
                            Fill(x + k * Scale + 2, y + 3, 2, size - 6, Swatch(tone));
                        }
                    }
                    else if (variant == 3)
                    {
                        Chamfer(x + 3, y + 3, size - 6, size - 6, 16, Swatch(tone, .9f));
                        Chamfer(x + 5, y + 5, size - 10, size - 10, 14, Swatch(tone, light));
                    }
                    else if ((seed % 5 == 0) || (variant == 1 && seed % 3 == 0))
                    {
                        // Service access and the two recessed lifting sockets.
                        Emboss(x + 12, y + 14, size - 24, size - 28, tone);
                        for (int k = 0; k < 2; k++)
                            Fill(x + size / 2 - 14, y + 30 + k * (size - 65), 28, 5, Swatch(tone, .68f));
                    }
                    else if (variant == 1 || (seed & 3) == 1)
                    {
                        for (int k = 0; k < 4; k++)
                        for (int row = 0; row < 9; row++)
                            Fill(x + 17 + k * 32 + row, y + 15 + row, 9, 1, Swatch(tone, .84f));
                    }
                    if ((seed & 2) != 0)
                    {
                        Fill(x + 6, y + 6, 11, 3, Swatch(tone, .74f));
                        Fill(x + size - 17, y + size - 9, 11, 3, Swatch(tone, .74f));
                    }
                    Decorate(new RectInt(x + 3, y + 3, size - 6, size - 6), (seed >> 3) & 3, 0);
                    int sx = x + 12 + seed % 44, sy = y + 23 + seed % 68;
                    int sign = (seed & 1) == 0 ? -1 : 1;
                    Scuff(sx, sy, 26 + seed % 22, sign, 6);
                    if (seed % 3 == 1) Scuff(sx + 5, sy + 5, 16 + seed % 16, sign, 5);
                }
            }

            // All route art is composited before footprint shading and mip generation.
            void Slash(float fromX, float fromZ, float toX, float toZ, float width, int c)
            {
                int y0 = Z(fromZ), y1 = Z(toZ), h = Mathf.Max(1, Mathf.Abs(y1 - y0));
                int w = Mathf.Max(1, Mathf.RoundToInt(width * Scale));
                int a = X(fromX), b = X(toX);
                Color32 ink = Swatch(c);
                for (int k = 0; k <= h; ++k)
                    Fill(a + (b - a) * k / h - w / 2, y0 + (y1 < y0 ? -k : k), w, 1, ink);
            }

            void WarningBand(float x, float z, int n, int accent)
            {
                Stripe(x, z, n * .73f + .2f, .61f, Hull);
                for (int i = 0; i < n; ++i)
                {
                    float a = x + (i - (n - 1) * .5f) * .73f;
                    Slash(a - .17f, z - .235f, a + .17f, z + .235f, .32f, accent);
                }
            }

            void FurnaceFloor()
            {
                // Clipped copper transfer plate, amber exclusion bands and crane tracks.
                for (int s = -1; s <= 1; s += 2)
                {
                    WarningBand(0, s * 4.4f, 8, Gold);
                    Stencil("17", Gold, X(0), Z(-s * 1.6f), 7, s);
                    Stencil("FOUNDRY 17", White, X(0), Z(-s * 12.9f), 4, s);
                    Stripe(s * 4.4f, 0, .29f, 6.12f, Orange);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Slash(s * 3.03f, k * 4.42f, s * 4.4f, k * 3.04f, .39f, Orange);
                        Stripe(s * 8.5f, k * 10.4f, .84f, 16.6f, Hull);
                        Stripe(s * 8.5f, k * 10.4f, .28f, 16.6f, Rust);
                        Stripe(s * 9.12f, k * 10.4f, .16f, 16.6f, Gold);
                        WarningBand(s * 16.8f, k * 10.5f, 8, Orange);
                        for (int j = 0; j < 5; ++j)
                            Stripe(s * (12 + 2 * j), k * 3.5f, 1.05f, .19f, Gold);
                    }
                }
            }

            void QuaysideFloor()
            {
                // A central mooring run, twin sea-green loading lanes and berth numbers.
                for (int s = -1; s <= 1; s += 2)
                {
                    Stripe(s * 3.2f, 0, .38f, 37, Teal);
                    Stripe(s * 2.88f, 0, .14f, 37, White);
                    Stencil("HARBOR 24", White, X(0), Z(-s * 11.9f), 3, s);
                    Stencil("24", White, X(0), Z(-s * 2.15f), 7, s);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Stripe(s * 13, k * 6.5f, 16, .24f, White);
                        Stripe(s * 13, k * 6.15f, 16, .33f, Orange);
                        Stripe(s * 21, k * 5.66f, .22f, 1.9f, White);
                        for (int j = 0; j < 4; ++j)
                        {
                            Stripe(s * (6 + j * 4), k * 7.18f, .23f, 1.1f, White);
                            Stripe(s * (7.6f + j * 4), k * 7.05f, 1.5f, .18f, Teal);
                        }
                        for (int j = 0; j < 3; ++j)
                            Slash(0, k * (4.3f + j * 1.15f), s * 1.12f, k * (5 + j * 1.15f), .39f, White);
                        Stencil(s == k ? "B1" : "B2", Hull, X(s * 17.5f), Z(k * 13.7f), 6, -k);
                    }
                }
            }

            void BotanicalFloor()
            {
                // Four leaves around the irrigation junction. Tint follows the midrib.
                for (int s = -1; s <= 1; s += 2)
                {
                    Stencil("EDEN 31", Hull, X(0), Z(-s * 7.1f), 5, s);
                    Stripe(s * 13.2f, 0, .48f, 37, Teal);
                    Stripe(s * 12.78f, 0, .17f, 37, White);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        for (int j = 0; j < 100; j++)
                        {
                            float t = (j + .5f) / 100, at = .3f + 3.25f * t;
                            float radius = .85f * Mathf.Sin(t * Mathf.PI);
                            int x = X(s * at), y = Z(k * at), half = Mathf.RoundToInt(radius * Scale);
                            Fill(x - half, y, half, 1, Swatch(s == k ? Teal : Orange));
                            Fill(x, y, half + 1, 1, Swatch(s == k ? Orange : Teal));
                        }
                        Slash(s * .21f, k * .21f, s * 3.61f, k * 3.61f, .14f, White);
                        Stripe(s * 8.45f, k * 10.4f, 8.3f, .24f, White);
                        Slash(s * 4.3f, k * 10.4f, s * 2.91f, k * 11.79f, .32f, White);
                        Stripe(s * 2.91f, k * 14.8f, .23f, 6.1f, White);
                        Stencil("31", Teal, X(s * 17.8f), Z(k * 14.6f), 7, -k);
                    }
                }
            }

            void WarehouseFloor()
            {
                // Numbered rack bays, picking aisle and a square lift exclusion zone.
                for (int s = -1; s <= 1; s += 2)
                {
                    WarningBand(0, s * 3.7f, 10, Gold);
                    Stripe(s * 3.8f, 0, .21f, 7.96f, Gold);
                    Stencil("05", White, X(0), Z(-s * 1.37f), 7, s);
                    Stencil("VAULT 05", White, X(0), Z(-s * 14.1f), 4, s);
                    Stripe(s * 2.36f, 0, .16f, 25.8f, Gold);
                    for (int z = -1; z <= 1; z += 2)
                        Stripe(s * 2.36f, z * 16.65f, .16f, 2.7f, Gold);
                    for (int k = -1; k <= 1; k += 2)
                    for (int j = 0; j < 3; ++j)
                    {
                        float x = 7.2f + j * 5.6f;
                        Stripe(s * x, k * 5.9f, 4.9f, .19f, White);
                        Stripe(s * (x - 2.38f), k * 7, .17f, 2.24f, White);
                        Stripe(s * (x + 2.38f), k * 7, .17f, 2.24f, White);
                        Stripe(s * x, k * 14.6f, 4.8f, .34f, Orange);
                        Stencil((k == s ? "A" : "B") + (j + 1), White, X(s * x), Z(k * 4.55f), 4, -k);
                    }
                }
            }

            void Decking()
            {
                Pressings();
                Solid(0, -.5f, 0, 48, 1, 40);
                Box(Hull, 0, -.5f, 0, 48, 1, 40, openTop: true);
                print.Printed(V(-24, 0, -20), V(-24, 0, 20), V(24, 0, 20), V(24, 0, -20),
                              0, 0, FloorPixels, Apron);
                FloorPlates();
                switch (variant)
                {
                    case 1: FurnaceFloor(); break;
                    case 2: QuaysideFloor(); break;
                    case 3: BotanicalFloor(); break;
                    case 4: WarehouseFloor(); break;
                    default: RelayFloor(); break;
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
                    Box(Steel, 0, 1.57f, edge - .25f, span, .14f, .56f, .10f, lip: .043f);
                    for (int j = -count / 2; j < count / 2; ++j)
                    {
                        float x = j * 4 + 2;
                        if (!side && (x == -10 || x == 6 || x == 10)) continue;
                        if (side && Mathf.Abs(x) < (variant == 0 ? 16 : 14)) continue;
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
                    Box(Ink, 0, .29f, 0, 1.88f, .58f, 2.73f, .26f, lip: .08f);
                    Box(Orange, 0, 2.65f, 0, 1.8f, 4.55f, 2.65f, .23f, lip: .07f);
                    Box(Hull, 0, 4.87f, 0, 1.86f, .39f, 2.7f, .24f, lip: .09f, underside: true);
                    Box(White, 0, 5.46f, 0, 1.34f, .84f, 1.95f, .15f, lip: .09f);
                    Box(Glass, 0, 6.79f, 0, .94f, 2.1f, 1.26f, .12f);
                    for (int k = -1; k <= 1; k += 2)
                    {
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
            void Rail(int c, int k, float width, float lowA, float lowB, float highA, float highB,
                      bool openTop = false, bool openBottom = false, float centerX = 3.94f, float nearInset = 0f)
            {
                float l = centerX - k * width * .5f, r = centerX + k * width * .5f;
                float near = k * (6f - nearInset), far = k * 14.24f;
                Vector3 a = V(l, highA, near), b = V(l, highB, far);
                Vector3 d = V(r, highA, near), e = V(r, highB, far);
                Vector3 f = V(l, lowA, near), g = V(l, lowB, far);
                Vector3 h = V(r, lowA, near), i = V(r, lowB, far);
                if (!openTop) Quad(c, a, b, e, d);
                Quad(c, f, g, b, a);
                Quad(c, h, d, e, i);
                Quad(c, g, i, e, b);
                if (!openBottom) Quad(c, f, h, i, g);
            }

            void Flank(int side)
            {
                Set(V(19.5f * side, 0, 0), side == 1 ? 0 : 180);
                int accent = side == 1 ? Orange : Teal;
                Solid(0, 1.125f, 0, 8.1f, 2.25f, 12);
                Box(Hull, 0, 1.04f, 0, 8.06f, 2.08f, 11.96f, .16f, lip: .055f);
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
                Slab(Edge, 3.35f, 3.68f, -6, 6);
                for (int i = -2; i <= 2; ++i)
                {
                    Box(accent, -4.054f, 1.24f, i * 2.4f, .09f, 1.45f, 2.28f);
                    Box(Ink, -4.11f, 1.83f, i * 2.4f, .05f, .14f, 1.87f);
                    Box(Mint, -4.15f, 1.83f, i * 2.4f, .054f, .077f, 1.46f);
                }
                // The higher outer parapet follows both ramps down to the apron.
                Solid(3.94f, 1.98f, 0, .52f, 3.96f, 12);
                Box(Steel, 3.94f, 3.005f, 0, .52f, 1.55f, 12, openTop: true);
                Box(White, 3.94f, 3.8625f, 0, .56f, .195f, 12);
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
                    Rail(Steel, k, .48f, 2.23f, .02f, 3.765f, 1.66f, openTop: true, openBottom: true, centerX: 3.94f, nearInset: .02f);
                    Rail(White, k, .52f, 3.765f, 1.66f, 3.94f, 1.84f, openTop: false, openBottom: true, centerX: 3.94f, nearInset: .02f);
                    // Low firing lip with an open drop in the middle.
                    Solid(-3.55f, 2.7f, k * 3.65f, .82f, .9f, 3.45f);
                    Box(Hull, -3.55f, 2.61f, k * 3.65f, .82f, .76f, 3.45f, .11f);
                    Box(White, -3.55f, 3.065f, k * 3.65f, .86f, .17f, 3.49f, .11f, lip: .052f);
                }
                // Raised windscreen behind the centre of the gallery blocks a vault off the crate.
                Solid(3.94f, 4.91f, 0, .33f, 1.9f, 10.6f);
                Box(Glass, 3.94f, 4.845f, 0, .26f, 1.81f, 10.6f);
                Box(White, 3.94f, 5.8f, 0, .37f, .14f, 10.7f, .09f, lip: .04f);
                Box(Trim, 3.785f, 4.24f, 0, .085f, .11f, 10.52f);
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
                Box(Hull, 0, 2.98f, 0, 11.4f, 5.96f, 3.6f, .27f, lip: .075f);
                Box(Pale, 0, 5.98f, -.18f, 11.68f, .52f, 3.98f, .32f, lip: .115f, underside: true);
                Box(Ink, 0, 4.97f, -1.82f, 10.91f, 1.77f, .22f);
                for (int i = -4; i <= 4; ++i)
                {
                    Box(Glass, i * 1.15f, 4.97f, -1.96f, 1.08f, 1.38f, .13f);
                    Box(Trim, i * 1.15f, 5.45f, -2.045f, 1.03f, .12f, .065f);
                }
                // Deep sun visor above the loading bay.
                Solid(0, 3.94f, -2.82f, 11.9f, .52f, 2.6f);
                Box(Ink, 0, 3.79f, -2.82f, 11.9f, .22f, 2.6f, .27f, lip: .042f, underside: true);
                Box(White, 0, 4.05f, -2.82f, 11.91f, .3f, 2.61f, .28f, lip: .082f);
                Box(accent, 0, 4.01f, -4.145f, 11.39f, .125f, .08f);
                for (int j = -2; j <= 2; ++j)
                    Box(Lamp, j * 2.3f, 3.67f, -3.53f, 1.65f, .058f, .1f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(White, k * 4.8f, 1.84f, -1.91f, 1.45f, 3.68f, .47f, .11f);
                    Solid(k * 4.8f, 1.82f, -1.91f, 1.45f, 3.64f, .47f);
                    Box(accent, k * 4.8f, .52f, -2.15f, 1.22f, .85f, .078f);
                    Box(accent, k * 5.56f, 4.97f, -1.94f, .41f, 1.62f, .41f, .085f, lip: .045f);
                    for (int j = 0; j < 3; ++j)
                        Box(Steel, k * 4.8f, 2.35f + j * .26f, -2.16f, .93f, .105f, .085f);
                    Box(Steel, k * 3.68f, 1.76f, -1.96f, .33f, 3.52f, .36f, .085f, lip: .045f);
                    Box(Mint, k * 3.68f, 2.24f, -2.15f, .084f, 1.85f, .074f);
                }
                Box(Ink, 0, 1.78f, -1.84f, 6.98f, 3.56f, .12f);
                for (int j = 0; j < 6; ++j)
                    Box(Steel, 0, .25f + j * .48f, -1.902f, 6.68f, .432f, .092f);
                Panel(side == 1 ? "RELAY 09" : "POWER 02", accent, White,
                      0, 1.47f, -2.025f, 6.68f, 1.01f, .115f, 5);
                Box(Lamp, 0, 3.18f, -1.92f, 2.35f, .12f, .094f);
                Box(Hull, -2.58f, 6.62f, -.1f, 4.1f, .76f, 2.81f, .18f, lip: .09f);
                Solar(-2.58f, 7.41f, -.1f, 4.63f, 2.9f);
                if (side == 1)
                {
                    Set(V(10.45f, 6.24f, 18.1f), -15);
                    Tower();
                }
                else
                {
                    Solar(2.58f, 7.41f, -.1f, 4.63f, 2.9f);
                    Box(Hull, 2.58f, 6.62f, -.1f, 4.1f, .76f, 2.81f, .18f, lip: .09f);
                    for (int i = 0; i < 3; ++i)
                    {
                        float h = 3.1f + i * 1.34f;
                        Box(Steel, 4 + i * .49f, 6.2f + h * .5f, 1, .14f, h, .14f);
                        Box(Red, 4 + i * .49f, 6.2f + h, 1, .16f, .2f, .16f);
                    }
                }
                Set(V(-side * 10.8f, 0, side * 18.4f), yaw);
                Solid(0, 1.95f, 0, 7.2f, 3.9f, 3.2f);
                Box(Steel, 0, 1.83f, 0, 7.2f, 3.66f, 3.2f, .215f, lip: .06f);
                Box(White, 0, 3.76f, -.14f, 7.48f, .28f, 3.52f, .24f, lip: .076f, underside: true);
                Panel(side == 1 ? "B" : "A", accent, White, -1.77f, 1.85f, -1.695f,
                      3.18f, 3.48f, .14f, 5);
                Box(Ink, 1.66f, 1.92f, -1.62f, 2.89f, 2.92f, .12f);
                for (int i = 0; i < 7; ++i)
                    Box(Edge, 1.66f, .72f + i * .39f, -1.69f, 2.69f, .155f, .24f, 0, Quaternion.Euler(-24, 0, 0));
                Box(Mint, 1.66f, 3.47f, -1.634f, 2.74f, .087f, .108f);
                for (int k = -1; k <= 1; k += 2)
                    Box(Hull, k * 2.16f, 4.29f, 0, .35f, .78f, 1.52f, .09f, lip: .05f);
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
                Box(Hull, 0, 4.05f, 0, 3.39f, 8.1f, 3.14f, .36f, lip: .12f);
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
                Box(White, 0, 7.8f, 0, 4.25f, .67f, 3.94f, .47f, lip: .145f, underside: true);
                Box(Ink, 0, 8.21f, 0, 3.62f, .21f, 3.62f, .41f, lip: .062f);
                Box(Steel, 0, 9.45f, 0, 1.04f, 2.64f, 1.04f, .18f, lip: .07f);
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

            void Outline(Vector3[] ring, float y, float w, float d, float cut)
            {
                float a = w * .5f, b = d * .5f;
                ring[0] = P(-a + cut, y, -b); ring[1] = P(a - cut, y, -b);
                ring[2] = P(a, y, -b + cut); ring[3] = P(a, y, b - cut);
                ring[4] = P(a - cut, y, b); ring[5] = P(-a + cut, y, b);
                ring[6] = P(-a, y, b - cut); ring[7] = P(-a, y, -b + cut);
            }

            // A single open-bottom shell stands on the floor. Each ring is reused by
            // both adjoining courses. There are no horizontal internal faces, inset
            // cards or full-height boxes underneath the lid, even at clipped corners.
            void Casing(float w, float h, float d, int colour, bool cargo)
            {
                float cut = Mathf.Min(.12f, Mathf.Min(w, d) * .115f);
                float roll = Mathf.Min(.057f, Mathf.Min(cut * .5f, h * .05f));
                float lid = cargo ? .22f : Mathf.Min(.175f, h * .15f);
                float shoe = cargo ? .21f : h * .19f;
                RectInt side = cargo ? FreightSkin(colour) : Skin(h > 1 ? 2 : 1);
                Vector3[] below = lower, above = upper;
                Outline(below, 0, w, d, cut);

                void Course(int c, float y, float inset, bool pressed = false)
                {
                    Outline(above, y, w - 2 * inset, d - 2 * inset, cut - inset * .5f);
                    for (int i = 0; i < 8; ++i)
                    {
                        int j = (i + 1) & 7;
                        if (pressed && (i & 1) == 0 && side.width > 0)
                        {
                            int crop = i == 2 || i == 6 ? 32 : 0;
                            casework.Printed(below[i], above[i], above[j], below[j],
                                side.x + crop, side.y, side.width - 2 * crop, side.height);
                        }
                        else
                            Surface(c).Face(c, below[i], above[i], above[j], below[j], false,
                                pressed ? .45f : .8f, 1);
                    }
                    Vector3[] temp = below; below = above; above = temp;
                }

                Course(Hull, shoe - roll, 0);
                Course(Steel, shoe, roll * .68f);
                Course(colour, h - lid, roll * .68f, true);
                Course(Hull, h - lid + roll, 0);
                Course(Steel, h - roll, 0);
                Course(Steel, h, roll);
                float clip = cut - roll * .5f;
                casework.Cap(below, Skin(0), clip / (w - 2 * roll), clip / (d - 2 * roll));
            }

            void Cargo(Vector3 pos, int yaw, int colour)
            {
                Set(pos, yaw);
                Solid(0, 1.34f, 0, 6.2f, 2.68f, 2.68f);
                Casing(6.2f, 2.68f, 2.68f, colour, true);
                string mark = variant == 1 ? "CAST 17" : variant == 2 ? "PORT 24" :
                              variant == 3 ? "EDEN 31" : variant == 4 ? "BAY 05" : "SKY 09";
                for (int i = 0; i < 2; ++i)
                {
                    Set(pos, yaw + 180 * i);
                    Panel(mark, Ink, White, -.97f, 1.45f, -1.389f, 2.78f, .91f, .12f, 4);
                    Panel(">>", Gold, Ink, 2.12f, .72f, -1.387f, .94f, .59f, .115f, 6);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Steel, k * 2.84f, 1.33f, -1.315f, .19f, 2.22f, .12f, .035f);
                        Box(Gold, k * 2.84f, 2.27f, -1.39f, .185f, .19f, .084f);
                    }
                    LockBars(3.062f,2.68f,Pale);
                }
            }

            void Cover(Vector3 pos, int yaw, float w, float h, float d)
            {
                Set(pos, yaw);
                Solid(0, h * .5f, 0, w, h, d);
                Casing(w, h, d, h > 1 ? Pale : White, false);
                // A restrained top rail keeps low cover legible against the deck at
                // player height and remains inside the existing collision volume.
                Box(Edge, 0, h - .045f, 0, w * .82f, .07f, d * .82f, .02f);
            }
        }
    }
}
