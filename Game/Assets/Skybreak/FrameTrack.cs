using System;
using System.IO;
using System.Diagnostics;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace Skybreak
{
    // Local benchmark only. Input is queued on isolated Unity devices and never injected into Windows.
    public sealed partial class Relay
    {
        class Track
        {
            internal Keyboard keys;
            internal Mouse pointer;
            internal float delay, lastAngle, lastPitch, until;
            internal int count, startGC, shot, foreground, peakAt, slowCount;
            internal float peak;
            internal readonly int[] markers=new int[64];
            internal readonly Vector4[] spikes=new Vector4[64];
            internal bool armory, boardTest, images, measuring, noUI, noText;
            internal bool tactical, closedWithEsc, reopenedWithM, closedWithM;
            internal int tabUpdates, pinnedUpdates, baseBuilds, missingGlyphs, tabFrames, pinnedFrames;
            internal double last;
            internal string mode;
            internal float[] ms = new float[64000];
            internal float maxRoll, maxOffset, maxZoom, viewError, pace;
            internal bool ads, secondary, loaded, jumping, fired, sprinting;
        }
        sealed class PerfCounters : System.IDisposable
        {
            readonly string[] names={"Main Thread","Render Thread","GPU Frame Time","Draw Calls Count","SetPass Calls Count","Batches Count","Triangles Count","Vertices Count","System Used Memory","GC Used Memory"};
            readonly ProfilerRecorder[] recorders;
            float next;
            internal PerfCounters()
            {
                recorders=new ProfilerRecorder[names.Length];
                recorders[0]=Start(ProfilerCategory.Internal,names[0]);
                recorders[1]=Start(ProfilerCategory.Internal,names[1]);
                recorders[2]=Start(ProfilerCategory.Render,names[2],ProfilerRecorderOptions.GpuRecorder);
                for(int i=3;i<=7;i++)recorders[i]=Start(ProfilerCategory.Render,names[i]);
                recorders[8]=Start(ProfilerCategory.Memory,names[8]);
                recorders[9]=Start(ProfilerCategory.Memory,names[9]);
                for(int i=0;i<recorders.Length;i++)Debug.Log($"[PROF-RECORDER] {names[i]} valid={recorders[i].Valid}");
            }
            static ProfilerRecorder Start(ProfilerCategory category,string name,ProfilerRecorderOptions options=ProfilerRecorderOptions.Default)
            {
                try{return ProfilerRecorder.StartNew(category,name,15,options);}catch{return default;}
            }
            static long Value(ProfilerRecorder r)=>r.Valid&&r.Count>0?r.LastValue:-1;
            internal void Sample(float t)
            {
                if(t<next)return;
                next=t+.5f;
                long main=Value(recorders[0]),render=Value(recorders[1]),gpu=Value(recorders[2]);
                Debug.Log(FormattableString.Invariant($"[PROF] t={t:F2} mainMs={main/1000000.0:F3} renderMs={render/1000000.0:F3} gpuMs={gpu/1000000.0:F3} draws={Value(recorders[3])} setPass={Value(recorders[4])} batches={Value(recorders[5])} triangles={Value(recorders[6])} vertices={Value(recorders[7])} systemMiB={Value(recorders[8])/1048576.0:F1} gcMiB={Value(recorders[9])/1048576.0:F1}"));
            }
            public void Dispose()
            {
                for(int i=0;i<recorders.Length;i++)if(recorders[i].Valid)recorders[i].Dispose();
            }
        }
        Track track;
        PerfCounters perf;
        partial void StartTrack()
        {
            string mode=Option("-skyTrack");
            if(!string.IsNullOrEmpty(scenario) || !(mode=="default" || mode=="raw" || mode=="photos" || mode=="inspect" || mode=="quick"))return;
            testing=true;playerName="ECHO";AudioListener.volume=0;
            practiceBots=3;difficulty=1;sensitivity=.105f;baseFov=68;
            if(Option("-crowd")=="7")practiceBots=7;
            rng=new System.Random(1729);UnityEngine.Random.InitState(1729);
            var b=track=new Track{mode=mode,images=mode=="photos"||mode=="inspect"};
            b.tactical=Option("-tactical")=="yes";
            if(b.tactical){
                preferredMode=Option("-teams")=="yes"?1:0;
                preferredPrimary=0;
                if(Option("-crowd")=="0")practiceBots=0;
            }
            b.armory=Option("-armory")=="yes";
            if(b.armory)practiceBots=0;
            b.boardTest=b.images && !b.armory && Option("-board")=="yes";
            if(!int.TryParse(Option("-duration","13"),out var duration))duration=13;
            b.until=Mathf.Clamp(duration,7,60);
            if(mode=="raw"){Application.targetFrameRate=-1;QualitySettings.vSyncCount=0;}
            var pipe=UniversalRenderPipeline.asset;
            string change=Option("-isolate");
            b.noUI=change=="hud";b.noText=change=="text";
            if(change=="ao"||change=="buffers"||change=="shadows"||change=="aa"){
                foreach(var feat in pipe.rendererDataList[0].rendererFeatures)if(feat)feat.SetActive(false);
            }
            if(change=="buffers"||change=="shadows"||change=="aa"){
                pipe.supportsHDR=false;pipe.supportsCameraDepthTexture=false;pipe.supportsCameraOpaqueTexture=false;
                view.allowHDR=false;gunCam.allowHDR=false;
            }
            if(change=="shadows"||change=="aa"){pipe.mainLightShadowmapResolution=2048;pipe.shadowDistance=45;pipe.shadowCascadeCount=2;}
            if(change=="aa")pipe.msaaSampleCount=2;
            Debug.Log($"[TRACK] {mode} {change} screen={Screen.width}x{Screen.height} api={SystemInfo.graphicsDeviceType} Hz={Screen.currentResolution.refreshRateRatio.value:F1} vSync={QualitySettings.vSyncCount} fpsLimit={Application.targetFrameRate} Quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} URP={pipe.name} HDR={pipe.supportsHDR} scale={pipe.renderScale} MSAA={pipe.msaaSampleCount} depth={pipe.supportsCameraDepthTexture} opaque={pipe.supportsCameraOpaqueTexture} shadow={pipe.mainLightShadowmapResolution}x{pipe.shadowCascadeCount}@{pipe.shadowDistance} features={pipe.rendererDataList[0].rendererFeatures.FindAll(f=>f && f.isActive).Count}");
            perf=new PerfCounters();
            b.keys=InputSystem.AddDevice<Keyboard>();b.pointer=InputSystem.AddDevice<Mouse>();
            actions.devices = new UnityEngine.InputSystem.InputDevice[]{b.keys,b.pointer};
            InputSystem.onBeforeUpdate+=FeedControls;
            // The quick-play smoke test must enter through the real menu binding.
            // Benchmarks start directly to exclude any menu or shader warmup.
            if(mode!="quick"){
                Begin(false,b.boardTest?1:0);
                if(change=="audit" || change=="flat")AuditSurfaces(change=="flat");
            }
            b.delay=Time.realtimeSinceStartup+.40f;
        }
        // Same scene and materials. Only the sampled texture size changes in the flat control.
        // Report mesh structure, not GPU draw calls (shadow passes and culling vary by view).
        void AuditSurfaces(bool flat)
        {
            var materials=new System.Collections.Generic.HashSet<Material>();
            var maps=new System.Collections.Generic.HashSet<Texture2D>();
            int filters=0, submeshes=0, vertices=0; long triangles=0, textureBytes=0;
            foreach(var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include)){
                if(!r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh)continue;
                var mesh=filter.sharedMesh;
                filters++;submeshes+=mesh.subMeshCount;vertices+=mesh.vertexCount;
                for(int n=0;n<mesh.subMeshCount;n++)triangles+=mesh.GetIndexCount(n)/3;
                foreach(var mat in r.sharedMaterials){
                    if(!mat || !materials.Add(mat) || !mat.HasProperty("_BaseMap"))continue;
                    var tex=mat.GetTexture("_BaseMap") as Texture2D;
                    if(!tex || !tex.name.StartsWith("HullFinish",StringComparison.Ordinal) &&
                        tex.name!="GunFinish" && !tex.name.StartsWith("Suit",StringComparison.Ordinal))continue;
                    if(maps.Add(tex)){
                        textureBytes+=(long)tex.width*tex.height*4/3;
                        Debug.Log($"[ATLAS] {tex.name} {tex.width} {tex.format} mip={tex.mipmapCount} cpu={tex.isReadable}");
                    }
                    if(flat)mat.SetTexture("_BaseMap",Texture2D.grayTexture);
                }
            }
            Debug.Log($"[GEOMETRY] stage={stage} flat={flat} meshes={filters} submeshes={submeshes} vertices={vertices} triangles={triangles} materials={materials.Count} mappedTextures={maps.Count} approxBC7Bytes={textureBytes}");
        }
        partial void StopTrack()
        {
            perf?.Dispose();perf=null;
            if(track==null)return;
            InputSystem.onBeforeUpdate-=FeedControls;
            InputSystem.RemoveDevice(track.keys);InputSystem.RemoveDevice(track.pointer);track=null;
        }
        void FeedControls()
        {
            if(InputState.currentUpdateType!=InputUpdateType.Dynamic || track==null)return;
            Track b=track;
            float t=Time.realtimeSinceStartup-b.delay;
            var key=new KeyboardState();var mouse=new MouseState();

            if(b.mode=="quick" && phase==Phase.Home){
                key.Set(Key.Enter,t>=0 && t%1f<.25f);
            }else if(b.armory && t>.25f){
                float local=(t-.25f)%3.6f;
                int slot=Mathf.FloorToInt((t-.25f)/3.6f)%Weapons;
                if(local<.24f)key.Set((Key)((int)Key.Digit1+slot),true);
                key.Set(Key.R,local>=1.96f && local<2.13f);
                mouse=mouse.WithButton(MouseButton.Right,local>=.8f && local<1.90f)
                    .WithButton(MouseButton.Left,local>=1.21f && local<1.87f);
            }else if(t>.4f){
                float z=(t-.4f)%12;
                key.Set(Key.W,z<1.5f || z>=5.4f&&z<7.0f || z>=9);
                key.Set(Key.LeftShift,z<1.16f || z>=9 && z<10.4f);
                key.Set(Key.A,z>=1.5f&&z<3.1f || z>=7 && z<8);
                key.Set(Key.D,z>=3.1f&&z<4.8f || z>=8&&z<9);
                key.Set(Key.S,z>=4.8f&&z<5.4f);
                key.Set(Key.Space,z>.88f&&z<1.01f || z>5.7f&&z<5.85f);
                key.Set(Key.Digit2,z>6&&z<6.18f || z>7.68f&&z<7.9f);
                key.Set(Key.Digit1,z>9&&z<9.25f);
                key.Set(Key.R,z>3.45f&&z<3.7f);
                float a=Mathf.Sin(z*Mathf.PI/3)*26 + 18*(1-Mathf.Cos(z*Mathf.PI/6));
                float v=Mathf.Sin(z*Mathf.PI/2)*4;
                mouse.delta=new Vector2(a-b.lastAngle,v-b.lastPitch)/sensitivity;
                b.lastAngle=a;b.lastPitch=v;
                mouse=mouse.WithButton(MouseButton.Right,z>=1.5f&&z<3.25f || z>=7.5f&&z<8.6f)
                    .WithButton(MouseButton.Left,z>1.8f&&z<3.28f || z>=6.45f&&z<8.6f || z>10.55f);
            }
            if(b.tactical){
                key.Set(Key.Tab,t>=.25f && t<1.55f);
                key.Set(Key.M,t>=1.8f && t<1.96f || t>=3.5f && t<3.66f || t>=4.7f && t<4.86f);
                key.Set(Key.Escape,t>=3.1f && t<3.26f);
            }else if(b.boardTest){
                key.Set(Key.Tab,t>=.5f && t<1.3f);
                if(phase==Phase.Podium){
                    float unit=Mathf.Min(Screen.width/1440f,Screen.height/900f);
                    mouse.position=new Vector2(Screen.width*.5f-225*unit,Screen.height*.5f-260*unit);
                    mouse=mouse.WithButton(MouseButton.Left,remaining<Intermission-2);
                }
            }
            InputSystem.QueueStateEvent(b.keys,key);InputSystem.QueueStateEvent(b.pointer,mouse);
        }
        void LateUpdate()
        {
            UpdateCockpit();
            Track b=track;if(b==null)return;
            float t=Time.realtimeSinceStartup-b.delay;
            double now=(double)Stopwatch.GetTimestamp()/Stopwatch.Frequency;
            if(t>=1.5f){
                if(Application.isFocused)b.foreground++;
                if(!b.measuring){b.measuring=true;b.startGC=GC.CollectionCount(0);}
                else if(b.count<b.ms.Length){
                    float step=(float)((now-b.last)*1000);
                    b.ms[b.count++]=step;
                    if(step>b.peak){b.peak=step;b.peakAt=b.count;}
                    if(step>14 && b.slowCount<b.markers.Length){
                        int i=b.slowCount++;
                        b.markers[i]=b.count;
                        b.spikes[i]=new Vector4(t,step,me==null?-1:me.hp,GC.CollectionCount(0)-b.startGC);
                    }
                }
            }
            b.last=now;
            if(b.tactical && phase==Phase.Match && !pause){
                if(boardCached){
                    if(mapOpen)b.pinnedFrames++;else b.tabFrames++;
                    if(mapOpen && b.closedWithEsc && t>=3.5f && t<4.7f)b.reopenedWithM=true;
                }else{
                    if(t>=3.1f && t<3.5f && b.pinnedFrames>0)b.closedWithEsc=true;
                    if(t>=4.7f && b.reopenedWithM)b.closedWithM=true;
                }
            }
            if(t>=1.5f)perf?.Sample(t);
            if(me!=null && me.Alive && phase==Phase.Match){
                b.maxRoll=Mathf.Max(b.maxRoll,Mathf.Abs(Mathf.DeltaAngle(view.transform.eulerAngles.z,0)));
                b.maxOffset=Mathf.Max(b.maxOffset,Vector3.Distance(view.transform.position,me.Eye));
                b.maxZoom=Mathf.Max(b.maxZoom,view.fieldOfView-baseFov);
                b.viewError=Mathf.Max(b.viewError,Vector3.Angle(view.transform.forward,me.Aim));
                b.pace=Mathf.Max(b.pace,me.pace);b.ads|=me.focus;b.sprinting|=me.sprint;b.fired|=me.clip[0]<30;
                b.secondary|=me.gun==1;b.loaded|=me.reload>0;b.jumping|=me.fall>1;
            }
            if(b.images && t>=.85f+b.shot*.38f && t<b.until-.2f){
                if(b.armory && me!=null)
                    Debug.Log($"[ARMORY] t={t:F2} gun={me.gun} ammo={me.clip[me.gun]} ads={me.focus} reload={me.reload:F2}");
                ScreenCapture.CaptureScreenshot(Path.Combine(Directory.GetCurrentDirectory(),"frame-"+(++b.shot).ToString("D2")+".png"));
            }
            if(t<b.until)return;
            if(b.tactical)
                Debug.Log($"[TACTICAL] stage={stage} mode={matchMode} tab={b.tabUpdates}/{b.tabFrames} pinned={b.pinnedUpdates}/{b.pinnedFrames} base={b.baseBuilds} esc={b.closedWithEsc} m={b.closedWithM} missingGlyphs={b.missingGlyphs} spans={mapSpanCount}");
            int n=b.count;
            if(n>0){
                for(int i=0;i<b.slowCount;i++){
                    Vector4 s=b.spikes[i];
                    Debug.Log(FormattableString.Invariant($"[HITCH] frame={b.markers[i]} t={s.x:F3} durationMs={s.y:F2} hp={s.z} GC={s.w}"));
                }
                Array.Sort(b.ms,0,n);
                double sum=0,slow=0;int h=0,j=0,nt=Math.Max(1,(int)Math.Ceiling(n*.01));
                for(int i=0;i<n;i++){sum+=b.ms[i];if(i>=n-nt)slow+=b.ms[i];if(b.ms[i]>16.667f)h++;if(b.ms[i]>33.333f)j++;}
                Debug.Log(FormattableString.Invariant($"[METRICS] n={n} active={b.foreground} fps={1000*n/sum:F1} low1={1000*nt/slow:F1} ms50={b.ms[n/2]:F2} ms95={b.ms[(int)(n*.95)]:F2} ms99={b.ms[(int)(n*.99)]:F2} worst={b.ms[n-1]:F2} over16={h} over33={j} GC={GC.CollectionCount(0)-b.startGC} roll={b.maxRoll:F3} offset={b.maxOffset:F4} fovExtra={b.maxZoom:F2} viewErr={b.viewError:F2} sprint={b.sprinting} ads={b.ads} shot={b.fired} jump={b.jumping} secondary={b.secondary} reload={b.loaded} phase={phase} round={round}"));
            }
            StopTrack();Application.Quit();
        }
    }
}
