using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Skybreak
{
    // The presentation and the listen server share this clock. Clients never decide hits.
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed partial class Relay : MonoBehaviour
    {
        enum Phase { Home, Connect, Match, Podium }
        enum Panel { Main, Room, Join, Controls, Settings, Maps }
        const float RoundLength = 300, Intermission = 9;
        const int Capacity = 8;
        static readonly string[] Callsigns = { "ROOK", "KITE", "JUNO", "EMBER", "ONYX", "AXIS", "SWIFT", "ECHO" };
        const int Weapons=4, StageCount=5;
        static readonly string[] Models={"AX-30","SG-7","VX-45","MR-12"};
        static readonly string[] Classes={"自动步枪","霰弹枪","冲锋枪","精确步枪"};
        static readonly string[] Maps={"中继站","锻造厂","临港码头","穹顶花园","深层仓库"};
        static readonly string[] Sectors={"RELAY 09","FOUNDRY 17","HARBOR 24","EDEN 31","VAULT 05"};
        internal const string DefaultWeaponSkin="GunFinish";
        internal static readonly string[] WeaponSkinKeys={
            "GunFinish",
            "GunFinish_ForgeSignal",
            "GunFinish_Saltline",
            "GunFinish_Nightfall"
        };
        internal static readonly string[] WeaponSkinNames={
            "默认涂装",
            "锻炉警戒",
            "盐线陶瓷",
            "夜幕守卫"
        };
        internal static string NormalizeWeaponSkinKey(string key)
        {
            if(!string.IsNullOrEmpty(key)){
                for(int i=0;i<WeaponSkinKeys.Length;i++)
                    if(string.Equals(WeaponSkinKeys[i],key,StringComparison.Ordinal))return WeaponSkinKeys[i];
            }
            return DefaultWeaponSkin;
        }
        internal static int WeaponSkinIndexOf(string key)
        {
            string normalized=NormalizeWeaponSkinKey(key);
            for(int i=0;i<WeaponSkinKeys.Length;i++)
                if(WeaponSkinKeys[i]==normalized)return i;
            return 0;
        }
        static readonly int[] Mag = {30,7,40,12};
        static readonly float[] Delay = {.108f,.78f,.075f,.31f}, ReloadTime = {1.55f,2.12f,1.38f,1.88f};
        int choice, stage;
        bool navReady;
        void SelectStage(int index)
        {
            index=Mathf.Clamp(index,0,StageCount-1);
            if(stage==index && starts!=null && starts.Length>=2)return;
            LoadStage(index);
            stage=index;
            navReady=false;
        }
        partial void LoadStage(int index);
        partial void StageCamera();
        partial void MapShortcut();
        public struct Intent
        {
            public Vector2 axis;
            public float yaw,pitch;
            public bool sprint, jump, attack, focus, reload;
            public int gun;
        }

        sealed class Pilot
        {
            public int id,peer,life,kills,deaths,hp,gun,streak;
            public int[] clip=new int[Weapons], stock=new int[Weapons];
            public bool held;
            public float yaw,pitch,fall,cool,shield,respawn,reload,sinceHurt,pace,steps,lastPacket;
            public Vector3 move, targetPos, correction;
            public float targetYaw,targetPitch;
            public string name;
            public bool tap, bot, sprint, focus, grounded, received;
            public Intent command, press;
            public JumpAssist jump;
            public CharacterController motor;
            public OperatorRig rig;
            public Brain brain;
            public Transform body;
            public Vector3 Pos => body.position;
            public Vector3 Eye => Pos + Vector3.up * 1.59f;
            public Vector3 Aim => Quaternion.Euler(pitch,yaw,0) * Vector3.forward;
            public bool Alive => hp>0;
            public void Place(Vector3 at)
            {
                motor.enabled=false; body.position=at; targetPos=at;
                if(Alive) motor.enabled=true;
                correction=Vector3.zero;
            }
        }

        readonly List<Pilot> roster=new List<Pilot>(Capacity);
        readonly CombatFeedback combatFeedback=new CombatFeedback();
        readonly FeelSpring feel=new FeelSpring();
        Pilot me;
        Phase phase;
        Panel panel;
        bool pause, hosting, client, firstRunIntro;
        bool playing => phase==Phase.Match || phase==Phase.Podium;
        int botCount=3, practiceBots=3, goal=12, difficulty=1, matchDifficulty, round, nextId, selected;
        float remaining, ad, swapDelay, lastNet, packetTimer, mouseGuard;
        float adsMultiplier=.70f, zoomAmount=15, weaponMotion=.4f, flashLevel=.32f;
        float focusPhase, respawnFade;
        float damageFx, fragFx, hitFx, hurtAngle, sensitivity, volume, baseFov, readyNotice;
        string winner="", killer="", fragLabel="", notice="", playerName, address, localAddress;
        bool headFx, killFx;
        Camera view, gunCam;
        ViewGun gun;
        Soundscape sound;
        ImpactFX effects;
        ArenaNav nav;
        Vector3[] starts;
        Transform map;
        System.Random rng=new System.Random();
        float Rand(float low,float high)=>Mathf.Lerp(low,high,(float)rng.NextDouble());
        InputActionMap actions;
        InputAction walk,look,jump,fire,scope,run,reload,primary,second,third,fourth,wheel,escape,scores,enter;
        Vector2 mouseTurn;
        float Dt => Mathf.Min(.055f,Time.deltaTime);
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Load() => new GameObject("SKYBREAK // Relay 09").AddComponent<Relay>();
        void Start()
        {
            Application.runInBackground=true;
            ConfigureVideo();
            LoadAccessibilitySettings();
            Physics.IgnoreLayerCollision(9,9);
            difficulty=Mathf.Clamp(PlayerPrefs.GetInt("skill",1),0,2);
            practiceBots=Mathf.Clamp(PlayerPrefs.GetInt("opponents",3),1,7);
            sensitivity=SafePreference(PlayerPrefs.GetFloat("sens",.105f),.105f,.025f,.30f);
            baseFov=SafePreference(PlayerPrefs.GetFloat("fov",68),68,58,85);
            volume=SafePreference(PlayerPrefs.GetFloat("gain",.62f),.62f,0,1);
            AudioListener.volume=volume;
            playerName=CleanName(PlayerPrefs.GetString("callsign","PILOT-"+rng.Next(100,1000)));
            address=SafeAddress(PlayerPrefs.GetString("address","127.0.0.1"));
            localAddress=Addresses();
            map=new GameObject("Relay 09").transform;
            view=new GameObject("Pilot Camera").AddComponent<Camera>(); view.tag="MainCamera";
            view.gameObject.AddComponent<AudioListener>();
            view.nearClipPlane=.125f; view.farClipPlane=550;
            view.cullingMask=~(1<<8);
            var worldData=view.GetUniversalAdditionalCameraData();
            worldData.renderPostProcessing=false;
            firstRunIntro=PlayerPrefs.GetInt("introSeen",0)==0;
            choice=Mathf.Clamp(PlayerPrefs.GetInt("stage",0),0,StageCount-1);
            if(Option("-skyProbe")!="" || Option("-skyTrack")!=""){
                if(!int.TryParse(Option("-stage"),out choice))choice=0;
                choice=Mathf.Clamp(choice,0,StageCount-1);
            }
            Skyline.Build(map,view);
            SelectStage(choice);
            Physics.SyncTransforms();
            nav=new ArenaNav();
            gunCam=new GameObject("View model").AddComponent<Camera>();
            gunCam.transform.SetParent(view.transform,false); gunCam.cullingMask=1<<8;
            gunCam.nearClipPlane=.025f; gunCam.farClipPlane=6;
            var gunData=gunCam.GetUniversalAdditionalCameraData();
            gunData.renderType=CameraRenderType.Overlay;
            worldData.cameraStack.Add(gunCam);
            var holder=new GameObject("Loadout"); holder.transform.SetParent(view.transform,false);
            gun=holder.AddComponent<ViewGun>(); ApplyWeaponSkin(); gun.Init(view);
            effects=gameObject.AddComponent<ImpactFX>(); effects.Init();
            sound=gameObject.AddComponent<Soundscape>(); sound.Init();
            Bind();
            ConfigureCameras();
            Home();
            StartupOptions();
            StartTrack();
        }
        partial void ConfigureVideo();
        partial void ConfigureCameras();
        partial void SaveVideo();
        partial void UpdateVideo();
        partial void FocusVideo(bool focused);
        partial void LoadAccessibilitySettings();
        partial void SaveAccessibilitySettings();
        partial void ConfigureAccessibilityBindings();
        partial void ApplyAccessibilityVideo();
        partial void ApplyWeaponSkin();
        partial void ReleaseAccessibility();
        partial void ResetMenuRebind();
        partial void ConsumeRebindEscape(ref bool consumed);
        partial void StartTrack();
        partial void StopTrack();
        partial void ReleaseHud();
        partial void CheckBoardExit();
        void Bind()
        {
            actions=new InputActionMap("Relay");
            walk=actions.AddAction("Move",InputActionType.Value);
            walk.AddCompositeBinding("2DVector").With("Up","<Keyboard>/w").With("Down","<Keyboard>/s")
                .With("Left","<Keyboard>/a").With("Right","<Keyboard>/d");
            look=actions.AddAction("Look",InputActionType.PassThrough,"<Mouse>/delta");
            InputAction Key(string path) => actions.AddAction(path,InputActionType.Button,"<Keyboard>/"+path);
            jump=Key("space"); run=Key("leftShift"); reload=Key("r"); escape=Key("escape");
            primary=Key("1"); second=Key("2"); third=Key("3"); fourth=Key("4"); scores=Key("tab"); enter=Key("enter");
            fire=actions.AddAction("Fire",InputActionType.Button,"<Mouse>/leftButton");
            scope=actions.AddAction("Aim",InputActionType.Button,"<Mouse>/rightButton");
            wheel=actions.AddAction("Cycle",InputActionType.PassThrough,"<Mouse>/scroll/y");
            ConfigureAccessibilityBindings();
            actions.Enable();
        }
        void OnDestroy()
        {
            StopBattleRecord("destroyed");
            ReleaseAccessibility(); StopTrack(); ReleaseHud(); Disconnect(); actions?.Dispose(); Cursor.lockState=CursorLockMode.None; Cursor.visible=true;
        }
        void OnApplicationQuit()
        {
            EasyTierBridge.Stop();
            if(actions!=null && !testing)Save();
        }
        void OnApplicationFocus(bool focused)
        {
            if(actions!=null && !testing)FocusVideo(focused);
            if(!focused && actions!=null && !testing)Save();
            if (!focused && phase==Phase.Match && !testing && !pause) Pause(true);
        }
        void CursorMode(bool aim)
        {
            Cursor.lockState=aim&&!testing ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible=!aim && !testing;
            mouseGuard=Time.unscaledTime+.17f;
        }
        void Pause(bool on)
        {
            pause=on; mouseTurn=Vector2.zero;
            if(on && me!=null){
                me.focus=false;me.command.focus=false;me.press.focus=false;focusPhase=0;
            }
            ResetMenuRebind();
            CursorMode(!on && phase==Phase.Match); panel=Panel.Main;
            sound.Cue("click");
        }
        void Save()
        {
            if(testing)return;
            choice=Mathf.Clamp(choice,0,StageCount-1);
            difficulty=Mathf.Clamp(difficulty,0,2);
            practiceBots=Mathf.Clamp(practiceBots,1,7);
            sensitivity=SafePreference(sensitivity,.105f,.025f,.30f);
            baseFov=SafePreference(baseFov,68,58,85);
            volume=SafePreference(volume,.62f,0,1);
            playerName=CleanName(playerName);
            address=SafeAddress(address);
            PlayerPrefs.SetInt("stage",choice);
            PlayerPrefs.SetInt("skill",difficulty);
            PlayerPrefs.SetInt("opponents",practiceBots);
            PlayerPrefs.SetString("callsign",playerName);
            PlayerPrefs.SetString("address",address);
            PlayerPrefs.SetFloat("sens",sensitivity);
            PlayerPrefs.SetFloat("gain",volume);
            PlayerPrefs.SetFloat("fov",baseFov);
            SaveVideo();
            SaveAccessibilitySettings();
            try{PlayerPrefs.Save();}
            catch(Exception){Debug.LogWarning("[Skybreak] Settings save skipped");}
        }
        void CompleteFirstRun(bool begin)
        {
            firstRunIntro=false;
            if(!testing){PlayerPrefs.SetInt("introSeen",1);PlayerPrefs.Save();}
            if(begin)Begin(false);
        }
        void Home(string reason="")
        {
            StopBattleRecord(string.IsNullOrEmpty(reason)?"home":reason);
            Disconnect();
            foreach(var p in roster) { nav.Forget(p.id); Destroy(p.body.gameObject); }
            roster.Clear(); me=null; feed.Clear(); combatFeedback.ResetAll();
            effects.ClearAll();
            if(client)goal=12;
            SelectStage(choice);
            phase=Phase.Home; panel=Panel.Main; pause=false; client=hosting=false;
            ResetMenuRebind();
            mouseTurn=Vector2.zero; feel.Reset();
            notice=reason;
            gun.gameObject.SetActive(false); gunCam.enabled=false;
            CursorMode(false); sound.Menu(true);
            MenuCamera();
        }
        void MenuCamera()
        {
            Vector3 eye=new Vector3(17.6f,9.18f,-16);
            view.transform.position=eye;
            view.transform.LookAt(new Vector3(-4,3.55f,-1));
            view.fieldOfView=52;
            if(stage!=0 || scenario=="detail")StageCamera();
        }
        void Begin(bool host)
        {
            Home(); Save(); hosting=host;
            if(starts==null || starts.Length<2){Home("场地资源不完整，请重新选择战场");return;}
            if(!navReady){nav.Bake(starts);navReady=true;}
            int opponents=host?botCount:practiceBots;
            matchDifficulty=difficulty;
            if(host && !OpenHost()) return;
            sound.Menu(false);
            nextId=0; round=0;
            me=AddPilot(++nextId,playerName,false,-1);
            for(int i=0;i<opponents;i++) AddPilot(++nextId,FreeCallsign(),true,-1);
            if(hosting)StartBattleRecord();
            Restart();
            Debug.Log("[Skybreak] "+(host?"Hosting":"Practice")+" bots="+opponents+" map starts="+starts.Length+" stage="+stage);
        }
        string FreeCallsign()
        {
            foreach(string code in Callsigns)
                if(!roster.Exists(p=>p.name==code))return code;
            return "BOT-"+(nextId+1);
        }
        Pilot AddPilot(int id,string name,bool bot,int peer)
        {
            var obj=new GameObject(name); obj.layer=9;
            var p=new Pilot{id=id,name=name,bot=bot,peer=peer,body=obj.transform,brain=new Brain()};
            p.motor=obj.AddComponent<CharacterController>();
            p.motor.radius=.36f; p.motor.height=1.8f; p.motor.center=new Vector3(0,.90f,0);
            p.motor.stepOffset=.32f; p.motor.skinWidth=.045f; p.motor.slopeLimit=46;
            p.motor.minMoveDistance=0; p.motor.enabled=false;
            if(peer!=-1 || bot) {
                var outfit=new GameObject("Armor"); outfit.transform.SetParent(p.body,false);
                p.rig=outfit.AddComponent<OperatorRig>(); p.rig.Init(id);
            }
            roster.Add(p);
            return p;
        }
        void Respawn(Pilot p)
        {
            float best=-1e8f; Vector3 pos=starts[0];
            foreach(var candidate in starts) {
                float value=Rand(0,2.2f), nearest=48;
                foreach(var other in roster)
                {
                    if(other==p || !other.Alive)continue;
                    float d=Vector3.Distance(other.Pos,candidate);
                    nearest=Mathf.Min(nearest,d);
                    if(d<19 && !Physics.Linecast(other.Eye,candidate+Vector3.up*1.55f,1,QueryTriggerInteraction.Ignore))value-=7;
                }
                value+=nearest;
                if(value>best){pos=candidate;best=value;}
            }
            p.held=p.tap=p.grounded=false;p.jump.Reset();p.life++;p.hp=100;
            for(int w=0;w<Weapons;w++){p.clip[w]=Mag[w];p.stock[w]=Mag[w]*(w==1?5:4);}
            if(p.bot)p.gun=(p.id+2)%Weapons;else if(p.life==1)p.gun=0;
            p.shield=2.1f;p.respawn=p.reload=p.fall=p.sinceHurt=p.streak=0;
            p.cool=.28f;p.move=Vector3.zero;p.pace=0;p.sprint=p.focus=false;
            if(p==me && p.life==1 && round==1 && starts.Length>=7)pos=starts[6];
            p.Place(pos+Vector3.up*.08f);
            p.yaw=Mathf.Atan2(-pos.x,-pos.z)*Mathf.Rad2Deg; p.pitch=0;
            p.command=new Intent {yaw=p.yaw,gun=p.gun};
            p.brain=new Brain(); nav.Forget(p.id);
            effects.Spawn(pos);
            if(hosting)RecordSpawn(p);
            if(p==me) FreshLife(p);
        }
        void FreshLife(Pilot p)
        {
            selected=p.gun; ad=focusPhase=swapDelay=damageFx=hitFx=fragFx=0; killer=""; combatFeedback.ResetAll();
            respawnFade=p.life>1?.22f:0;
            predictedShot=aimBloom=0; p.jump.Reset(); feel.Reset(); ResetInputClock();
            mouseGuard=Time.unscaledTime+.16f; sound.Cue("spawn");
        }
        void Restart()
        {
            phase=Phase.Match; remaining=RoundLength; winner=""; round++; feed.Clear(); combatFeedback.ResetAll();
            effects.ClearAll();
            foreach(var p in roster) p.hp=p.kills=p.deaths=0;
            RecordRoundStart();
            foreach(var p in roster) Respawn(p);
            // The podium and menu paths can return before the normal end-of-frame Present.
            // Publish spawn poses to both cameras in the same frame as the round change.
            mouseTurn=Vector2.zero;
            Present(0);
            CursorMode(!pause); readyNotice=4; packetTimer=MatchSnapshotPeriod;
            SendSnapshot();
        }
        static bool TiedForFirst(List<Pilot> ordered) =>
            ordered.Count>1 && ordered[0].kills==ordered[1].kills && ordered[0].deaths==ordered[1].deaths;
        void Finish()
        {
            var ordered=Ranks(); var first=ordered[0];
            bool tie=TiedForFirst(ordered);
            winner=tie?"平局":first.name;
            phase=Phase.Podium; remaining=Intermission; pause=false;panel=Panel.Main;packetTimer=.45f;
            CursorMode(false); if(!tie)sound.Cue(first==me?"victory":"down");
            RecordRoundEnd();
            Debug.Log("[Skybreak] Round "+round+" winnerSlot="+first.id+" kills="+first.kills);
            SendSnapshot();
        }
        List<Pilot> Ranks() => roster.OrderByDescending(p=>p.kills).ThenBy(p=>p.deaths).ThenBy(p=>p.id).ToList();
        Intent ReadControls(Pilot p)
        {
            var c=new Intent{yaw=p.yaw,pitch=p.pitch,gun=selected};
            mouseTurn=Vector2.zero;
            if(pause||!p.Alive||Time.unscaledTime<mouseGuard) return c;
            if(driver) return Drive(p);
            if(primary.WasPressedThisFrame())selected=0;
            if(second.WasPressedThisFrame())selected=1;
            if(third.WasPressedThisFrame())selected=2;
            if(fourth.WasPressedThisFrame())selected=3;
            float scroll=wheel.ReadValue<float>();
            if(Mathf.Abs(scroll)>.01f && swapDelay<=0) {selected=(selected+Weapons+(scroll>0?-1:1))%Weapons;swapDelay=.12f;}
            float lookScale=look.activeControl?.device is Gamepad ? 210f*Dt : sensitivity;
            float currentFov=FeelSpring.AdsFov(baseFov,zoomAmount,ad,p.gun);
            mouseTurn=look.ReadValue<Vector2>()*lookScale*FeelSpring.AdsSensitivityScale(baseFov,currentFov,adsMultiplier,ad);
            c.yaw=Mathf.Repeat(p.yaw+mouseTurn.x,360);
            c.pitch=Mathf.Clamp(p.pitch-mouseTurn.y,-85,85);
            c.axis=Vector2.ClampMagnitude(walk.ReadValue<Vector2>(),1);
            c.gun=selected;c.jump=jump.WasPressedThisFrame();
            c.attack=fire.IsPressed()||fire.WasPressedThisFrame();
            c.focus=scope.IsPressed();c.reload=reload.WasPressedThisFrame();
            c.sprint=run.IsPressed() && c.axis.y>0 && !c.focus && !c.attack;
            return c;
        }
        void Update()
        {
            if(actions==null)return;
            UpdateVideo();
            if(phase==Phase.Home && !pause && (!firstRunIntro || testing))MapShortcut();
            if(phase==Phase.Home && panel==Panel.Main && firstRunIntro && !testing){
                if(escape.WasPressedThisFrame()){CompleteFirstRun(false);return;}
                if(enter.WasPressedThisFrame()){CompleteFirstRun(true);return;}
            }
            if(escape.WasPressedThisFrame()){
                bool consumed=false;
                ConsumeRebindEscape(ref consumed);
                if(!consumed){
                    if(phase==Phase.Match && panel==Panel.Main) Pause(!pause);
                    else if(panel!=Panel.Main){if(panel==Panel.Settings)Save();ResetMenuRebind();panel=Panel.Main;}
                    else if(phase!=Phase.Home)Home();
                }
            }
            if(phase==Phase.Home && (panel==Panel.Main || panel==Panel.Maps) && enter.WasPressedThisFrame() && Keyboard.current?.altKey.isPressed!=true)Begin(false);
            if(wire!=null) NetworkTick();
            ProofTick();
            if(!playing){ if(phase==Phase.Home)SelectStage(choice);MenuCamera();return; }
            if(pause&&!hosting&&!client)return;
            float dt=Dt;
            respawnFade=Mathf.Max(0,respawnFade-dt);
            swapDelay-=dt; aimBloom=Mathf.Max(0,aimBloom-dt*3); damageFx-=dt;fragFx-=dt;hitFx-=dt;readyNotice-=dt; combatFeedback.Tick(dt);
            remaining=Mathf.Max(0,remaining-Time.deltaTime);
            if (phase==Phase.Podium) {
                CheckBoardExit();
                if(phase!=Phase.Podium)return;
                if(!client && remaining<=0)Restart();
                else if(hosting && (packetTimer-=Time.unscaledDeltaTime)<=0){packetTimer=.5f;SendSnapshot();}
                return;
            }
            var input=ReadControls(me);
            if(client) {
                if(me.Alive) { Move(me,input,dt); PredictEffects(me,input,dt); }
                Submit(input);
                foreach(var p in roster) if(p!=me) {
                    p.body.position=Vector3.Lerp(p.Pos,p.targetPos,1-Mathf.Exp(-dt*21));
                    p.yaw=Mathf.LerpAngle(p.yaw,p.targetYaw,1-Mathf.Exp(-dt*21));
                    p.pitch=Mathf.LerpAngle(p.pitch,p.targetPitch,1-Mathf.Exp(-dt*21));
                }
            } else {
                me.command=input;
                foreach(var p in roster) {
                    if(!p.Alive) {p.respawn-=dt; if(p.respawn<=0)Respawn(p);continue;}
                    if(p.bot)p.command=Think(p,dt);
                    if(p.peer>=0 && Time.unscaledTime-p.lastPacket>.32f)
                        p.command=new Intent{yaw=p.yaw,pitch=p.pitch,gun=p.gun};
                    var active=p.command;
                    int life=p.life;
                    Move(p,active,dt);
                    if(life!=p.life)continue;
                    active.attack|=p.tap && p.press.gun==active.gun;
                    Simulate(p,active,dt);
                    p.tap=false;
                    p.command.jump=false;p.command.reload=false;
                    if(phase!=Phase.Match)break;
                }
                if(phase==Phase.Match && remaining<=0)Finish();
                if(hosting && phase==Phase.Match && (packetTimer-=dt)<=.000001f){
                    packetTimer+=MatchSnapshotPeriod;
                    if(packetTimer<=0)packetTimer=MatchSnapshotPeriod;
                    SendSnapshot();
                }
            }
            Present(dt);
        }

        void Move(Pilot p,Intent input,float dt)
        {
            p.yaw=input.yaw; p.pitch=input.pitch;p.focus=input.focus;
            p.sprint=input.sprint && !input.attack && !input.focus && input.axis.y>.1f;
            float speed=p.sprint ? 8.5f : p.focus ? 3.6f : 5.95f;
            if(p.bot)speed*=.73f;
            var target=Quaternion.Euler(0,p.yaw,0)*new Vector3(input.axis.x,0,input.axis.y)*speed;
            // Integrate the accelerating segment, then coast if target speed was
            // reached partway through the frame. Keep a single controller sweep.
            var initial=p.move;
            var delta=target-initial;
            float gap=delta.magnitude, acceleration=p.grounded?46f:19f;
            float ramp=Mathf.Min(dt,gap/acceleration);
            p.move=gap>acceleration*dt ? initial+delta*(acceleration*dt/gap) : target;
            var travel=p.move*dt+(initial-p.move)*(.5f*ramp);
            p.pace=p.move.magnitude/8.5f;
            bool wasGrounded=p.grounded;
            if(p.grounded&&p.fall<0)p.fall=-2.6f;
            if(p.jump.Step(p.grounded,input.jump,dt)){p.fall=7.25f;if(p==me)sound.Cue("jump");}
            const float gravity=23f;
            travel.y+=(p.fall-.5f*gravity*dt)*dt;
            p.fall-=gravity*dt;
            var adj=p.correction*(1-Mathf.Exp(-dt*8));p.correction-=adj;
            var flags=p.motor.Move(travel+adj);
            if((flags&CollisionFlags.Above)!=0)p.fall=Mathf.Min(p.fall,0);
            p.grounded=(flags&CollisionFlags.Below)!=0;
            if(p==me && !wasGrounded && p.grounded)feel.AddLanding(-p.fall);
            if(p.Pos.y < -6 && !client)Respawn(p);
        }
        void Present(float dt)
        {
            foreach(var p in roster){
                p.body.rotation=Quaternion.Euler(0,p.yaw,0);
                if(p.rig!=null)p.rig.Pose(p.pitch,p.pace,p.Alive,p.gun,p.shield>0);
                if(p.Alive && p.pace>.18f && (p.grounded || (client && p!=me)) && (p.steps-=dt)<=0){
                    p.steps=Mathf.Lerp(.52f,.26f,p.pace);sound.Step(p.Pos,p==me);
                }
            }
            gun.gameObject.SetActive(me.Alive);gunCam.enabled=me.Alive;
            // Hold the last view on death. The weapon moves independently of the reticle.
            if(!me.Alive)return;
            focusPhase=Mathf.MoveTowards(focusPhase,me.focus && me.reload<=0 ? 1:0,dt*5.8f);
            ad=focusPhase*focusPhase*(3-2*focusPhase);
            feel.Step(dt);
            Vector3 eye=me.Eye+Vector3.up*feel.HeightOffset(weaponMotion);
            float viewPitch=Mathf.Clamp(me.pitch+feel.PitchOffset(weaponMotion),-89f,89f);
            view.transform.SetPositionAndRotation(eye,Quaternion.Euler(viewPitch,me.yaw+feel.YawOffset(weaponMotion),0));
            view.fieldOfView=FeelSpring.AdsFov(baseFov,zoomAmount,ad,me.gun);
            gunCam.fieldOfView=Mathf.Lerp(68,48,ad);
            float progress=me.reload>0 ? 1-Mathf.Clamp01(me.reload/ReloadTime[me.gun]):-1;
            gun.Pose(me.gun,ad,me.pace,progress,mouseTurn.x,mouseTurn.y,me.sprint);
        }
    }
}
