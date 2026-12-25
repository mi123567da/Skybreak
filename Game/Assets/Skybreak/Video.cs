using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static readonly string[] Presets={"性能","均衡","精细"};
        static readonly string[] Limits={"垂直同步","不限帧","60 FPS","90 FPS","120 FPS","144 FPS","165 FPS","240 FPS"};
        static readonly int[] FrameCaps={-1,-1,60,90,120,144,165,240};
        int preset=1, limit=5, page, monitor;
        readonly float[] frameWindow=new float[1024], orderedWindow=new float[1024];
        int frameCount, cursor;
        float sampleAge;
        string frameText="", tailText="";
        bool unfocused;
        partial void ConfigureVideo()
        {
            // Menus use explicit rectangles. No per-event GUILayout tree is required.
            useGUILayout=false;
            bool test=Option("-skyTrack")!="" || Option("-skyProbe")!="";
            if(!test){
#if UNITY_ANDROID || UNITY_IOS
                preset=Mathf.Clamp(PlayerPrefs.GetInt("pcTier",0),0,2);
                limit=Mathf.Clamp(PlayerPrefs.GetInt("pcSync",2),0,FrameCaps.Length-1);
#else
                preset=Mathf.Clamp(PlayerPrefs.GetInt("pcTier",1),0,2);
                limit=Mathf.Clamp(PlayerPrefs.GetInt("pcSync",5),0,FrameCaps.Length-1);
#endif
                monitor=Mathf.Clamp(PlayerPrefs.GetInt("stats",0),0,1);
                weaponMotion=SafePreference(PlayerPrefs.GetFloat("motion",.40f),.40f,0,1);
                flashLevel=SafePreference(PlayerPrefs.GetFloat("flashes",.32f),.32f,0,1);
                adsMultiplier=SafePreference(PlayerPrefs.GetFloat("adsSens",.70f),.70f,.25f,1.2f);
                zoomAmount=SafePreference(PlayerPrefs.GetFloat("zoom",15),15,0,22);
            }else{
                if(int.TryParse(Option("-tier"),out int choice))preset=Mathf.Clamp(choice,0,2);
                if(int.TryParse(Option("-pacing"),out int sync))limit=Mathf.Clamp(sync,0,FrameCaps.Length-1);
                if(Option("-skyTrack")=="inspect")monitor=1;
                if(Option("-steady")=="yes")flashLevel=weaponMotion=zoomAmount=0;
            }
#if UNITY_ANDROID || UNITY_IOS
            QualitySettings.maxQueuedFrames=2;
#else
            QualitySettings.maxQueuedFrames=1;
#endif
            SetPacing();
            ApplyPreset();
            // Avoid building a full managed call stack on every routine elimination.
            Application.SetStackTraceLogType(LogType.Log,StackTraceLogType.None);
        }

        partial void SettingsPage()
        {
            if(int.TryParse(Option("-page"),out int section))page=Mathf.Clamp(section,0,4);
        }

        GameObject armoryBackdrop;
        Texture2D armoryBackdropTex;
        Material armoryBackdropMat;

        void EnsureArmoryBackdrop()
        {
            if(armoryBackdrop!=null || gunCam==null)return;
            const int tw=256,th=144;
            armoryBackdropTex=new Texture2D(tw,th,TextureFormat.RGBA32,false){
                name="ArmoryBackdropGrad",
                wrapMode=TextureWrapMode.Clamp,
                filterMode=FilterMode.Bilinear
            };
            var px=new Color32[tw*th];
            // 深色摄影棚纯色渐变 + 柔和径向柔光聚焦左侧枪械，微透环境色温形成模糊虚化层次
            var edgeCol=new Color(.055f,.075f,.105f,.94f);
            var midCol=new Color(.095f,.130f,.172f,.90f);
            var spotCol=new Color(.175f,.240f,.305f,.86f);
            var topMist=new Color(.115f,.160f,.215f,.89f);
            for(int y=0;y<th;y++){
                float v=(y+.5f)/th;
                float vertGrad=Mathf.SmoothStep(0f,1f,v);
                for(int x=0;x<tw;x++){
                    float u=(x+.5f)/tw;
                    float dx=(u-.67f)*1.35f;
                    float dy=(v-.50f)*1.05f;
                    float dist=Mathf.Sqrt(dx*dx+dy*dy);
                    float spot=Mathf.Exp(-dist*dist*3.1f);
                    float ex=(u-.62f)*1.6f;
                    float ey=(v-.50f)*1.55f;
                    float vig=Mathf.Clamp01(Mathf.Sqrt(ex*ex+ey*ey)*.78f);
                    var baseCol=Color.Lerp(edgeCol,topMist,vertGrad*.65f);
                    baseCol=Color.Lerp(baseCol,midCol,1f-vig*.85f);
                    var finalCol=Color.Lerp(baseCol,spotCol,spot*.92f);
                    float bottomShade=Mathf.Clamp01((.20f-v)/.20f);
                    finalCol=Color.Lerp(finalCol,edgeCol,bottomShade*.45f);
                    finalCol.a=Mathf.Clamp01(Mathf.Lerp(.86f,.95f,vig*.75f+bottomShade*.25f));
                    px[y*tw+x]=finalCol;
                }
            }
            armoryBackdropTex.SetPixels32(px);
            armoryBackdropTex.Apply(false,true);

            Shader unlit=RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Unlit","armory backdrop");
            armoryBackdropMat=new Material(unlit){name="Armory / Soft Gradient Backdrop"};
            armoryBackdropMat.SetTexture("_BaseMap",armoryBackdropTex);
            armoryBackdropMat.SetColor("_BaseColor",Color.white);
            armoryBackdropMat.SetFloat("_Surface",1f);
            armoryBackdropMat.SetFloat("_Blend",0f);
            armoryBackdropMat.SetInt("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            armoryBackdropMat.SetInt("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            armoryBackdropMat.SetInt("_ZWrite",0);
            armoryBackdropMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            armoryBackdropMat.renderQueue=2950;

            armoryBackdrop=GameObject.CreatePrimitive(PrimitiveType.Quad);
            armoryBackdrop.name="ArmoryBackdrop";
            armoryBackdrop.layer=8;
            var col=armoryBackdrop.GetComponent<Collider>();
            if(col!=null)Destroy(col);
            var mr=armoryBackdrop.GetComponent<MeshRenderer>();
            mr.sharedMaterial=armoryBackdropMat;
            mr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows=false;
            mr.lightProbeUsage=UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage=UnityEngine.Rendering.ReflectionProbeUsage.Off;
            armoryBackdrop.transform.SetParent(gunCam.transform,false);
            armoryBackdrop.transform.localPosition=new Vector3(0f,0f,4.5f);
            armoryBackdrop.transform.localRotation=Quaternion.identity;
            armoryBackdrop.SetActive(false);
        }

        partial void SetArmoryBackdrop(bool visible)
        {
            if(visible){
                EnsureArmoryBackdrop();
                if(armoryBackdrop==null || gunCam==null)return;
                float h=2f*4.5f*Mathf.Tan(gunCam.fieldOfView*.5f*Mathf.Deg2Rad)*1.08f;
                float w=h*Mathf.Max(1f,gunCam.aspect)*1.08f;
                armoryBackdrop.transform.localScale=new Vector3(w,h,1f);
                if(!armoryBackdrop.activeSelf)armoryBackdrop.SetActive(true);
            }else if(armoryBackdrop!=null && armoryBackdrop.activeSelf){
                armoryBackdrop.SetActive(false);
            }
        }
        void SetPacing()
        {
            QualitySettings.vSyncCount=limit==0 && !unfocused ? 1:0;
            Application.targetFrameRate=unfocused ? (hosting||client?60:30):FrameCaps[limit];
        }
        partial void FocusVideo(bool focused)
        {
            unfocused=!focused;
            SetPacing();
            ClearStats();
        }
        Volume ultraVolume;
        VolumeProfile ultraProfile;
        void ApplyUltraPostProcess()
        {
            bool ultra=preset==2 && !testing;
            if(view!=null){
                view.allowHDR=ultra;
                var vd=view.GetUniversalAdditionalCameraData();
                if(vd!=null)vd.renderPostProcessing=ultra;
            }
            if(gunCam!=null){
                gunCam.allowHDR=false;
                var gd=gunCam.GetUniversalAdditionalCameraData();
                if(gd!=null)gd.renderPostProcessing=false;
            }
            if(ultra && ultraVolume==null && view!=null){
                var go=new GameObject("Skybreak Ultra PostProcess");
                go.transform.SetParent(transform,false);
                ultraVolume=go.AddComponent<Volume>();
                ultraVolume.isGlobal=true;
                ultraVolume.priority=1f;
                ultraProfile=ScriptableObject.CreateInstance<VolumeProfile>();
                var tone=ultraProfile.Add<Tonemapping>(true);
                tone.mode.Override(TonemappingMode.ACES);
                var bloom=ultraProfile.Add<Bloom>(true);
                bloom.threshold.Override(1.15f);
                bloom.intensity.Override(0.22f);
                bloom.scatter.Override(0.55f);
                bloom.highQualityFiltering.Override(false);
                ultraVolume.sharedProfile=ultraProfile;
            }
            if(ultraVolume!=null)ultraVolume.enabled=ultra;
        }
        float presetRenderScale=1f;
        void ApplyPreset()
        {
            var pipe=UniversalRenderPipeline.asset;
            if(pipe){
#if UNITY_ANDROID || UNITY_IOS
                float targetH=preset==0?720f:preset==1?900f:1080f;
                float capScale=preset==0?.78f:preset==1?.90f:1f;
                presetRenderScale=Mathf.Clamp(targetH/Mathf.Max(1f,Screen.height),0.45f,capScale);
                pipe.msaaSampleCount=preset==2?2:1;
                pipe.shadowDistance=preset==0?0:preset==1?26:38;
                pipe.mainLightShadowmapResolution=preset==2?1024:512;
                pipe.shadowCascadeCount=1;
#else
                presetRenderScale=preset==0?.85f:1f;
                pipe.msaaSampleCount=preset==0?2:4;
                pipe.shadowDistance=preset==0?36:preset==1?48:58;
                pipe.mainLightShadowmapResolution=preset==2?4096:2048;
                pipe.shadowCascadeCount=2;
#endif
                ApplyAccessibilityVideo();
            }
            ApplyUltraPostProcess();
        }
        partial void ConfigureCameras()
        {
            foreach(var camera in new[]{view,gunCam}){
                camera.allowHDR=false;
                var data=camera.GetUniversalAdditionalCameraData();
                data.requiresDepthTexture=false;
                data.requiresColorTexture=false;
                data.renderPostProcessing=false;
                data.renderShadows=camera==view;
            }
            ApplyUltraPostProcess();
            ApplyComfort();
        }
        partial void ReleaseVideo()
        {
            if(ultraVolume!=null){Destroy(ultraVolume.gameObject);ultraVolume=null;}
            if(ultraProfile!=null){Destroy(ultraProfile);ultraProfile=null;}
            if(armoryBackdrop!=null){Destroy(armoryBackdrop);armoryBackdrop=null;}
            if(armoryBackdropMat!=null){Destroy(armoryBackdropMat);armoryBackdropMat=null;}
            if(armoryBackdropTex!=null){Destroy(armoryBackdropTex);armoryBackdropTex=null;}
        }
        void ApplyComfort()
        {
            gun.Motion=weaponMotion;
            gun.Flash=effects.Flash=flashLevel;
            gun.ViewmodelStyle=viewmodelStyle;
        }
        partial void SaveVideo()
        {
            PlayerPrefs.SetInt("pcTier",preset);
            PlayerPrefs.SetInt("pcSync",limit);
            PlayerPrefs.SetInt("stats",monitor);
            PlayerPrefs.SetFloat("motion",weaponMotion);
            PlayerPrefs.SetFloat("flashes",flashLevel);
            PlayerPrefs.SetFloat("adsSens",adsMultiplier);
            PlayerPrefs.SetFloat("zoom",zoomAmount);
        }

        void ClearStats()
        {
            frameCount=cursor=0;
            sampleAge=0;
            frameText=tailText="";
        }
        bool wasFullscreen;
        void SetScreenMode(bool fullscreen)
        {
            var screen=Screen.mainWindowDisplayInfo;
            if(screen.width<=0 || screen.height<=0)return;
            if(fullscreen)Screen.SetResolution(screen.width,screen.height,FullScreenMode.FullScreenWindow);
            else{
                int w=Mathf.Min(1600,Mathf.RoundToInt(screen.width*.84f),Mathf.RoundToInt(screen.height*1.45f));
                Screen.SetResolution(w,Mathf.RoundToInt(w*9f/16),FullScreenMode.Windowed);
            }
        }
        partial void UpdateVideo()
        {
            // Alt+Enter can carry a 16:10 window resolution into a 16:9 desktop.
            // Request the native client area once on entering fullscreen, including on startup.
            if(!testing && !Application.isEditor){
                bool fullscreen=Screen.fullScreen;
                if(fullscreen && !wasFullscreen)SetScreenMode(true);
                wasFullscreen=fullscreen;
                if(Keyboard.current?.f11Key.wasPressedThisFrame==true)SetScreenMode(!fullscreen);
            }
            if(!testing && Keyboard.current?.f3Key.wasPressedThisFrame==true){
                monitor=1-monitor;
                ClearStats();
                PlayerPrefs.SetInt("stats",monitor);
            }
            if(monitor==0 || phase!=Phase.Match || pause || unfocused)return;
            float dt=Time.unscaledDeltaTime;
            if(dt<=0)return;
            sampleAge+=dt;
            frameWindow[cursor]=dt*1000;
            cursor=(cursor+1)%frameWindow.Length;
            frameCount=Math.Min(frameCount+1,frameWindow.Length);
            if(sampleAge<.4f)return;
            sampleAge=0;
            float ms=0;int n=0;
            while(n<frameCount && ms<2000){
                int index=(cursor-1-n+frameWindow.Length)%frameWindow.Length;
                float v=frameWindow[index];orderedWindow[n++]=v;ms+=v;
            }
            Array.Sort(orderedWindow,0,n);
            int slow=Math.Max(1,(int)Math.Ceiling(n*.01));float tail=0;
            for(int i=n-slow;i<n;i++)tail+=orderedWindow[i];
            frameText=$"{n*1000/ms:0}  FPS      {ms/n:0.00} ms";
            tailText=$"1% LOW    {slow*1000/tail:0}     /     P99    {orderedWindow[(int)(n*.99)]:0.0} ms";
        }
        void DrawVideoStats()
        {
            if(monitor==0||frameCount==0 || phase!=Phase.Match || pause)return;
            Box(36,78,276,102,A(Ink,.82f));
            Txt(frameText,50,80,249,30,19,Acid,0,1);
            Txt(tailText,50,107,248,25,15,Paper);
            Box(50,149,246,1,A(Paper,.25f));
            for(int i=0;i<82 && i<frameCount;i++){
                float v=frameWindow[(cursor-1-i+frameWindow.Length)%frameWindow.Length];
                float h=Mathf.Min(34,v*1.2f);
                Box(293-i*3,169-h,2,h,v>33.34f?Rust:v>16.7f?Acid:Ice);
            }
        }
    }
}
