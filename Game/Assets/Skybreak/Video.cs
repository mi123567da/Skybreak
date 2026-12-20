using System;
using UnityEngine;
using UnityEngine.InputSystem;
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
                preset=Mathf.Clamp(PlayerPrefs.GetInt("pcTier",1),0,2);
                limit=Mathf.Clamp(PlayerPrefs.GetInt("pcSync",5),0,FrameCaps.Length-1);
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
            QualitySettings.maxQueuedFrames=1;
            SetPacing();
            ApplyPreset();
            // Avoid building a full managed call stack on every routine elimination.
            Application.SetStackTraceLogType(LogType.Log,StackTraceLogType.None);
        }

        partial void SettingsPage()
        {
            if(int.TryParse(Option("-page"),out int section))page=Mathf.Clamp(section,0,3);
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
        void ApplyPreset()
        {
            var pipe=UniversalRenderPipeline.asset;
            if(!pipe)return;
            pipe.renderScale=preset==0?.85f:1;
            pipe.msaaSampleCount=preset==0?2:4;
            pipe.shadowDistance=preset==0?36:preset==1?48:58;
            pipe.mainLightShadowmapResolution=preset==2?4096:2048;
            pipe.shadowCascadeCount=2;
            ApplyAccessibilityVideo();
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
            ApplyComfort();
        }
        void ApplyComfort()
        {
            gun.Motion=weaponMotion;
            gun.Flash=effects.Flash=flashLevel;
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
