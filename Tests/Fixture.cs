// Test-only substitutes. No Unity player, sockets, OS input, PlayerPrefs or file output.
// Only flat-ground motion and zero-spread centre rays are used by the assertions.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public sealed class LanWire : IDisposable
    {
        public const int Port=27941;
        public readonly Queue<(int peer,byte[] data)> incoming=new Queue<(int,byte[])>();
        public readonly List<(int peer,byte[] data)> sent=new List<(int,byte[])>();
        public readonly List<int> dropped=new List<int>();
        public bool disposed;
        public bool copyOnSend=true;
        public void Host(int port=Port,bool loopbackOnly=false) {}
        public void Join(string ip,int port=Port) {}
        public void Send(int peer,byte[] data)
        {
            if(data==null || data.Length==0)return;
            byte[] payload=data;
            if(copyOnSend){
                payload=new byte[data.Length];
                Buffer.BlockCopy(data,0,payload,0,data.Length);
            }
            sent.Add((peer,payload));
        }
        public void Drop(int peer) => dropped.Add(peer); // null is a later event
        public bool Poll(out int peer,out byte[] data)
        {
            if(incoming.Count==0) { peer=0;data=null;return false; }
            (peer,data)=incoming.Dequeue();return true;
        }
        public void Dispose(){disposed=true;incoming.Clear();}
    }
    public class Soundscape : Component
    {
        public int localShots;
        public readonly List<string> cues=new List<string>();
        public void Init(){} public void Menu(bool on){} public void Cue(string key)=>cues.Add(key);
        public void Shot(Vector3 eye,int gun,bool local){if(local)localShots++;} public void Step(Vector3 p,bool local,bool crouch=false){}
        public void Explode(Vector3 pos)=>cues.Add("explode"); public void Bounce(Vector3 pos){}
    }
    public class ImpactFX : Component
    {
        public int impacts,lastImpactGun=-1;
        public void Init(){} public void Shot(Vector3 a,Vector3 b,Vector3 n,bool flesh,int w,bool mine){impacts++;lastImpactGun=w;}
        public void ClearAll(){} public void Eliminate(Vector3 p){} public void Spawn(Vector3 p){} public void Explode(Vector3 p){}
        public void HeadImpact(Vector3 p,Vector3 n,int w){}
    }
    public class GrenadeArc : Component
    {
        public void Init(){} public void Hide(){} public void UpdatePreview(bool show,Vector3 start,Vector3 velocity){}
    }
    public class OperatorRig : Component
    {
        public void Init(int id,int team=0){} public void SetFaction(int team,int visionMode=0){}
        public void Pose(float a,float b,bool c,int d,bool e,bool f=false){}
        public void Fire(){} public void Hit(){} public Vector3 Muzzle=>transform.position;
    }
    public class ViewGun : Component
    {
        public int fired;
        public void Init(Camera c){} public void Pose(int w,float a,float b,float c,float x,float y,bool s,float slideBlend=0f){}
        public void Fire(){fired++;} public void Inspect(){} public void CancelInspect(){} public void MeleeSwing(bool heavy){}
        public void ThrowPrep(float c){} public void ThrowRelease(){}
        public void SetSkin(string key){} public void SetOptic(int w,int o){} public void Showcase(int w,float yaw,float pitch,float zoom){}
        public Vector3 Muzzle=>transform.position;
    }
    public sealed partial class Relay
    {
#pragma warning disable CS0414
        int page=0,visionMode=0,armoryWeapon=0;
        float previewYaw=0,previewPitch=0,previewZoom=0;
        bool previewDragging=false;
#pragma warning restore CS0414
        int WeaponOpticOf(int w)=>0;
        string WeaponSkinKeyOf(int w)=>"tactical";
        void RefreshTeamVisuals(){}
    }
    public class ArenaNav
    {
        public void Bake(Vector3[] starts){} public void Forget(int id){}
        public Vector3 Steer(int id,Vector3 a,Vector3 b)=>(b-a).normalized;
    }
    public static class Arena { public static Vector3[] Build(Transform parent)=>new[]{Vector3.forward,-Vector3.forward}; }
    public static class Skyline { public static void Build(Transform m,Camera c){} }
}
namespace UnityEngine
{
    public enum RuntimeInitializeLoadType {AfterSceneLoad}
    public class RuntimeInitializeOnLoadMethodAttribute:Attribute {public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType t){}}
    public static class Time
    {
        public static float unscaledTime,deltaTime;
        public static double unscaledTimeAsDouble=>unscaledTime;
        public static float time=>unscaledTime;
        public static float unscaledDeltaTime=>deltaTime;
        public static float realtimeSinceStartup=>unscaledTime;
    }
    public static class Application { public static string version="0.2.2"; public static bool runInBackground; public static int targetFrameRate; public static void Quit()=>throw new Exception("Unexpected Quit"); }
    public static class ScreenCapture { public static void CaptureScreenshot(string path)=>throw new Exception("Unexpected capture"); }
    public static class QualitySettings { public static int vSyncCount; }
    public static class Debug { public static void Log(string x){} public static void LogWarning(string x){} }
    public static class PlayerPrefs
    {
        public static int GetInt(string name,int v)=>v;
        public static void SetInt(string name,int v){}
        public static float GetFloat(string name,float v)=>v;
        public static string GetString(string name,string v)=>v;
        public static void SetString(string key,string v){} public static void SetFloat(string key,float v){} public static void Save(){}
    }
    public enum CursorLockMode{None,Locked}
    public static class Cursor { public static CursorLockMode lockState; public static bool visible; }
    public class Component
    {
        public GameObject gameObject;
        public Transform transform=>gameObject.transform;
        public string tag;
        public bool enabled=true;
    }
    public enum PrimitiveType { Sphere }
    public struct Color32 { public byte r,g,b,a; public Color32(byte r,byte g,byte b,byte a){this.r=r;this.g=g;this.b=b;this.a=a;} }
    public class Collider:Component { public static implicit operator bool(Collider c)=>c!=null; }
    public class Material { public string name; public Color32 color; public Material(){} public Material(Material m){} public static implicit operator bool(Material m)=>m!=null; }
    public class Renderer:Component { public Material material, sharedMaterial; public static implicit operator bool(Renderer r)=>r!=null; }
    public class TrailRenderer:Renderer { public float time, startWidth, endWidth; public bool emitting; public Color32 startColor, endColor; public void Clear(){} }
    public class MonoBehaviour:Component { protected static void Destroy(GameObject g)=>g.removed=true; protected static void Destroy(Component c){} protected static void Destroy(Material m){} }
    public class GameObject
    {
        public string name;
        public int layer;
        public bool removed;
        public bool activeSelf=true;
        public Transform transform;
        public GameObject(string name){ this.name=name; transform=new Transform{gameObject=this}; }
        public T AddComponent<T>() where T:Component,new()=>new T{gameObject=this};
        public T GetComponent<T>() where T:Component=>null;
        public static GameObject CreatePrimitive(PrimitiveType t)=>new GameObject("Primitive");
        public void SetActive(bool on)=>activeSelf=on;
    }
    public class Transform
    {
        public GameObject gameObject;
        Vector3 value;
        public Vector3 position { get=>gameObject.removed?throw new Exception("Removed body read"):value;set=>this.value=value; }
        public Vector3 localScale;
        public Quaternion rotation;
        public void SetParent(Transform t,bool keep){} public void LookAt(Vector3 t){}
        public void SetPositionAndRotation(Vector3 p,Quaternion r){position=p;rotation=r;}
    }
    public class Camera:Component { public float nearClipPlane,farClipPlane,fieldOfView; public int cullingMask; }
    public class AudioListener:Component { public static float volume; }
    public enum CollisionFlags {Above=2,Below=4}
    public class CharacterController:Component
    {
        public float radius,height,stepOffset,skinWidth,slopeLimit,minMoveDistance;
        public Vector3 center;
        public bool testVoid; public CollisionFlags Move(Vector3 d)
        {
            if(!enabled)throw new Exception("Disabled controller moved");
            var pos=transform.position+d;
            bool landed=!testVoid && pos.y<=0;
            if(landed)pos.y=0;
            transform.position=pos;
            return landed?CollisionFlags.Below:0;
        }
    }
    public enum QueryTriggerInteraction { Ignore }
    public struct RaycastHit { public float distance; public Vector3 normal, point; }
    public static class Physics
    {
        public static float wall=float.PositiveInfinity;
        public static void IgnoreLayerCollision(int a,int b){} public static void SyncTransforms(){}
        public static bool Linecast(Vector3 a,Vector3 b,int m,QueryTriggerInteraction q)=>false;
        public static bool Raycast(Vector3 p,Vector3 dir,float d,int m)=>false;
        public static bool Raycast(Vector3 p,Vector3 dir,out RaycastHit hit,float d,int m,QueryTriggerInteraction q)
        { hit=new RaycastHit{distance=wall,normal=-dir,point=p+dir*wall}; return wall<d; }
        public static bool SphereCast(Vector3 p,float r,Vector3 dir,out RaycastHit hit,float d,int m,QueryTriggerInteraction q)
        { hit=default; return false; }
    }
    public static class Random { public static Vector2 testSpread; public static Vector2 insideUnitCircle=>testSpread; public static Vector3 insideUnitSphere=>default; }
    public static class Mathf
    {
        public const float Rad2Deg=57.29578f,Deg2Rad=1/Rad2Deg;
        public static float Abs(float f)=>Math.Abs(f);
        public static float Max(float a,float b)=>Math.Max(a,b); public static int Max(int a,int b)=>Math.Max(a,b);
        public static float Min(float a,float b)=>Math.Min(a,b); public static int Min(int a,int b)=>Math.Min(a,b);
        public static float Lerp(float a,float b,float t)=>a+(b-a)*Clamp01(t);
        public static float LerpAngle(float a,float b,float t)=>a+DeltaAngle(a,b)*Clamp01(t);
        public static int Clamp(int a,int l,int h)=>Max(l,Min(a,h));
        public static float Clamp(float a,float l,float h)=>Max(l,Min(a,h)); public static float Clamp01(float v)=>Clamp(v,0,1);
        public static float Atan2(float a,float b)=>(float)Math.Atan2(a,b);
        public static float Sin(float a)=>(float)Math.Sin(a); public static float Cos(float a)=>(float)Math.Cos(a);
        public static float Exp(float a)=>(float)Math.Exp(a); public static float Sqrt(float a)=>(float)Math.Sqrt(a);
        public static int FloorToInt(float a)=>(int)Math.Floor(a); public static int RoundToInt(float a)=>(int)Math.Round(a);
        public static float Repeat(float a,float n)=>a-n*FloorToInt(a/n);
        public static float DeltaAngle(float a,float b)=>Repeat(b-a+180,360)-180;
        public static float MoveTowards(float a,float b,float d)=>a+Clamp(b-a,-d,d);
        public static float MoveTowardsAngle(float a,float b,float d)=>a+Clamp(DeltaAngle(a,b),-d,d);
    }
    public struct Vector2
    {
        public float x,y;
        public Vector2(float x,float y){this.x=x;this.y=y;}
        public static Vector2 zero=>default;
        public static Vector2 operator *(Vector2 a,float f)=>new Vector2(a.x*f,a.y*f);
        public static Vector2 ClampMagnitude(Vector2 a,float n){var length=Mathf.Sqrt(a.x*a.x+a.y*a.y);return length>n?a*(n/length):a;}
    }
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public static Vector3 zero=>default;
        public static Vector3 one=>new Vector3(1,1,1);
        public static Vector3 up=>new Vector3(0,1,0); public static Vector3 forward=>new Vector3(0,0,1); public static Vector3 right=>new Vector3(1,0,0);
        public float sqrMagnitude=>Dot(this,this); public float magnitude=>Mathf.Sqrt(sqrMagnitude);
        public Vector3 normalized=>magnitude>0?this*(1/magnitude):zero;
        public static Vector3 operator +(Vector3 a,Vector3 b)=>new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a,Vector3 b)=>a+(-b);
        public static Vector3 operator -(Vector3 a)=>a*(-1);
        public static Vector3 operator *(Vector3 a,float f)=>new Vector3(a.x*f,a.y*f,a.z*f);
        public static Vector3 operator *(float f,Vector3 a)=>a*f;
        public static Vector3 Reflect(Vector3 v,Vector3 n)=>v-2f*Dot(v,n)*n;
        public static Vector3 operator /(Vector3 a,float f)=>new Vector3(a.x/f,a.y/f,a.z/f);
        public static float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        public static float Distance(Vector3 a,Vector3 b)=>(a-b).magnitude;
        public static Vector3 Lerp(Vector3 a,Vector3 b,float t)=>a+(b-a)*Mathf.Clamp01(t);
        public static Vector3 MoveTowards(Vector3 a,Vector3 b,float d)=>Distance(a,b)<=d?b:a+(b-a).normalized*d;
        public static Vector3 Cross(Vector3 a,Vector3 b)=>new Vector3(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
        public static float Angle(Vector3 a,Vector3 b)=>(float)Math.Acos(Mathf.Clamp(Dot(a.normalized,b.normalized),-1,1))*Mathf.Rad2Deg;
    }
    public struct Quaternion
    {
        public Vector3 eulerAngles;
        public static Quaternion Euler(float x,float y,float z)=>new Quaternion{eulerAngles=new Vector3(x,y,z)};
        public static Quaternion LookRotation(Vector3 d)=>Euler(0,Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,0);
        public static Vector3 operator *(Quaternion q,Vector3 v)
        {
            var a=q.eulerAngles*Mathf.Deg2Rad;
            float z=v.z*Mathf.Cos(a.x)+v.y*Mathf.Sin(a.x);
            return new Vector3(v.x*Mathf.Cos(a.y)+z*Mathf.Sin(a.y),v.y*Mathf.Cos(a.x)-v.z*Mathf.Sin(a.x),z*Mathf.Cos(a.y)-v.x*Mathf.Sin(a.y));
        }
    }
}
#if !UNITY_SCRIPTING
namespace Unity.Scripting.LifecycleManagement
{
    public sealed class NoAutoStaticsCleanupAttribute : Attribute { }
}
#endif
namespace UnityEngine.InputSystem
{
    public enum InputActionType {Value,Button,PassThrough}
    public class InputActionMap
    {
        public InputActionMap(string name){} public void Enable(){} public void Dispose(){}
        public InputAction AddAction(string name,InputActionType type,string path=null)=>new InputAction();
    }
    public class InputAction
    {
        public bool pressed;
        public InputControl activeControl;
        public InputAction AddCompositeBinding(string binding)=>this;
        public InputAction With(string part,string path)=>this;
        public bool WasPressedThisFrame()=>pressed; public bool IsPressed()=>pressed;
        public T ReadValue<T>()=>default;
    }
    public class InputDevice {}
    public class InputControl { public InputDevice device; }
    public class Gamepad:InputDevice { public static Gamepad current; }
    public class Keyboard
    {
        public static Keyboard current=new Keyboard();
        public Keyboard altKey=>this;
        public Keyboard digit1Key=>this;
        public Keyboard digit2Key=>this;
        public Keyboard digit3Key=>this;
        public Keyboard digit4Key=>this;
        public Keyboard digit5Key=>this;
        public Keyboard fKey=>this;
        public Keyboard spaceKey=>this;
        public Keyboard mKey=>this;
        public bool isPressed;
        public bool wasPressedThisFrame;
    }
}
namespace UnityEngine.Rendering.Universal
{
    public enum CameraRenderType { Overlay }
    public class CameraData
    {
        public bool renderPostProcessing,clearDepth;
        public CameraRenderType renderType;
        public List<Camera> cameraStack=new List<Camera>();
    }
    public static class CameraExtensions { public static CameraData GetUniversalAdditionalCameraData(this Camera c)=>new CameraData(); }
}
