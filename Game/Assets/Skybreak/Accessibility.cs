using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static readonly Color BaseAcid=new Color32(208,248,76,255);
        static readonly Color BaseIce=new Color32(119,233,225,255);
        static readonly Color BaseRust=new Color32(255,101,58,255);
        static readonly string[] CrosshairColors={"跟随辅助色","白色","青色","黄色","紫色"};
        static readonly string[] CrosshairStyles={"经典十字","纯点","空心十字","T型","圆环点"};
        static readonly string[] VisionModes={"标准","红绿色觉","蓝黄色觉","高对比"};
        static readonly string[] CombatMusicNames={"仅大厅播放","含局内轻节奏"};
        static readonly string[] AudioProfileNames={"均衡标准","竞技脚步优先","影院重低音"};
        static readonly string[] ViewmodelStyleNames={"标准","紧凑低位","迷你竞技"};
        float crosshairSize=1;
        float musicVolume=.85f,sfxVolume=1f,ambientVolume=.85f,cueVolume=1f;
        int combatMusic,audioProfile,audioMuted,viewmodelStyle;
        int crosshairStyle,crosshairColor,visionMode,weaponSkinIndex,armoryWeapon;
        readonly int[] weaponSkins=new int[Weapons];
        readonly int[] weaponOptics=new int[Weapons];
        float previewYaw=-32f,previewPitch=6f,previewZoom=0f;
        bool previewDragging;
        Vector2 previewDragPos;
        float renderScalePercent=100;
        int rebindingRow=-1;
        int rebindCancelFrame=-1;
        InputActionRebindingExtensions.RebindingOperation rebindOperation;

        struct RebindRow
        {
            public string label,matchPath;
            public InputAction action;
            public int binding;
            public RebindRow(string label,InputAction action,int binding,string matchPath)
            {
                this.label=label;this.action=action;this.binding=binding;this.matchPath=matchPath;
            }
        }
        readonly List<RebindRow> rebindRows=new List<RebindRow>(10);

        Color HudAccent => visionMode==1?new Color32(86,180,233,255):
            visionMode==2?new Color32(213,94,0,255):
            visionMode==3?new Color32(255,255,0,255):BaseAcid;
        Color HudInfo => visionMode==1?new Color32(204,121,167,255):
            visionMode==2?new Color32(0,114,178,255):
            visionMode==3?new Color32(0,255,255,255):BaseIce;
        Color HudDanger => visionMode==1?new Color32(230,159,0,255):
            visionMode==2?new Color32(204,121,167,255):
            visionMode==3?new Color32(255,51,51,255):BaseRust;
        internal Color TeamColor(int faction)
        {
            bool blue=(faction&1)==0;
            if(visionMode==1)return blue?new Color32(86,180,233,255):new Color32(230,159,0,255);
            if(visionMode==2)return blue?new Color32(0,114,178,255):new Color32(213,94,0,255);
            if(visionMode==3)return blue?new Color32(0,230,255,255):new Color32(255,140,0,255);
            return blue?new Color32(72,216,232,255):new Color32(255,112,56,255);
        }
        Color CrosshairTint => crosshairColor==1?Color.white:
            crosshairColor==2?new Color32(0,230,255,255):
            crosshairColor==3?new Color32(255,230,0,255):
            crosshairColor==4?new Color32(210,120,255,255):HudAccent;
        public string CrosshairColorLabel => CrosshairColors[Mathf.Clamp(crosshairColor,0,CrosshairColors.Length-1)];
        public string CrosshairStyleLabel => CrosshairStyles[Mathf.Clamp(crosshairStyle,0,CrosshairStyles.Length-1)];
        public string VisionModeLabel => VisionModes[Mathf.Clamp(visionMode,0,VisionModes.Length-1)];
        public string ViewmodelStyleLabel => ViewmodelStyleNames[Mathf.Clamp(viewmodelStyle,0,ViewmodelStyleNames.Length-1)];
        public string WeaponSkinKey => WeaponSkinKeys[Mathf.Clamp(weaponSkinIndex,0,WeaponSkinKeys.Length-1)];
        public string WeaponSkinLabel => WeaponSkinNames[Mathf.Clamp(weaponSkinIndex,0,WeaponSkinNames.Length-1)];
        public int WeaponSkinOf(int w)=>weaponSkins[Mathf.Clamp(w,0,Weapons-1)];
        public int WeaponOpticOf(int w)=>(IsMelee(w)||IsGrenade(w)||w==WeaponPistol)?0:weaponOptics[Mathf.Clamp(w,0,Weapons-1)];
        public string WeaponSkinKeyOf(int w)=>WeaponSkinKeys[Mathf.Clamp(WeaponSkinOf(w),0,WeaponSkinKeys.Length-1)];
        public string WeaponSkinLabelOf(int w)=>WeaponSkinNames[Mathf.Clamp(WeaponSkinOf(w),0,WeaponSkinNames.Length-1)];
        public string WeaponOpticLabelOf(int w)
        {
            if(IsMelee(w))return "近战无倍镜";
            if(IsGrenade(w))return "投掷物无倍镜";
            if(w==WeaponPistol)return "手枪机瞄";
            int o=Mathf.Clamp(WeaponOpticOf(w),0,FeelSpring.OpticNames.Length-1);
            return o==0?FeelSpring.DefaultOpticLabel(w):FeelSpring.OpticNames[o];
        }
        public string RenderScaleLabel => Mathf.RoundToInt(renderScalePercent)+"%";

        void SetAllWeaponSkins(int idx)
        {
            weaponSkinIndex=Mathf.Clamp(idx,0,WeaponSkinKeys.Length-1);
            for(int i=0;i<Weapons;i++)weaponSkins[i]=weaponSkinIndex;
            ApplyWeaponSkin();
        }

        void RefreshTeamVisuals()
        {
            foreach(var p in roster)
                if(p.rig!=null)p.rig.SetFaction(VisualFaction(p),visionMode);
        }

        partial void ApplyAudioSettings()
        {
            if(!testing)AudioListener.volume=audioMuted==1?0f:Mathf.Clamp01(volume);
            if(sound!=null){
                sound.MusicLevel=Mathf.Clamp01(musicVolume);
                sound.SfxLevel=Mathf.Clamp01(sfxVolume);
                sound.AmbientLevel=Mathf.Clamp01(ambientVolume);
                sound.CueLevel=Mathf.Clamp01(cueVolume);
                sound.CombatMusicEnabled=combatMusic==1;
                sound.AudioProfile=Mathf.Clamp(audioProfile,0,AudioProfileNames.Length-1);
            }
        }

        partial void LoadAccessibilitySettings()
        {
            crosshairSize=Mathf.Clamp(PlayerPrefs.GetFloat("crosshairSize",1),.65f,1.8f);
            crosshairStyle=Mathf.Clamp(PlayerPrefs.GetInt("crosshairStyle",0),0,CrosshairStyles.Length-1);
            crosshairColor=Mathf.Clamp(PlayerPrefs.GetInt("crosshairColor",0),0,CrosshairColors.Length-1);
            visionMode=Mathf.Clamp(PlayerPrefs.GetInt("visionMode",0),0,VisionModes.Length-1);
            musicVolume=Mathf.Clamp01(PlayerPrefs.GetFloat("sky_musicVol",.85f));
            sfxVolume=Mathf.Clamp01(PlayerPrefs.GetFloat("sky_sfxVol",1f));
            ambientVolume=Mathf.Clamp01(PlayerPrefs.GetFloat("sky_ambVol",.85f));
            cueVolume=Mathf.Clamp01(PlayerPrefs.GetFloat("sky_cueVol",1f));
            combatMusic=Mathf.Clamp(PlayerPrefs.GetInt("sky_combatMusic",0),0,1);
            audioProfile=Mathf.Clamp(PlayerPrefs.GetInt("sky_audioProfile",0),0,AudioProfileNames.Length-1);
            audioMuted=Mathf.Clamp(PlayerPrefs.GetInt("sky_audioMuted",0),0,1);
            viewmodelStyle=Mathf.Clamp(PlayerPrefs.GetInt("sky_viewmodelStyle",0),0,ViewmodelStyleNames.Length-1);
            weaponSkinIndex=WeaponSkinIndexOf(PlayerPrefs.GetString("skybreak.weaponSkin",DefaultWeaponSkin));
            for(int i=0;i<Weapons;i++){
                weaponSkins[i]=WeaponSkinIndexOf(PlayerPrefs.GetString("sky_wskin_"+i,WeaponSkinKey));
                weaponOptics[i]=(IsMelee(i)||IsGrenade(i)||i==WeaponPistol)?0:Mathf.Clamp(PlayerPrefs.GetInt("sky_woptic_"+i,0),0,FeelSpring.OpticNames.Length-1);
            }
            renderScalePercent=PlayerPrefs.HasKey("renderScale")
                ? Mathf.Clamp(PlayerPrefs.GetInt("renderScale",100),70,100)
                : (preset==0?85:100);
            ApplyAccessibilityVideo();
            ApplyAudioSettings();
        }

        partial void SaveAccessibilitySettings()
        {
            if(testing)return;
            PlayerPrefs.SetFloat("crosshairSize",crosshairSize);
            PlayerPrefs.SetInt("crosshairStyle",crosshairStyle);
            PlayerPrefs.SetInt("crosshairColor",crosshairColor);
            PlayerPrefs.SetInt("visionMode",visionMode);
            PlayerPrefs.SetFloat("sky_musicVol",musicVolume);
            PlayerPrefs.SetFloat("sky_sfxVol",sfxVolume);
            PlayerPrefs.SetFloat("sky_ambVol",ambientVolume);
            PlayerPrefs.SetFloat("sky_cueVol",cueVolume);
            PlayerPrefs.SetInt("sky_combatMusic",combatMusic);
            PlayerPrefs.SetInt("sky_audioProfile",audioProfile);
            PlayerPrefs.SetInt("sky_audioMuted",audioMuted);
            PlayerPrefs.SetInt("sky_viewmodelStyle",viewmodelStyle);
            PlayerPrefs.SetString("skybreak.weaponSkin",WeaponSkinKey);
            for(int i=0;i<Weapons;i++){
                PlayerPrefs.SetString("sky_wskin_"+i,WeaponSkinKeyOf(i));
                PlayerPrefs.SetInt("sky_woptic_"+i,WeaponOpticOf(i));
            }
            PlayerPrefs.SetInt("renderScale",Mathf.RoundToInt(renderScalePercent));
            if(actions!=null)PlayerPrefs.SetString("inputOverrides",actions.SaveBindingOverridesAsJson());
        }

        partial void ApplyWeaponSkin()
        {
            if(gun==null)return;
            int w=ShowingArmoryPreview?armoryWeapon:(me!=null?me.gun:armoryWeapon);
            gun.SetSkin(WeaponSkinKeyOf(w));
        }

        partial void ApplyAccessibilityVideo()
        {
            var pipe=UniversalRenderPipeline.asset;
            if(!pipe)return;
            float target=Mathf.Clamp(renderScalePercent,70,100)/100f;
            if(Mathf.Abs(pipe.renderScale-target)>=0.001f)pipe.renderScale=target;
        }

        partial void ConfigureAccessibilityBindings()
        {
            walk.AddBinding("<Gamepad>/leftStick",groups:"Gamepad");
            look.AddBinding("<Gamepad>/rightStick",groups:"Gamepad");
            jump.AddBinding("<Gamepad>/buttonSouth",groups:"Gamepad");
            run.AddBinding("<Gamepad>/leftStickPress",groups:"Gamepad");
            crouchAction.AddBinding("<Gamepad>/buttonEast",groups:"Gamepad");
            reload.AddBinding("<Gamepad>/buttonWest",groups:"Gamepad");
            escape.AddBinding("<Gamepad>/start",groups:"Gamepad");
            scores.AddBinding("<Gamepad>/select",groups:"Gamepad");
            enter.AddBinding("<Gamepad>/buttonSouth",groups:"Gamepad");
            primary.AddBinding("<Gamepad>/dpad/left",groups:"Gamepad");
            second.AddBinding("<Gamepad>/dpad/up",groups:"Gamepad");
            third.AddBinding("<Gamepad>/dpad/right",groups:"Gamepad");
            fourth.AddBinding("<Gamepad>/dpad/down",groups:"Gamepad");
            quickSwitch.AddBinding("<Gamepad>/buttonNorth",groups:"Gamepad");
            inspect.AddBinding("<Gamepad>/rightStickPress",groups:"Gamepad");
            fire.AddBinding("<Gamepad>/rightTrigger",groups:"Gamepad");
            scope.AddBinding("<Gamepad>/leftTrigger",groups:"Gamepad");
            if(!testing){
                string json=PlayerPrefs.GetString("inputOverrides","");
                if(!string.IsNullOrEmpty(json))actions.LoadBindingOverridesFromJson(json);
            }
            rebindRows.Clear();
            rebindRows.Add(new RebindRow("前进",walk,1,"<Keyboard>"));
            rebindRows.Add(new RebindRow("后退",walk,2,"<Keyboard>"));
            rebindRows.Add(new RebindRow("左移",walk,3,"<Keyboard>"));
            rebindRows.Add(new RebindRow("右移",walk,4,"<Keyboard>"));
            rebindRows.Add(new RebindRow("跳跃",jump,0,"<Keyboard>"));
            rebindRows.Add(new RebindRow("冲刺",run,0,"<Keyboard>"));
            rebindRows.Add(new RebindRow("下蹲",crouchAction,0,"<Keyboard>"));
            rebindRows.Add(new RebindRow("开火",fire,0,"<Mouse>"));
            rebindRows.Add(new RebindRow("瞄准",scope,0,"<Mouse>"));
            rebindRows.Add(new RebindRow("换弹",reload,0,"<Keyboard>"));
            rebindRows.Add(new RebindRow("快速切枪",quickSwitch,0,"<Keyboard>"));
            rebindRows.Add(new RebindRow("检视甩刀",inspect,0,"<Keyboard>"));
        }

        public int RebindCount => rebindRows.Count;
        public bool IsRebinding => rebindOperation!=null;
        public string RebindLabel(int row)
        {
            if(row<0 || row>=rebindRows.Count)return "";
            if(row==rebindingRow)return "按下新键位...";
            var entry=rebindRows[row];
            string path=entry.action.bindings[entry.binding].effectivePath;
            if(string.IsNullOrEmpty(path))return "未设置";
            return InputControlPath.ToHumanReadableString(path,InputControlPath.HumanReadableStringOptions.OmitDevice);
        }
        public string RebindName(int row) => row>=0 && row<rebindRows.Count?rebindRows[row].label:"";
        public void BeginRebind(int row)
        {
            if(row<0 || row>=rebindRows.Count)return;
            CancelRebind();
            var entry=rebindRows[row];
            rebindingRow=row;
            rebindOperation=entry.action.PerformInteractiveRebinding(entry.binding)
                .WithControlsHavingToMatchPath(entry.matchPath)
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnCancel(op=>FinishRebind(op,false))
                .OnComplete(op=>FinishRebind(op,true));
            rebindOperation.Start();
        }
        void FinishRebind(InputActionRebindingExtensions.RebindingOperation operation,bool apply)
        {
            if(apply && operation.selectedControl!=null){
                var entry=rebindRows[rebindingRow];
                entry.action.ApplyBindingOverride(entry.binding,operation.selectedControl.path);
                SaveAccessibilityBindings();
            }else{
                rebindCancelFrame=Time.frameCount;
            }
            operation.Dispose();rebindOperation=null;rebindingRow=-1;
        }
        partial void ReleaseAccessibility() => CancelRebind();
        partial void ResetMenuRebind()
        {
            CancelRebind();
            rebindMode=false;
        }
        partial void ConsumeRebindEscape(ref bool consumed)
        {
            if(IsRebinding){
                CancelRebind();
                consumed=true;
            }else if(rebindCancelFrame==Time.frameCount){
                consumed=true;
            }
        }
        public void CancelRebind()
        {
            if(rebindOperation!=null)rebindOperation.Cancel();
        }
        public void ResetRebinds()
        {
            CancelRebind();
            if(actions!=null)actions.RemoveAllBindingOverrides();
            SaveAccessibilityBindings();
        }
        void SaveAccessibilityBindings()
        {
            if(testing || actions==null)return;
            PlayerPrefs.SetString("inputOverrides",actions.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }
    }
}
