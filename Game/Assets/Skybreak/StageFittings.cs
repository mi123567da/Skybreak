using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public static partial class Arena
    {
        sealed partial class Station
        {
            // A lathed tapered member. Winding is independent of the tilt or station frame.
            void Strut(int paint, Vector3 start, Vector3 end, float r0, float r1, int steps = 8,
                       bool close = true)
            {
                Vector3 axis = (end-start).normalized;
                Vector3 right = Vector3.Cross(axis, Mathf.Abs(axis.y) < .92f ? Up : Vector3.forward).normalized;
                Vector3 forward = Vector3.Cross(right,axis);
                var b = Surface(paint);
                var lo = origin + frame * start;
                var hi = origin + frame * end;
                Vector3 dir = frame * right;
                for (int i=1; i<=steps; i++)
                {
                    float a = i * (2*Mathf.PI/steps);
                    var next = frame * (right * Mathf.Cos(a) + forward * Mathf.Sin(a));
                    b.Face(paint,lo+dir*r0,hi+dir*r1,hi+next*r1,lo+next*r0,false,.64f,1);
                    if (close)
                    {
                        b.Face(paint,hi,hi+next*r1,hi+dir*r1,hi,true);
                        b.Face(paint,lo,lo+dir*r0,lo+next*r0,lo,true);
                    }
                    dir = next;
                }
            }

            // Only these small batches move. All original ray and movement hulls remain static.
            void Rotor(Batch mesh, string label, Vector3 center, Quaternion axis, float rpm, int surface)
            {
                var mount = new GameObject(label).transform;
                mount.SetParent(root, false);
                mount.localPosition = center;
                mount.localRotation = axis;
                mesh.Flush(mount, surfaces[surface], label, true);
                mount.gameObject.AddComponent<StageRotor>().rpm = rpm;
            }

#if UNITY_EDITOR
            // Sculta export, one indexed triangle mesh. Bake directly into the stage palette.
            // Keep the OBJ and parsing code out of the player.
            readonly List<Vector3> platePoints = new List<Vector3>();
            readonly List<int> plateIndices = new List<int>();
            void ImportDrive()
            {
                string path=System.IO.Path.Combine(Application.dataPath,"../../Tools/Baking/DrivePlate.obj");
                foreach (string row in System.IO.File.ReadLines(path))
                {
                    var fields = row.Split(new[]{' '},System.StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length == 0 || fields[0].StartsWith("#")) continue;
                    if (fields.Length!=4) throw new System.IO.InvalidDataException("Unexpected drive geometry");
                    if (fields[0]=="v")
                    {
                        float Read(int n) => float.Parse(fields[n], System.Globalization.CultureInfo.InvariantCulture);
                        platePoints.Add(V(Read(1),Read(3),-Read(2)));
                    }
                    else if (fields[0]=="f")
                        for (int n=1;n<=3;n++) plateIndices.Add(int.Parse(fields[n])-1);
                    else throw new System.IO.InvalidDataException("Expected vertices and triangles");
                }
                if (platePoints.Count<3 || plateIndices.Count==0)
                    throw new System.IO.InvalidDataException("Empty drive mesh");
            }
#endif
            void Drive(Batch mesh, int paint, float radius, float depth)
            {
#if UNITY_EDITOR
                if (platePoints.Count==0) ImportDrive();
                Vector3 At(int n)
                {
                    var p = platePoints[plateIndices[n]];
                    return V(p.x*radius, p.y*depth, p.z*radius);
                }
                for (int n=0; n<plateIndices.Count; n+=3)
                {
                    var a=At(n);var b=At(n+1);var c=At(n+2);
                    mesh.Face(a.y<0 && b.y<0 && c.y<0 ? Hull : paint,a,b,c,c,true);
                }
#else
                // A bare procedural fallback for a development player without baked prefabs.
                for (int i=0;i<36;i++)
                {
                    Vector3 a=Rad(i*Mathf.PI/18), b=Rad((i+1)*Mathf.PI/18);
                    mesh.Face(paint,a*radius*.21f,b*radius*.21f,b*radius,a*radius,false);
                }
#endif
            }

            // A split cargo door with flush hinge straps, cams, and a separate lever grip.
            // Local +X is always the door normal. The thin lock pins sit behind the handle.
            void LockBars(float skin, float height, int paint)
            {
                float mid=height*.5f;
                Box(Ink,skin+.005f,mid,0,.018f,height-.4f,.035f);
                for (int s=-1;s<=1;s+=2)
                {
                    float z=s*.33f;
                    Box(Hull,skin+.008f,mid,s*.94f,.028f,height-.46f,.068f);
                    Strut(Edge,V(skin+.048f,.21f,z),V(skin+.048f,height-.21f,z),.038f,.038f,8,false);
                    for (int i=0;i<3;i++)
                    {
                        float y = i==0?.38f:i==1?mid+.13f:height-.38f;
                        Box(Ink,skin+.02f,y,z,.044f,.145f,.22f,.014f);
                        Box(Steel,skin+.06f,y,z,.092f,.097f,.132f,.032f);
                        Box(Steel,skin+.023f,y,s*.879f,.057f,.127f,.32f,.021f);
                        Box(Pale,skin+.043f,y,s*.988f,.080f,.176f,.084f,.028f);
                    }
                    Box(Ink,skin+.049f,1.055f,s*.536f,.082f,.167f,.557f,.032f,lip:.013f);
                    Box(paint,skin+.099f,1.06f,s*.562f,.036f,.069f,.351f,.014f);
                    Box(Gold,skin+.087f,1.055f,s*.756f,.062f,.131f,.058f,.017f);
                    Box(Gold,skin+.028f,mid+.51f,s*.65f,.024f,.215f,.23f,.01f);
                    for (int i=-1;i<=1;i+=2)
                        Box(Ink,skin+.042f,mid+.51f+i*.036f,s*.65f,.014f,.025f,.152f);
                }
            }

            void Collector()
            {
                // Inner tracking race. Keep the opening clear and mask the outer edge in the ring.
                var axis = Quaternion.Euler(79,0,0);
                var runner = new Batch();
                for (int i=0;i<24;i++)
                {
                    float a = i*Mathf.PI/12;
                    float length = (i%6==0?.115f:.038f);
                    Vector3 p=Rad(a)*3.522f, q=Rad(a+length)*3.522f;
                    runner.Face(i%6==0?Lamp:Mint,q-Up*.49f,q+Up*.49f,p+Up*.49f,p-Up*.49f,false);
                }
                Rotor(runner,"Collector timing marks",V(0,8,0),axis,1.1f,2);
                for(int s=-1;s<=1;s+=2)
                {
                    // Tapered cheek plates, pin bosses and a flanged bearing at each trunnion.
                    Set(V(s*4.1f,0,0),s==1?0:180);
                    for(int k=-1;k<=1;k+=2)
                    {
                        float z=k*1.355f;
                        Box(Rust,0,2.13f,z,1.22f,3.40f,.085f,.038f);
                        Box(Ink,0,2.13f,z+k*.048f,.98f,3.36f,.055f,.022f);
                        Box(Mint,-.225f,2.34f,k*1.449f,.081f,2.36f,.036f);
                        for (int j=0;j<4;j++)
                            Box(Edge,.134f,.93f+j*.25f,k*1.448f,.34f,.092f,.072f,.018f);
                        for (int j=-1;j<=1;j+=2)
                        {
                            float x=.632f*j;
                            Box(Hull,x,1.115f,z,.18f,1.53f,.103f,.044f,lip:.023f);
                            Box(Gold,x,1.60f,z+k*.05f,.16f,.18f,.055f,.019f);
                            Strut(Pale,V(x,.804f,z),V(x,.804f,z+k*.083f),.053f,.041f,6);
                        }
                        Strut(Hull,V(0,5.5f,k*.77f),V(0,5.5f,k*1.051f),.57f,.537f,20);
                        Strut(Steel,V(0,5.5f,k*1.044f),V(0,5.5f,k*1.094f),.478f,.438f,20);
                        Strut(Ink,V(0,5.5f,k*1.09f),V(0,5.5f,k*1.12f),.386f,.386f,20);
                        Strut(Mint,V(0,5.5f,k*1.119f),V(0,5.5f,k*1.142f),.22f,.213f,16);
                        Strut(Teal,V(0,5.5f,k*1.14f),V(0,5.5f,k*1.15f),.162f,.16f,16);
                    }
                    Vector3 center=V(0,2.86f,-1.498f);
                    Strut(Steel,center+Vector3.forward*.122f,center,.436f,.42f,20);
                    Strut(Ink,center,center-Vector3.forward*.015f,.389f,.372f,20);
                    var drive = new Batch();
                    Drive(drive,White,.352f,.41f);
                    Rotor(drive,"Sun gate / index wheel",P(0,2.86f,-1.54f),frame*Quaternion.Euler(-90,0,0),1.55f,0);
                    Strut(Gold,center,center-Vector3.forward*.081f,.083f,.072f,10);
                }
            }
        }
    }
}
