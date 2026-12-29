using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        // Optional local smoke run. The test pilot only supplies normal player input.
        bool testing, driver, OptionCapture;
        float boot,nextSample,exitAfter,pathLength;
        int captures,frames,readouts;
        string scenario,checkPath;
        static readonly float[] CaptureTimes={.9f,2.6f,5.6f,8.6f,12.5f,17.7f,24.7f,31.7f};
        Vector3 previous;
        static string Option(string key,string fallback="")
        {
            var args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,key);return index<0||index+1==args.Length?fallback:args[index+1];
        }
        void StartupOptions()
        {
            scenario=Option("-skyProbe");
            string[] cases={"menu","detail","solo","practice","host","join","bad","duel","room","controls","joinmenu","options","maps","full","squad"};
            if(!Array.Exists(cases,k=>k==scenario))return;
            testing=true;
            practiceBots=3;difficulty=1;baseFov=68;address="127.0.0.1";
            AudioListener.volume=0;
            checkPath=Path.Combine(Directory.GetCurrentDirectory(),"Checks",scenario);
            Directory.CreateDirectory(checkPath);
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=Option("-skyLow")=="yes" ? 15:75;
            OptionCapture=Option("-skyNoCapture")!="yes";
            boot=Time.realtimeSinceStartup;nextSample=1;
            if(!float.TryParse(Option("-skySeconds","24"),out exitAfter))exitAfter=24;
            exitAfter=Mathf.Clamp(exitAfter,3,150);
            driver=scenario=="squad"||scenario=="solo"||scenario=="join"||scenario=="host"||scenario=="duel"||scenario=="full";
            if(testing) CursorMode(false);
            playerName=scenario=="join"?"LYNX":"ORBIT";
            if(driver){
                preferredMode=scenario=="squad" || scenario=="full"?1:0;
                preferredPrimary=teamChoice=ffaPrimaryOnly=ffaFreeSwitch=0;
            }
            switch(scenario){
                case "room":panel=Panel.Room;break;
                case "joinmenu":panel=Panel.Join;break;
                case "controls":panel=Panel.Controls;break;
                case "options":panel=Panel.Settings;SettingsPage();break;
                case "maps":panel=Panel.Maps;break;
                case "squad":case "duel":case "full":case "host":case "practice":case "solo":
                    int target=scenario=="full" || (scenario=="solo" && Option("-skyGoal")=="1")?1:
                        scenario=="host" || scenario=="duel"?3:scenario=="squad"?25:12;
                    botCount=scenario=="duel"?0:scenario=="full"||scenario=="squad"?7:3;
                    Begin(scenario!="solo"&&scenario!="practice",target);break;
                case "join":case "bad":address="127.0.0.1";Join();break;
            }
            Debug.Log("[Skybreak] PLAYCHECK "+scenario);
        }
        partial void SettingsPage();
        Intent Drive(Pilot p)
        {
            // Joined human players need no local nav. The smoke pilot does, on the host's map.
            if(!navReady){nav.Bake(starts);navReady=true;}
            var cmd=Think(p,Dt);
            var target=p.brain.target;
            if(target!=null&&target.Alive && Visible(p,target)){
                var rot=Quaternion.LookRotation(target.Eye-p.Eye).eulerAngles;
                cmd.yaw=Mathf.MoveTowardsAngle(p.yaw,rot.y,310*Dt);
                cmd.pitch=Mathf.MoveTowardsAngle(p.pitch,Mathf.DeltaAngle(0,rot.x),285*Dt);
                cmd.attack=Vector3.Angle(target.Eye-p.Eye,p.Aim)<5 && (cmd.gun!=3 || !p.held && p.cool<=Dt);
            }
            var t=Time.realtimeSinceStartup-boot;
            if(scenario=="solo"){
                cmd.focus=t>2&&t<4;cmd.gun=t>4.5f&&t<9?1:0;
                cmd.jump=t>1.5f&&t<1.7f;
                if(t>10&&t<10.3f)cmd.reload=true;
            }
            selected=cmd.gun;
            return cmd;
        }
        void ProofTick()
        {
            if(!testing || scenario=="")return;
            float t=Time.realtimeSinceStartup-boot;
            frames++;
            if(me!=null){
                float travel=(me.Pos-previous).magnitude;if(travel<1)pathLength+=travel;
                previous=me.Pos;
            }
            if(t>=nextSample || t>=exitAfter){
                nextSample=t+1;
                var rosterText=string.Join(" ",roster.Select(p=>$"{p.id}:{p.kills}/{p.deaths}/{p.hp}/{p.life}/{p.gun}/{p.clip[p.gun]}"));
                Debug.Log($"[CHECK] t={t:0.0} frames={frames} phase={phase} round={round} winner={winner} self={me?.id} snaps={snapshotCount} shots={shotsSeen} hits={contacts} kills={totalKills} moved={pathLength:0.0} roster={rosterText} stage={stage} gun={me?.gun} ownShots={ownShots} stats={me?.shotsFired}/{me?.shotsHit}/{me?.headKills}/{me?.bestStreak}/{me?.damageDealt} reason={notice}");
                readouts++;
            }
            var times=CaptureTimes;
            if(OptionCapture && captures<times.Length&&t>=times[captures]){
                ScreenCapture.CaptureScreenshot(Path.Combine(checkPath,$"shot-{++captures}.png"));
                if(scenario=="practice" && captures==2)Pause(true);
            }
            // OnApplicationQuit must still see testing=true and skip PlayerPrefs.Save.
            if(t>=exitAfter)Application.Quit();
        }
    }
}
