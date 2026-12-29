using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Skybreak
{
    // Compiled alongside unmodified source copies. Never import this partial class into Assets.
    public sealed partial class Relay
    {
        static int ran,failed;
        static void Check(bool condition,string why)
        {
            if(!condition)throw new Exception(why);
        }
        static void Case(string label,Action run)
        {
            ran++;
            Time.unscaledTime=1; Time.deltaTime=1f/60; Physics.wall=float.PositiveInfinity;
            try{run(); Console.WriteLine("PASS "+label);}
            catch(Exception e){failed++; Console.WriteLine("FAIL "+label+" | "+e.GetType().Name+" "+e.Message);}
        }
        static Relay Create(string name)
        {
            var r=new GameObject(name).AddComponent<Relay>();
            r.playerName=name; r.address="127.0.0.1"; r.rng=new System.Random(42);
            r.starts=new[]{new Vector3(0,0,10),new Vector3(0,0,-10),new Vector3(10,0,0)};
            r.nav=new ArenaNav();
            r.view=r.gameObject.AddComponent<Camera>(); r.gunCam=r.gameObject.AddComponent<Camera>();
            r.effects=r.gameObject.AddComponent<ImpactFX>(); r.sound=r.gameObject.AddComponent<Soundscape>();
            r.gun=new GameObject("gun").AddComponent<ViewGun>();
            r.Bind(); r.Home();
            return r;
        }
        static Relay Host(int bots=0)
        {
            var h=Create("HOST"); h.botCount=bots; h.Begin(true); return h;
        }
        static Relay Practice(int bots=1)
        {
            var r=Create("PRACTICE"); r.practiceBots=bots; r.Begin(false); return r;
        }
        static void ToClient(Relay h,Relay c,int peer=1)
        {
            foreach(var frame in h.wire.sent)if(frame.peer==peer)c.wire.incoming.Enqueue((0,frame.data));
            h.wire.sent.RemoveAll(frame=>frame.peer==peer);
            c.NetworkTick();
        }
        static void ToHost(Relay c,Relay h,int peer=1)
        {
            foreach(var frame in c.wire.sent)h.wire.incoming.Enqueue((peer,frame.data));
            c.wire.sent.Clear();h.NetworkTick();
        }
        static Relay Attach(Relay h,Relay c=null,int peer=1)
        {
            c=c??Create("GUEST");
            c.Join();
            c.wire.incoming.Enqueue((0,Array.Empty<byte>()));c.NetworkTick();
            ToHost(c,h,peer);ToClient(h,c,peer);
            Check(c.client && c.me!=null && c.me.id==h.ByPeer(peer).id,"join did not assign expected slot");
            return c;
        }
        static void Frame(Relay r,float dt=1f/60)
        {
            Time.unscaledTime+=dt;Time.deltaTime=dt;r.Update();
        }
        static void Tap(Relay h,Relay c,bool release)
        {
            var p=h.ByPeer(1);p.cool=0;
            c.Submit(new Intent{attack=true,gun=0});
            Time.unscaledTime+=.017f;
            if(release)c.Submit(new Intent{attack=false,gun=0});
            ToHost(c,h);Frame(h);
        }
        static void RoundTrip(int hostHz)
        {
            var h=Host();var c=Attach(h);var local=c.me;
            h.ByPeer(1).kills=h.goal;h.Finish();ToClient(h,c);
            Check(c.phase==Phase.Podium && c.winner==local.name,"missing victory");
            int epoch=c.round,life=local.life;
            float start=Time.unscaledTime;
            for(int tick=1;tick<=60*14 && h.phase==Phase.Podium;tick++){
                Time.unscaledTime=start+tick/60f;
                if(tick%(60/hostHz)==0){
                    Time.deltaTime=1f/hostHz;h.Update();ToClient(h,c);
                }
                Time.deltaTime=1f/60;c.Update();
                Check(c.client,"client left at "+(tick/60f).ToString("0.000")+" s, host remaining "+h.remaining.ToString("0.000")+" s");
            }
            Check(c.phase==Phase.Match && c.me==local && c.me.life==life+1 && c.round==epoch+1 && c.me.kills==0,"identity/score not reset");
            Check(c.sound.cues.Count(k=>k=="victory")==1,"victory repeated");
        }
        static int Main()
        {
            Case("low-resolution HUD sizing keeps critical text and reticle visible",()=>{
                Check(HudSizing.FontSize(15,.4f)==20,"caption floor");
                Check(HudSizing.FontSize(21,.4f)==25,"label floor");
                Check(HudSizing.FontSize(15,1f)==15,"native size changed");
                Check(Math.Abs(HudSizing.MinimumPixels(4,.4f,2)-5)<.001f,"reticle width floor");
            });
            Case("ADS and hip reticle states stay strictly mutually exclusive",()=>{
                Check(HudSizing.UseHipReticle(0f),"hip at 0");
                Check(HudSizing.UseHipReticle(.78f),"hip at .78");
                Check(HudSizing.UseHipReticle(.7999f),"hip below .80");
                Check(!HudSizing.UseHipReticle(.80f),"ADS at .80");
                Check(!HudSizing.UseHipReticle(.82f),"ADS at .82");
                Check(!HudSizing.UseHipReticle(1f),"ADS at 1");
            });
            Case("weapon skin keys normalize and fall back cleanly",()=>{
                Check(WeaponSkinKeys.Length==8 && WeaponSkinNames.Length==8,"skin catalog mismatch");
                Check(NormalizeWeaponSkinKey("GunFinish")=="GunFinish","default skin");
                Check(NormalizeWeaponSkinKey("GunFinish_ForgeSignal")=="GunFinish_ForgeSignal","forge skin");
                Check(NormalizeWeaponSkinKey("GunFinish_Saltline")=="GunFinish_Saltline","saltline skin");
                Check(NormalizeWeaponSkinKey("GunFinish_Nightfall")=="GunFinish_Nightfall","nightfall skin");
                Check(NormalizeWeaponSkinKey("GunFinish_Skybreak")=="GunFinish_Skybreak","skybreak skin");
                Check(NormalizeWeaponSkinKey("GunFinish_ObsidianGold")=="GunFinish_ObsidianGold","obsidian gold skin");
                Check(NormalizeWeaponSkinKey("GunFinish_ArcticCyan")=="GunFinish_ArcticCyan","arctic cyan skin");
                Check(NormalizeWeaponSkinKey("GunFinish_CrimsonCarbon")=="GunFinish_CrimsonCarbon","crimson carbon skin");
                Check(NormalizeWeaponSkinKey(null)=="GunFinish","null fallback");
                Check(NormalizeWeaponSkinKey("")=="GunFinish","empty fallback");
                Check(NormalizeWeaponSkinKey("GunFinish_Unknown")=="GunFinish","unknown fallback");
                Check(NormalizeWeaponSkinKey("gunfinish_saltline")=="GunFinish","case-sensitive fallback");
                Check(WeaponSkinIndexOf("GunFinish_ForgeSignal")==1,"forge index");
                Check(WeaponSkinIndexOf("GunFinish_Saltline")==2,"saltline index");
                Check(WeaponSkinIndexOf("GunFinish_Nightfall")==3,"nightfall index");
                Check(WeaponSkinIndexOf("GunFinish_Skybreak")==4,"skybreak index");
                Check(WeaponSkinIndexOf("GunFinish_CrimsonCarbon")==7,"crimson index");
                Check(WeaponSkinIndexOf("missing")==0,"fallback index");
            });
            Case("menu layouts never overlap controls or clip the back button",()=>{
                var sizes=new (int w,int h)[]{(640,360),(800,600),(960,540),(1280,720),(1920,1080)};
                foreach(var s in sizes){
                    float uiScale=Mathf.Min(s.w/1440f,s.h/900f);
                    float canvasH=s.h/uiScale;
                    bool compact=MenuLayout.IsCompact(s.w,s.h);
                    float y=canvasH*.5f-308f+MenuLayout.PanelTopOffset(compact);
                    float backH=MenuLayout.BackButtonHeight(compact);
                    var ends=new (string name,float end)[]{
                        ("settings-0",MenuLayout.SettingsContentEnd(y,0,compact,true)),
                        ("settings-1",MenuLayout.SettingsContentEnd(y,1,compact,true)),
                        ("settings-2",MenuLayout.SettingsContentEnd(y,2,compact,true)),
                        ("settings-3",MenuLayout.SettingsContentEnd(y,3,compact,true)),
                        ("maps",MenuLayout.MapsContentEnd(y,StageCount,compact)),
                        ("room",MenuLayout.RoomContentEnd(y,compact)),
                        ("join",MenuLayout.JoinContentEnd(y,compact)),
                        ("controls-view",MenuLayout.ControlsContentEnd(y,9,false,compact)),
                        ("controls-rebind",MenuLayout.ControlsContentEnd(y,9,true,compact)),
                    };
                    foreach(var item in ends){
                        float backY=MenuLayout.ClampBackButtonY(item.end,canvasH,compact,true);
                        Check(backY>=item.end+MenuLayout.MinBackGap-.001f,$"{item.name} overlaps back button at {s.w}x{s.h}");
                        Check(backY+backH<=canvasH-MenuLayout.BackBottomMarginWithNotice+.001f,$"{item.name} crowds footer at {s.w}x{s.h}: {backY+backH} > {canvasH-MenuLayout.BackBottomMarginWithNotice}");
                    }
                    float sliderEnd=MenuLayout.SliderHeight;
                    Check(MenuLayout.SliderStep(compact,0)>sliderEnd,$"page 0 slider step overlaps at {s.w}x{s.h}");
                    Check(MenuLayout.SliderStep(compact,2)>sliderEnd,$"page 2 slider step overlaps at {s.w}x{s.h}");
                }
            });
            Case("handshake, self slot, remote rig and local motor",()=>{
                var h=Host();var c=Attach(h);
                Check(c.phase==Phase.Match && c.me.rig==null && c.me.motor.enabled && !c.ById(h.me.id).motor.enabled && c.ById(h.me.id).rig!=null,"local/remote mixup");
            });
            Case("disconnect, same epoch rejoin, fresh seat",()=>{
                var h=Host();var c=Attach(h);var old=c.me;var transport=c.wire;
                h.ByPeer(1).kills=4;h.wire.incoming.Enqueue((1,null));h.NetworkTick();
                c.wire.incoming.Enqueue((0,null));c.NetworkTick();
                Check(transport.disposed && c.phase==Phase.Home && !c.client && c.me==null && c.roster.Count==0 && h.ByPeer(1)==null,"incomplete cleanup");
                Attach(h,c,2);
                Check(c.round==h.round && c.me.id!=old.id && c.me.kills==0 && c.me.motor.enabled && c.roster.Count==2,"stale seat or score");
            });
            Case("failed join, timeout, retry",()=>{
                var c=Create("GUEST");c.Join();c.wire.incoming.Enqueue((0,null));c.NetworkTick();
                Check(c.phase==Phase.Home && c.wire==null,"join failure not released");
                c.Join();Time.unscaledTime+=11;c.NetworkTick();
                Check(c.phase==Phase.Home && c.wire==null,"join timeout not released");
                Attach(Host(),c);Check(c.phase==Phase.Match,"retry failed");
            });
            Case("bad host data returns to Home, retry works",()=>{
                var h=Host();var c=Attach(h);var old=c.wire;
                h.goal=0;h.SendSnapshot();ToClient(h,c);
                Check(c.phase==Phase.Home && old.disposed && c.roster.Count==0,"bad snapshot left state");
                Attach(Host(),c);
            });
            Case("rejected peer cannot act before asynchronous close",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);p.cool=0;
                c.Submit(new Intent{gun=Weapons});Time.unscaledTime+=.017f;
                c.Submit(new Intent{attack=true});
                ToHost(c,h);Frame(h);
                Check(h.wire.dropped.Contains(1),"missing Drop");
                Check(p.clip[0]==30 && h.ByPeer(1)==null,"rejected peer fired or retained a seat");
            });
            Case("invalid input flags and trailing payload are rejected",()=>{
                for(int flag=0;flag<6;flag++){
                    var h=Host();Attach(h);var p=h.ByPeer(1);
                    byte bad=(byte)(flag%2==0?2:255);
                    var invalidFlag=Packet(Msg.Input,w=>{
                        w.Write(p.life);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write((byte)0);
                        for(int i=0;i<6;i++)w.Write(i==flag?bad:(byte)0);
                        w.Write((byte)0);w.Write(0);
                    });
                    h.wire.incoming.Enqueue((1,invalidFlag));h.NetworkTick();
                    Check(h.wire.dropped.Contains(1)&&h.ByPeer(1)==null,"accepted non-boolean input flag "+flag);
                }
                {
                    var h=Host();Attach(h);var p=h.ByPeer(1);
                    var trailing=Packet(Msg.Input,w=>{
                        w.Write(p.life);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write((byte)0);
                        w.Write(false);w.Write(false);w.Write(false);w.Write(false);w.Write(false);w.Write(false);
                        w.Write((byte)0);w.Write(0);
                    }).Concat(new byte[]{0x7f}).ToArray();
                    h.wire.incoming.Enqueue((1,trailing));h.NetworkTick();
                    Check(h.wire.dropped.Contains(1)&&h.ByPeer(1)==null,"accepted input trailing payload");
                }
                {
                    var h=Host(7);var last=h.roster.Last();
                    var badHello=Packet(Msg.Hello,w=>{w.Write("INTRUDER");w.Write((byte)0);w.Write((byte)0);}).Concat(new byte[]{0x01}).ToArray();
                    h.wire.incoming.Enqueue((9,badHello));h.NetworkTick();
                    Check(h.wire.dropped.Contains(9)&&h.ByPeer(9)==null&&h.roster.Contains(last)&&h.wire.sent.Count==0,
                        "hello with trailing payload mutated room or sent snapshot");
                }
            });
            Case("invalid host flags, non-finite vectors and trailing payload are rejected",()=>{
                for(int kind=0;kind<7;kind++){
                    var h=Host();var c=Attach(h);int id=h.me.id;
                    var shot=Packet(Msg.Shot,w=>{
                        w.Write(id);
                        Vec(w,kind==2?new Vector3(float.PositiveInfinity,0,0):kind==3?new Vector3(float.NegativeInfinity,0,0):Vector3.zero);
                        Vec(w,Vector3.forward);
                        w.Write(kind==0?(byte)2:(byte)0);w.Write(kind==1?(byte)255:(byte)1);
                        w.Write(kind==4?0:1);w.Write((byte)(kind==5?WeaponKnife:0));w.Write(kind==6?-1:0);
                    });
                    c.wire.incoming.Enqueue((0,shot));c.NetworkTick();
                    Check(!c.client&&c.phase==Phase.Home&&c.me==null,"accepted bad shot kind "+kind);
                }
                {
                    var h=Host();var c=Attach(h);int id=h.me.id;
                    var trailingShot=Packet(Msg.Shot,w=>{
                        w.Write(id);Vec(w,Vector3.zero);Vec(w,Vector3.forward);w.Write(false);w.Write(true);
                        w.Write(1);w.Write((byte)0);w.Write(0);
                    }).Concat(new byte[]{0x01}).ToArray();
                    c.wire.incoming.Enqueue((0,trailingShot));c.NetworkTick();
                    Check(!c.client&&c.phase==Phase.Home&&c.me==null,"accepted shot trailing payload");
                }
                for(int kind=0;kind<3;kind++){
                    var h=Host();var c=Attach(h);int a=h.me.id,b=c.me.id;
                    var dmg=Packet(Msg.Damage,w=>{
                        w.Write(a);w.Write(b);w.Write(20);
                        w.Write(kind==0?(byte)2:(byte)0);w.Write(kind==1?(byte)255:(byte)0);
                    });
                    if(kind==2)dmg=dmg.Concat(new byte[]{0x5a}).ToArray();
                    c.wire.incoming.Enqueue((0,dmg));c.NetworkTick();
                    Check(!c.client&&c.phase==Phase.Home&&c.me==null,"accepted bad damage kind "+kind);
                }
                {
                    var h=Host();var c=Attach(h);
                    h.SendSnapshot();
                    var trailingSnap=h.wire.sent.Last(f=>f.peer==1).data.Concat(new byte[]{0x00}).ToArray();
                    h.wire.sent.Clear();
                    c.wire.incoming.Enqueue((0,trailingSnap));c.NetworkTick();
                    Check(!c.client&&c.phase==Phase.Home&&c.me==null,"accepted snapshot trailing payload");
                }
            });
            Case("disconnect invalidates bot target before next Think",()=>{
                var h=Host(1);Attach(h);var b=h.roster.First(p=>p.bot);
                b.brain.target=h.ByPeer(1);b.brain.nextThink=Time.time+.2f;b.brain.sees=true;
                h.wire.incoming.Enqueue((1,null));h.NetworkTick();
                Check(b.brain.target==null && !b.brain.sees && b.brain.nextThink<=Time.time,"bot retained player");
                h.Think(b,.01f);
            });
            Case("practice bot respawn clears threat and restores protection",()=>{
                var h=Practice(1);var b=h.roster.First(p=>p.bot);int life=b.life;
                b.brain.target=h.me;b.brain.sees=true;b.hp=0;b.motor.enabled=false;
                h.Respawn(b);
                Check(b.Alive && b.life==life+1 && b.motor.enabled && b.shield>2
                    && b.brain.target==null && !b.brain.sees
                    && b.clip[b.gun]==Mag[b.gun],"bot respawn retained stale state");
            });
            Case("practice restart resets bot score and threat",()=>{
                var h=Practice(1);var b=h.roster.First(p=>p.bot);int life=b.life;
                b.kills=4;b.deaths=3;b.hp=17;b.brain.target=h.me;b.brain.sees=true;
                h.Restart();
                Check(b.kills==0 && b.deaths==0 && b.hp==100 && b.life==life+1
                    && b.brain.target==null && !b.brain.sees && b.shield>2,"bot restart retained match state");
            });
            Case("practice bot reacts to a hit with threat and evade",()=>{
                var h=Practice();var b=h.roster.First(p=>p.bot);
                h.me.Place(Vector3.zero);h.me.yaw=h.me.pitch=0;b.Place(Vector3.forward*5);b.shield=0;
                h.Shoot(h.me);
                Check(b.hp<100 && b.brain.target==h.me && b.brain.sees
                    && b.brain.evadeUntil>Time.time && b.brain.react>=Time.time,"bot ignored incoming hit");
            });
            Case("hosted bot hit reaction emits no extra network packet",()=>{
                var h=Host(1);var c=Attach(h);var b=h.roster.First(p=>p.bot);
                h.me.Place(Vector3.zero);h.me.yaw=h.me.pitch=0;b.Place(Vector3.forward*5);b.shield=0;
                h.wire.sent.Clear();h.Shoot(h.me);
                Check(h.wire.sent.Count==2 && h.wire.sent.All(frame=>frame.peer==1),"bot reaction changed wire traffic");
            });
            Case("leaving practice clears bot bodies and network state",()=>{
                var h=Practice(2);var bodies=h.roster.Select(p=>p.body.gameObject).ToArray();
                h.Home();
                Check(h.phase==Phase.Home && h.me==null && h.roster.Count==0 && h.wire==null
                    && bodies.All(body=>body.removed),"practice exit retained bot state");
            });
            Case("full roster replaces bot and clears target",()=>{
                var h=Host(7);var b=h.roster[1];var last=h.roster.Last();
                b.brain.target=last;b.brain.nextThink=Time.time+.2f;
                var c=Attach(h);
                Check(b.brain.target==null && !h.roster.Contains(last) && h.roster.Count==8 && c.roster.Count==8,"bad replacement");
                h.Think(b,.01f);
            });
            Case("coalesced press+release spends exactly one round",()=>{
                var h=Host();var c=Attach(h);Tap(h,c,true);
                for(int i=0;i<13;i++)Frame(h);
                Check(h.ByPeer(1).clip[0]==29,"ammo "+h.ByPeer(1).clip[0]+" expected 29");
            });
            Case("held trigger repeats then stops on stale input",()=>{
                var h=Host();var c=Attach(h);Tap(h,c,false);
                for(int i=0;i<30;i++)Frame(h);
                int ammo=h.ByPeer(1).clip[0];Check(ammo<29,"hold did not repeat");
                for(int i=0;i<15;i++)Frame(h);
                Check(h.ByPeer(1).clip[0]==ammo,"stale input still shooting");
            });
            Case("old-life input ignored after restart",()=>{
                var h=Host();var c=Attach(h);
                c.Submit(new Intent{jump=true,attack=true});
                h.Restart();var p=h.ByPeer(1);p.cool=0;
                ToHost(c,h);Frame(h);Check(p.clip[0]==30 && !p.command.attack && p.fall<=0,"old-life command applied");
            });
            Case("wall, spawn shield and closest head-ray hit",()=>{
                var h=Host();Attach(h);var p=h.ByPeer(1);
                h.me.Place(Vector3.zero);h.me.yaw=h.me.pitch=0;p.Place(Vector3.forward*5);
                h.Shoot(h.me);Check(p.hp==100,"spawn shield bypass");
                p.shield=0;Physics.wall=3;
                h.Shoot(h.me);Check(p.hp==100,"shot passed wall");
                Physics.wall=float.PositiveInfinity;h.Shoot(h.me);Check(p.hp==48,"expected 52 head damage");
            });
            Case("first visible frame uses the new spawn after podium",()=>{
                var h=Host(2);
                h.me.hp=0;
                h.Finish();h.remaining=.001f;
                h.view.transform.position=new Vector3(900,0,900);
                h.gunCam.enabled=false;
                Frame(h);
                Check(h.phase==Phase.Match && h.me.Alive && h.round==2,"round did not restart");
                Check(Vector3.Distance(h.view.transform.position,h.me.Eye)<.001f,"old camera at new spawn");
                Check(h.gunCam.enabled,"weapon camera still hidden");
            });
            Case("first visible frame uses spawn and resets view on launch",()=>{
                var h=Host();
                Check(Vector3.Distance(h.view.transform.position,h.me.Eye)<.001f,"menu camera on first match frame");
                Check(h.gunCam.enabled,"weapon camera disabled");
            });
            Case("podium to next match (60 Hz host)",()=>RoundTrip(60));
            Case("podium to next match (15 Hz host)",()=>RoundTrip(15));
            Case("join during podium then receive restart",()=>{
                var h=Host();h.Finish();var c=Attach(h);
                Check(c.phase==Phase.Podium && c.winner==h.me.name,"late join did not get podium");
                h.Restart();ToClient(h,c);
                Check(c.phase==Phase.Match && c.round==2 && c.me.motor.enabled,"late join did not restart");
            });
            Case("client ESC from podium after paused settings",()=>{
                var h=Host();var c=Attach(h);c.Pause(true);c.panel=Panel.Settings;
                h.Finish();ToClient(h,c);c.escape.pressed=true;Frame(c);
                Check(c.phase==Phase.Home,"first ESC consumed by hidden panel");
            });
            Case("host ESC from podium after paused controls",()=>{
                var h=Host();h.Pause(true);h.panel=Panel.Controls;h.Finish();
                h.escape.pressed=true;Frame(h);Check(h.phase==Phase.Home,"first ESC consumed by hidden panel");
            });
            Case("no cached client actions retagged with next life",()=>{
                var h=Host();var c=Attach(h);
                c.Submit(default);ToHost(c,h);
                c.Submit(new Intent{jump=true,attack=true,reload=true});
                h.Finish();ToClient(h,c);Time.unscaledTime+=9;
                h.Restart();ToClient(h,c);c.Submit(default);ToHost(c,h);
                var input=h.ByPeer(1).command;
                Check(!input.jump && !input.attack && !input.reload,"unsent input crossed round boundary");
            });
            Case("next life resets prediction and ground contact",()=>{
                var h=Host();var c=Attach(h);c.me.grounded=true;c.predictedShot=.7f;
                h.Respawn(h.ByPeer(1));h.SendSnapshot();ToClient(h,c);
                Check(c.predictedShot<=0 && !c.me.grounded,"stale recoil timer or contact");
            });
            Case("leaving 3-kill room restores 12-kill practice",()=>{
                var h=Host();h.goal=3;var c=Attach(h);c.Home();c.Begin(false);
                Check(c.goal==12,"practice inherited "+c.goal);
            });
            Case("probe target survives setup, synchronizes to guests and never changes normal goals",()=>{
                var h=Create("PROBE");h.botCount=0;h.preferredMode=1;h.tdmGoal=30;
                h.Begin(true,1);
                var c=Attach(h);
                Check(h.goal==1 && c.goal==1 && c.matchMode==1,"configured goal lost during setup");
                h.Restart();ToClient(h,c);
                Check(h.goal==1 && c.goal==1 && c.round==2,"probe goal lost on restart");
                h.Begin(false);
                Check(h.goal==30 && h.tdmGoal==30,"probe changed normal team rules");
                h.preferredMode=0;h.Begin(false);
                Check(h.goal==12,"probe changed normal free-for-all rules");
            });
            Case("single-player bot floor, crosshair recovery",()=>{
                var r=Create("LOCAL");r.botCount=0;r.Begin(false);
                Check(r.roster.Count>1,"no opponent");r.aimBloom=1;
                for(int i=0;i<30;i++)Frame(r);
                Check(r.aimBloom==0,"aim bloom did not settle");
            });
            Case("enter starts from the map picker",()=>{
                var r=Create("LOCAL");r.panel=Panel.Maps;r.enter.pressed=true;Frame(r);
                Check(r.phase==Phase.Match && r.me!=null,"map picker Enter returned to the menu");
            });
            Case("15 Hz host syncs leave during podium, stays connected",()=>{
                var h=Host();var c=Attach(h);var another=Attach(h,Create("SECOND"),2);
                h.ByPeer(1).kills=3;h.Finish();ToClient(h,c);
                Check(c.roster.Count==3,"missing participant before leave");
                h.wire.incoming.Enqueue((2,null));h.NetworkTick();
                for(int i=0;i<12;i++){Frame(h,1f/15);ToClient(h,c);}
                Check(c.phase==Phase.Podium && c.roster.Count==2 && c.ById(another.me.id)==null,"stale podium participant");
            });
            Case("disconnect during podium and rejoin during next round",()=>{
                var h=Host();var c=Attach(h);h.Finish();ToClient(h,c);
                c.wire.incoming.Enqueue((0,null));c.NetworkTick();
                h.wire.incoming.Enqueue((1,null));h.NetworkTick();h.Restart();
                Attach(h,c,2);Check(c.phase==Phase.Match && c.round==2 && c.winner=="" && c.me.kills==0,"prior round persisted");
            });
            Case("ordered final snapshot and restart in a single Poll batch",()=>{
                var h=Host();var c=Attach(h);h.ByPeer(1).kills=3;h.Finish();h.Restart();ToClient(h,c);
                Check(c.phase==Phase.Match && c.round==2 && c.me.life==2 && c.me.kills==0 && c.winner=="" && c.me.motor.enabled,"snapshot batch out of sync");
            });
            Case("true tie gives no victory cue",()=>{
                var h=Host();var c=Attach(h);h.Finish();ToClient(h,c);
                Check(h.winner==c.winner && !h.sound.cues.Contains("victory") && !c.sound.cues.Contains("victory"),"0-0 result "+h.winner+", host "+h.sound.cues.Last()+", client "+c.sound.cues.Last());
            });
            Case("same-name rejoin during podium gets no previous win cue",()=>{
                var h=Host();var c=Attach(h);h.ByPeer(1).kills=3;h.Finish();ToClient(h,c);
                c.wire.incoming.Enqueue((0,null));c.NetworkTick();h.wire.incoming.Enqueue((1,null));h.NetworkTick();
                int victories=c.sound.cues.Count(k=>k=="victory");
                Attach(h,c,2);
                Check(c.phase==Phase.Podium && c.me.kills==0 && c.sound.cues.Count(k=>k=="victory")==victories,"same-name replacement credited with victory");
            });
            Case("client identity stays fixed until reconnect",()=>{
                var h=Host();var c=Attach(h);var prior=c.me;
                var other=Attach(h,Create("SECOND"),2);
                h.SendSnapshot();var different=h.wire.sent.Last(frame=>frame.peer==2);
                c.wire.incoming.Enqueue((0,different.data));c.NetworkTick();
                Check(c.phase==Phase.Home || (c.me==prior && c.me.rig==null),"in-session slot changed from "+prior.id+" to "+other.me.id);
            });
            Case("difficulty changes take effect only in next game",()=>{
                var h=Host(1);int locked=h.matchDifficulty;
                h.difficulty=(locked+1)%(Relay.MaxDifficulty+1);
                Check(h.matchDifficulty==locked,"matchDifficulty mutated mid-match");
            });
            Case("four bot difficulty tiers keep weapon damage fair and scale behavior monotonically",()=>{
                int baselineDmg=0;
                float prevReact=999f, prevScatter=999f, prevYaw=0f;
                for(int d=0;d<=Relay.MaxDifficulty;d++){
                    var h=Host(1);h.matchDifficulty=d;var bot=h.roster.First(p=>p.bot);
                    h.me.Place(Vector3.forward*5);h.me.shield=0;h.me.hp=100;
                    bot.Place(Vector3.zero);bot.gun=0;bot.yaw=bot.pitch=0;
                    h.Shoot(bot);int dmg=100-h.me.hp;
                    if(d==0)baselineDmg=dmg;
                    Check(dmg==baselineDmg && dmg>0,"tier "+d+" weapon damage "+dmg+" differed from canonical "+baselineDmg);
                    var s=Relay.SkillFor(d);
                    Check(s.reactMax<prevReact && s.scatter<prevScatter && s.yawSpeed>prevYaw,"tier "+d+" behavioral curve not monotonic");
                    prevReact=s.reactMax;prevScatter=s.scatter;prevYaw=s.yawSpeed;
                }
            });
            Case("remote diagonal movement bounded, jump pulse consumed",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);
                p.Place(Vector3.zero);p.grounded=true;
                c.Submit(new Intent{axis=new Vector2(1,1),yaw=30,pitch=-10,jump=true});ToHost(c,h);
                Frame(h);Check(p.pace<=1 && p.yaw==30 && p.pitch==-10 && p.fall>0 && !p.command.jump,"bad aim/movement pulse");
            });
            Case("client preserves local yaw when applying snapshot",()=>{
                var h=Host();var c=Attach(h);c.me.yaw=77;c.me.pitch=-8;
                h.ByPeer(1).yaw=133;h.SendSnapshot();ToClient(h,c);
                Check(c.me.yaw==77 && c.me.pitch==-8,"local camera snapped");
            });
            Case("a displaced bot returns to a vacant seat",()=>{
                var h=Host(7);var c=Attach(h);int leaving=c.me.id;
                Check(h.roster.Count(p=>p.bot)==6,"guest did not displace a bot");
                h.wire.incoming.Enqueue((1,null));h.NetworkTick();
                Check(h.roster.Count==8 && h.roster.Count(p=>p.bot)==7 && h.ById(leaving)==null,"vacant seat");
                Check(h.roster.Select(p=>p.name).Distinct().Count()==8 && h.roster.All(p=>p.Alive),"inactive or duplicate bot");
            });
            Case("test runs do not save the callsign",()=>{
                var h=Host(0);h.testing=true;h.playerName="TEST NAME";
                h.Save();Check(h.playerName=="TEST NAME","test controls should skip Save");
            });
            for (int index=0;index<StageCount;++index){
                int field=index;
                Case("host chooses "+Sectors[field]+" and guest returns to local map",()=>{
                    var h=Create("HOST");h.choice=field;h.botCount=0;h.Begin(true);
                    var c=Create("GUEST");c.choice=(field+1)%StageCount;c.SelectStage(c.choice);Attach(h,c);
                    Check(c.stage==field && c.stage==h.stage,"map sync");
                    c.Home();Check(c.stage==(field+1)%StageCount && !c.navReady,"persistent map or stale nav");
                });
            }
            Case("invalid stage on initial snapshot",()=>{
                var h=Host();h.stage=StageCount;
                var c=Create("GUEST");c.Join();c.wire.incoming.Enqueue((0,Array.Empty<byte>()));
                c.NetworkTick();ToHost(c,h);ToClient(h,c);
                Check(!c.client && c.phase==Phase.Home && c.me==null,"accepted unknown stage");
            });
            Case("unexpected stage change in live match",()=>{
                var h=Host();var c=Attach(h);h.stage=3;h.SendSnapshot();ToClient(h,c);
                Check(!c.client && c.phase==Phase.Home && c.stage==c.choice,"accepted map change");
            });
            Case("invalid snapshot values cannot survive a snapshot",()=>{
                Check(!Finite(new Vector3(float.NaN,0,0))&&!Finite(new Vector3(0,float.PositiveInfinity,0))
                    &&!Finite(new Vector3(0,0,float.NegativeInfinity))&&Finite(Vector3.zero),"Finite helper mismatch");
                for(int field=0;field<8;field++){
                    var h=Host();var c=Attach(h);var p=h.ByPeer(1);
                    if(field==0)p.clip[2]=-1;
                    if(field==1)p.clip[1]=Mag[1]+1;
                    if(field==2)p.stock[3]=-1;
                    if(field==3)p.stock[0]=Mag[0]*5+1;
                    if(field==4)p.Place(new Vector3(float.NaN,0,0));
                    if(field==5)p.Place(new Vector3(0,float.PositiveInfinity,0));
                    if(field==6)p.Place(new Vector3(0,0,float.NegativeInfinity));
                    if(field==7)p.Place(new Vector3(MaxWireCoordinate+1f,0,0));
                    h.SendSnapshot();ToClient(h,c);
                    Check(!c.client && c.phase==Phase.Home && c.me==null,"invalid snapshot "+field);
                }
            });
            Case("client respawn clears previous trigger and movement correction",()=>{
                var h=Host();var c=Attach(h);
                c.me.held=c.me.tap=true;c.me.correction=new Vector3(1,0,1);
                h.Respawn(h.ByPeer(1));h.SendSnapshot();ToClient(h,c);
                Check(!c.me.held && !c.me.tap && c.me.correction.sqrMagnitude==0,"stale state");
            });
            Case("all weapon slots round-trip without aliasing",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);
                for(int w=0;w<Weapons;w++){p.clip[w]=IsMelee(w)?0:Math.Min(Mag[w],w+1);p.stock[w]=IsMelee(w)?0:Math.Min(5*Mag[w],2*w+5);}
                p.primaryGun=3;p.gun=3;h.me.primaryGun=2;h.me.gun=2;h.SendSnapshot();ToClient(h,c);
                Check(c.me.gun==3 && c.ById(h.me.id).gun==2 && p.clip.SequenceEqual(c.me.clip)
                    && p.stock.SequenceEqual(c.me.stock),"wrong clip or gun");
            });
            var bodyShots=new (int damage,int effects)[]{(24,1),(9*17,9),(15,1),(56,1),(115,1),(21,1),(0,0),(0,0)};
            for(int weapon=0;weapon<Weapons;++weapon){
                if(IsMelee(weapon)||IsGrenade(weapon))continue;
                int w=weapon;
                Case(Models[w]+" single shot body damage and impact count",()=>{
                    var h=Grounded();Attach(h);var target=h.ByPeer(1);
                    target.shield=0;target.Place(Vector3.forward*5);
                    UnityEngine.Random.testSpread=Vector2.zero;
                    if(IsPrimary(w))h.me.primaryGun=w;
                    h.me.gun=w;h.me.pitch=3.2f; // Aim from eye level (1.59m) at the chest (~1.31m), 5 m away.
                    h.Simulate(h.me,new Intent{gun=w,attack=true,pitch=h.me.pitch},1f/60);
                    // Each hit emits one Shot to this peer. Only the first increments ownShots.
                    int effects=h.wire.sent.Count(f=>f.peer==1 && f.data[0]==(byte)Msg.Shot);
                    var expected=bodyShots[w];
                    Console.WriteLine($"BODY {Models[w]} damage={h.lastDamage} hp={target.hp} effects={effects}");
                    Check(h.me.clip[w]==Mag[w]-1 && h.ownShots==1 && h.contacts==1 && !h.headFx,"expected one body hit");
                    Check(h.lastDamage==expected.damage && target.hp==Math.Max(0,100-expected.damage)
                        && effects==expected.effects,$"expected damage={expected.damage} effects={expected.effects}");
                });
                Case(Models[w]+" partial reload and respawn",()=>{
                    var h=Grounded();var p=h.me;
                    if(IsPrimary(w)){h.preferredPrimary=w;p.primaryGun=w;}
                    p.gun=w;p.clip[w]=Mag[w]-4;p.stock[w]=3;
                    h.Simulate(p,new Intent{gun=w,reload=true},.01f);
                    Check(p.reload>0 && p.stock[w]==3,"instant transfer");
                    for(int n=0;n<260;n++)h.Simulate(p,new Intent{gun=w},.01f);
                    Check(p.clip[w]==Mag[w]-1 && p.stock[w]==0 && p.reload==0,"reload cap");
                    h.Respawn(p);Check((IsPrimary(w)?p.gun==w:p.gun==p.primaryGun) && p.clip[w]==Mag[w] && p.stock[w]>0,"lost weapon");
                });
            }
            Case("one primary per life blocks unowned primary swap while allowing pistol/knife/grenade",()=>{
                Check(ZoneDamage(WeaponPistol,HitZone.Head)<ZoneDamage(0,HitZone.Head) && ZoneDamage(WeaponPistol,HitZone.Chest)<ZoneDamage(0,HitZone.Chest),
                    "pistol damage must stay below primary rifle AX-30");
                var h=Grounded();var p=h.me;p.primaryGun=0;p.gun=0;
                h.Simulate(p,new Intent{gun=4},.01f);
                Check(p.gun==0,"unowned primary swap leaked: "+p.gun);
                h.Simulate(p,new Intent{gun=WeaponPistol},.01f);
                Check(p.gun==WeaponPistol,"pistol swap failed");
                h.Simulate(p,new Intent{gun=WeaponKnife},.01f);
                Check(p.gun==WeaponKnife,"knife swap failed");
                h.Simulate(p,new Intent{gun=WeaponGrenade},.01f);
                Check(p.gun==WeaponGrenade,"grenade swap failed");
            });
            Case("crouch lowers analytical head hitbox from 1.63m to 1.15m",()=>{
                bool standHit=TestHitZones(new Vector3(0,1.63f,-5),Vector3.forward,Vector3.zero,0,20,out _,out HitZone sz,0f);
                bool crouchMiss=TestHitZones(new Vector3(0,1.63f,-5),Vector3.forward,Vector3.zero,0,20,out _,out _,1f);
                bool crouchHit=TestHitZones(new Vector3(0,1.15f,-5),Vector3.forward,Vector3.zero,0,20,out _,out HitZone cz,1f);
                Check(standHit && sz==HitZone.Head && !crouchMiss && crouchHit && cz==HitZone.Head,"crouch hitbox mismatch");
            });
            Case("HE-1 grenade blast damages enemy with zero friendly fire",()=>{
                var h=Grounded();h.matchMode=1;h.me.faction=0;
                var ally=h.AddPilot(++h.nextId,"ALLY",true,-1,0);h.Respawn(ally);
                var foe=h.AddPilot(++h.nextId,"FOE",true,-1,1);h.Respawn(foe);
                ally.shield=0;foe.shield=0;ally.hp=100;foe.hp=100;
                ally.Place(new Vector3(1,0,0));foe.Place(new Vector3(1.2f,0,0));h.me.Place(new Vector3(20,0,0));
                h.DetonateGrenade(h.me,Vector3.zero);
                Check(ally.hp==100,"grenade friendly fire leaked");
                Check(!foe.Alive,"close grenade must eliminate enemy, hp="+foe.hp);
            });
            Case("BF-1 butterfly knife slash, heavy thrust and backstab one-shot",()=>{
                var h=Grounded();Attach(h);var target=h.ByPeer(1);
                target.shield=0;target.hp=100;target.Place(new Vector3(0,0,1.4f));target.yaw=180;
                h.me.Place(Vector3.zero);h.me.yaw=0;h.me.pitch=10;h.me.gun=WeaponKnife;h.me.cool=0;
                h.MeleeAttack(h.me,false);
                Check(target.hp==50,"light slash must deal 50, got hp="+target.hp);
                target.hp=100;h.MeleeAttack(h.me,true);
                Check(target.hp==25,"front heavy thrust must deal 75, got hp="+target.hp);
                target.hp=100;target.yaw=0; // Same facing as attacker = backstab
                h.MeleeAttack(h.me,true);
                Check(!target.Alive,"backstab must kill in one hit, got hp="+target.hp);
            });
            Case("VX-45 keeps close damage and starts falloff before rifle range",()=>{
                var close=Grounded();Attach(close);var closeTarget=close.ByPeer(1);
                closeTarget.shield=0;closeTarget.Place(Vector3.forward*5);
                close.me.primaryGun=2;close.me.gun=2;close.me.pitch=5;UnityEngine.Random.testSpread=Vector2.zero;
                close.Shoot(close.me);
                Check(close.lastDamage==15,"close VX damage "+close.lastDamage);
                var far=Grounded();Attach(far);var farTarget=far.ByPeer(1);
                farTarget.shield=0;farTarget.Place(Vector3.forward*20);
                far.me.primaryGun=2;far.me.gun=2;far.me.pitch=1.2f;UnityEngine.Random.testSpread=Vector2.zero;
                far.Shoot(far.me);
                Check(far.lastDamage<15 && far.lastDamage>=9,"mid-range VX damage "+far.lastDamage);
            });
            Case("MR-12 fires once per press even after cooldown",()=>{
                var h=Grounded();var p=h.me;p.primaryGun=3;p.gun=3;
                for(int n=0;n<240;n++)h.Simulate(p,new Intent{gun=3,attack=true},.01f);
                Check(p.clip[3]==11,"repeated fire");
                h.Simulate(p,new Intent{gun=3},.01f);
                h.Simulate(p,new Intent{gun=3,attack=true},.01f);
                Check(p.clip[3]==10,"missed follow-up");
            });
            Case("MR-12 remote click coalesced before a host frame",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);p.primaryGun=3;p.gun=3;p.cool=0;
                c.Submit(new Intent{gun=3,attack=true});c.Submit(new Intent{gun=3});
                ToHost(c,h);Frame(h);for(int n=0;n<32;n++)Frame(h);
                Check(p.clip[3]==11 && !p.held,"wrong shot count");
            });
            foreach(int speed in Frequencies){
                int hz=speed;
                Case("VX-45 cadence and reload at "+hz,()=>{
                    var shots=Times(hz,2,41);
                    Check(Math.Abs(shots[39]-39*.075f)<=1.1f/hz,"accumulated cooldown");
                    Check(Math.Abs(shots[40]-40*.075f-1.38f)<=1.1f/hz,"empty reload drift");
                });
            }
            Case("single-serialized 8-seat snapshot patches 4-byte slot ids without cross-talk",()=>{
                var h=Host(0);
                var clients=new List<Relay>(7);
                for(int peer=1;peer<=7;peer++){
                    // Push later ids past multi-byte little-endian boundaries (still <= MaxWireId).
                    if(peer==5)h.nextId=0x010203;
                    var c=Attach(h,Create("SEAT"+peer),peer);
                    var p=h.ByPeer(peer);
                    p.Place(new Vector3(peer*2.25f-.5f,0,-peer*1.75f));
                    p.hp=40+peer*7;p.kills=peer;p.deaths=7-peer;p.gun=peer%Weapons;
                    p.shotsFired=peer*101;p.shotsHit=peer*23;p.headKills=peer-1;p.bestStreak=peer;p.damageDealt=peer*809;
                    p.clip[p.gun]=Math.Max(1,Mag[p.gun]-peer);
                    clients.Add(c);
                }
                Check(h.roster.Count==8,"expected full 8-seat room");
                h.wire.sent.Clear();
                h.SendSnapshot();
                var frames=h.wire.sent.Where(f=>f.data[0]==(byte)Msg.Snapshot).ToArray();
                Check(frames.Length==7,"expected 7 snapshot frames, got "+frames.Length);
                int packetLen=frames[0].data.Length;
                var seenIds=new HashSet<int>();
                for(int i=0;i<7;i++){
                    int peer=i+1;
                    var f=frames[i];
                    Check(f.peer==peer,"unexpected peer order "+f.peer);
                    Check(f.data.Length==packetLen,"snapshot length mismatch");
                    int expectedId=h.ByPeer(peer).id;
                    int patchedId=f.data[1]|(f.data[2]<<8)|(f.data[3]<<16)|(f.data[4]<<24);
                    Check(patchedId==expectedId,$"peer {peer} patched id {patchedId} != {expectedId}");
                    Check(seenIds.Add(patchedId),"duplicate patched slot id "+patchedId);
                    for(int b=5;b<packetLen-PersonalStatsBytes;b++)
                        Check(f.data[b]==frames[0].data[b],$"body byte mismatch at offset {b} for peer {peer}");
                }
                // Send a second snapshot with changed state before delivering the first batch
                // to verify buffered reuse never mutates previously queued copies.
                h.ByPeer(1).hp=13;
                h.ByPeer(1).damageDealt=99999;
                h.SendSnapshot();
                for(int i=0;i<7;i++){
                    int peer=i+1;var c=clients[i];
                    c.wire.incoming.Enqueue((0,frames[i].data));
                    c.NetworkTick();
                    var authoritative=h.ByPeer(peer);
                    Check(c.client && c.phase==Phase.Match,"client disconnected "+peer);
                    Check(c.me!=null && c.me.id==authoritative.id && c.roster.Count==8,$"seat cross-talk on peer {peer}");
                    Check(c.me.hp==40+peer*7 && c.me.gun==authoritative.gun,"first snapshot was overwritten by reuse");
                    Check(c.me.shotsFired==peer*101 && c.me.shotsHit==peer*23 && c.me.headKills==peer-1
                        && c.me.bestStreak==peer && c.me.damageDealt==peer*809,"wrong personal summary on peer "+peer);
                }
                // Shrinking the roster must resize the reused snapshot payload cleanly without trailing bytes.
                h.wire.incoming.Enqueue((7,null));h.NetworkTick();
                h.wire.sent.Clear();h.SendSnapshot();
                var shrunk=h.wire.sent.Where(f=>f.data[0]==(byte)Msg.Snapshot).ToArray();
                Check(shrunk.Length==6 && shrunk[0].data.Length<packetLen,"shrunk snapshot did not resize");
                for(int i=0;i<6;i++){
                    var c=clients[i];
                    c.wire.incoming.Enqueue((0,shrunk[i].data));
                    c.NetworkTick();
                    Check(c.client && c.roster.Count==7 && c.me.id==h.ByPeer(i+1).id,"shrunk snapshot rejected on peer "+(i+1));
                }
            });
            Case("reused snapshot, input and event buffers match BinaryWriter byte-for-byte",()=>{
                byte[] ReferenceSnapshot(Relay host,int recipientId) => Packet(Msg.Snapshot,w=>{
                    w.Write(recipientId);w.Write(host.round);w.Write((byte)host.stage);w.Write((byte)host.matchMode);
                    w.Write(host.teamScore[0]);w.Write(host.teamScore[1]);
                    w.Write(host.remaining);w.Write(host.goal);w.Write(host.phase==Phase.Podium);w.Write(host.winner);w.Write((byte)host.roster.Count);
                    foreach(var p in host.roster){
                        w.Write(p.id);w.Write(p.life);w.Write(p.name);w.Write(p.bot);w.Write((byte)p.faction);
                        Vec(w,p.Pos);w.Write(p.yaw);w.Write(p.pitch);w.Write(p.pace);w.Write(p.hp);
                        w.Write(p.kills);w.Write(p.deaths);w.Write(p.assists);w.Write(p.streak);w.Write(p.gun);w.Write((byte)p.primaryGun);w.Write(p.shield);w.Write(p.respawn);
                        w.Write(p.sprint);w.Write(p.focus);w.Write(p.crouch);w.Write(p.reload);w.Write(p.cool);
                        for(int n=0;n<Weapons;n++){w.Write(p.clip[n]);w.Write(p.stock[n]);}
                    }
                    var mine=host.ById(recipientId);
                    w.Write(mine.shotsFired);w.Write(mine.shotsHit);w.Write(mine.headKills);w.Write(mine.bestStreak);w.Write(mine.damageDealt);
                });
                var h=Host(2);
                var clients=new List<Relay>();
                for(int peer=1;peer<=5;peer++){
                    if(peer==4)h.nextId=512;
                    var c=Attach(h,Create("P"+peer+"_TEST"),peer);
                    var p=h.ByPeer(peer);
                    p.Place(new Vector3(-3.125f*peer,.25f,4.5f*peer));
                    p.yaw=123.5f-peer*17;p.pitch=-12.25f+peer*3;p.pace=.75f;p.hp=88-peer*5;
                    p.kills=peer;p.deaths=peer-1;p.gun=peer%Weapons;p.primaryGun=peer%PrimaryCount;p.shield=.5f;p.respawn=.25f;
                    p.sprint=peer%2==0;p.focus=peer%2==1;p.crouch=peer%2==1;p.reload=(IsMelee(p.gun)||IsGrenade(p.gun))?0f:.35f;p.cool=.08f;
                    for(int n=0;n<Weapons;n++){p.clip[n]=(IsMelee(n)||IsGrenade(n))?0:Math.Min(Mag[n],n+peer);p.stock[n]=(IsMelee(n)||IsGrenade(n))?0:Mag[n]+n;}
                    clients.Add(c);
                }
                // Match phase (ASCII names, empty winner)
                h.wire.sent.Clear();h.SendSnapshot();
                foreach(var frame in h.wire.sent){
                    var expected=ReferenceSnapshot(h,h.ByPeer(frame.peer).id);
                    Check(frame.data.SequenceEqual(expected),"match snapshot differs from BinaryWriter for peer "+frame.peer);
                }
                // Podium tie phase (multi-byte UTF-8 winner "平局")
                foreach(var p in h.roster){p.kills=0;p.deaths=0;}
                h.wire.sent.Clear();h.Finish();
                Check(h.winner=="平局","expected UTF-8 tie winner");
                foreach(var frame in h.wire.sent.Where(f=>f.data[0]==(byte)Msg.Snapshot)){
                    var expected=ReferenceSnapshot(h,h.ByPeer(frame.peer).id);
                    Check(frame.data.SequenceEqual(expected),"podium UTF-8 snapshot differs from BinaryWriter for peer "+frame.peer);
                }
                // Input, Shot and Damage packets
                var sampleClient=clients[0];
                var cmd=new Intent{axis=new Vector2(-.5f,.75f),yaw=217.25f,pitch=-18.5f,gun=2,sprint=true,focus=false,jump=true,attack=true,reload=false,crouch=true,grenadeCharge=.6f};
                cmd.triggerId=123456;
                sampleClient.wire.sent.Clear();Time.unscaledTime+=1;sampleClient.Submit(cmd);
                var expectedInput=Packet(Msg.Input,w=>{
                    w.Write(sampleClient.me.life);w.Write(cmd.axis.x);w.Write(cmd.axis.y);w.Write(cmd.yaw);w.Write(cmd.pitch);
                    w.Write((byte)cmd.gun);w.Write(cmd.sprint);w.Write(cmd.focus);w.Write(cmd.jump);w.Write(cmd.attack);w.Write(cmd.reload);w.Write(cmd.crouch);
                    w.Write((byte)Mathf.RoundToInt(Mathf.Clamp01(cmd.grenadeCharge)*255f));
                    w.Write(cmd.triggerId);
                });
                Check(sampleClient.wire.sent.Last().data.SequenceEqual(expectedInput),"reused input buffer differs from BinaryWriter");
                h.wire.sent.Clear();
                var end=new Vector3(1.5f,2.25f,-3.75f);var normal=new Vector3(0,1,0);
                h.EmitShot(h.me,end,normal,true,true,cmd.triggerId);
                var expectedShot=Packet(Msg.Shot,w=>{w.Write(h.me.id);Vec(w,end);Vec(w,normal);w.Write(true);w.Write(true);
                    w.Write(h.me.life);w.Write((byte)h.me.gun);w.Write(cmd.triggerId);});
                Check(h.wire.sent.First().data.SequenceEqual(expectedShot),"reused shot buffer differs from BinaryWriter");
                h.wire.sent.Clear();
                h.EmitHit(h.me,h.ByPeer(1),48,0,HitZone.Head,false);
                var expectedHit=Packet(Msg.Damage,w=>{w.Write(h.me.id);w.Write(h.ByPeer(1).id);w.Write(48);w.Write((byte)0);w.Write((byte)HitZone.Head);w.Write(false);});
                Check(h.wire.sent.First().data.SequenceEqual(expectedHit),"reused damage buffer differs from BinaryWriter");
            });
            Case("steady snapshot and input serialization allocate zero bytes in Room buffers",()=>{
                var h=Host(0);
                var clients=new List<Relay>(7);
                for(int peer=1;peer<=7;peer++)clients.Add(Attach(h,Create("ALLOC"+peer),peer));
                h.wire.copyOnSend=false;
                h.wire.sent.Clear();h.SendSnapshot();
                long snapBefore=GC.GetAllocatedBytesForCurrentThread();
                for(int n=0;n<200;n++){h.wire.sent.Clear();h.SendSnapshot();}
                long snapAlloc=GC.GetAllocatedBytesForCurrentThread()-snapBefore;
                Check(snapAlloc==0,$"steady 8-seat SendSnapshot allocated {snapAlloc} bytes over 200 calls");
                var c=clients[0];c.wire.copyOnSend=false;
                c.wire.sent.Clear();Time.unscaledTime+=.02f;c.Submit(default);
                long inputBefore=GC.GetAllocatedBytesForCurrentThread();
                for(int n=0;n<200;n++){c.wire.sent.Clear();Time.unscaledTime+=.02f;c.Submit(default);}
                long inputAlloc=GC.GetAllocatedBytesForCurrentThread()-inputBefore;
                Check(inputAlloc==0,$"steady 60 Hz Submit allocated {inputAlloc} bytes over 200 calls");
            });
            Case("bots cannot detect enemies behind their FOV cone until hit across all difficulties",()=>{
                for(int d=0;d<=MaxDifficulty;d++){
                    var r=Host(1);r.matchDifficulty=d;
                    var bot=r.roster.First(p=>p.bot);
                    var target=r.me;
                    bot.Place(Vector3.zero);bot.yaw=0;bot.pitch=0;bot.brain=new Brain();
                    target.Place(new Vector3(0,0,-8f));target.shield=0;
                    Time.unscaledTime+=1;
                    bot.brain.nextThink=0;
                    r.Think(bot,1f/60f);
                    Check(bot.brain.target==null,$"difficulty {d} spotted enemy behind its back without being hit");
                    r.AlertBot(bot,target,false);
                    Check(bot.brain.target==target,$"difficulty {d} failed to turn and lock attacker after hit");
                }
            });
            Case("campaign star rating evaluates clear, deaths, and time thresholds",()=>{
                Check(Campaign.EvaluateStars(false,0,10,300)==0,"uncleared must be 0 stars");
                Check(Campaign.EvaluateStars(true,5,200,300)==1,"cleared with >2 deaths must be 1 star");
                Check(Campaign.EvaluateStars(true,2,200,300)==2,"cleared with <=2 deaths must be 2 stars");
                Check(Campaign.EvaluateStars(true,1,150,300)==3,"cleared with <=1 death and <=50% time must be 3 stars");
                Check(Campaign.EvaluateStars(true,1,180,300)==2,"cleared with 1 death and >50% time must be 2 stars");
            });
            Case("campaign stage 4 fails immediately when player exceeds maxDeaths",()=>{
                var r=Create("CAMP");r.BeginCampaign(3);
                Check(r.campaignStage==3 && r.goal==12 && Campaign.Stages[3].maxDeaths==4,"stage 4 config mismatch");
                var enemy=r.roster.First(p=>p.bot);
                r.me.deaths=4;r.me.hp=10;r.me.shield=0;
                r.Damage(enemy,r.me,100,HitZone.Chest,0);
                Check(r.phase==Phase.Podium && r.winner.Contains("失败"),"expected campaign failure when deaths>4, got "+r.winner);
            });
            Case("v0.4.0 5-zone analytical hitbox resolves Head/Chest/Abdomen/Thigh/Limbs with anti-arm priority",()=>{
                var r=Practice(1);
                var target=r.roster.First(p=>p.bot);
                target.Place(new Vector3(0,0,10));target.yaw=180;target.shield=0;
                bool hitHead=TestHitZones(new Vector3(0,1.62f,0),Vector3.forward,target.Pos,target.yaw,20,out _,out var zHead);
                bool hitChest=TestHitZones(new Vector3(0,1.32f,0),Vector3.forward,target.Pos,target.yaw,20,out _,out var zChest);
                bool hitAbd=TestHitZones(new Vector3(0,1.06f,0),Vector3.forward,target.Pos,target.yaw,20,out _,out var zAbd);
                bool hitThigh=TestHitZones(new Vector3(0.11f,0.72f,0),Vector3.forward,target.Pos,target.yaw,20,out _,out var zThigh);
                bool hitLimb=TestHitZones(new Vector3(0.11f,0.28f,0),Vector3.forward,target.Pos,target.yaw,20,out _,out var zLimb);
                Check(hitHead && zHead==HitZone.Head,"expected Head, got "+zHead);
                Check(hitChest && zChest==HitZone.Chest,"expected Chest (anti-arm priority), got "+zChest);
                Check(hitAbd && zAbd==HitZone.Abdomen,"expected Abdomen, got "+zAbd);
                Check(hitThigh && zThigh==HitZone.Thigh,"expected Thigh, got "+zThigh);
                Check(hitLimb && zLimb==HitZone.Limbs,"expected Limbs, got "+zLimb);
            });
            Case("v0.4.0 SR-9 sniper zone damage and TDM friendly fire protection",()=>{
                Check(ZoneDamage(WeaponSniper,HitZone.Head)==180,"SR-9 head must be 180");
                Check(ZoneDamage(WeaponSniper,HitZone.Chest)==115,"SR-9 chest must be 115");
                Check(ZoneDamage(WeaponSniper,HitZone.Abdomen)==105,"SR-9 abdomen must be 105");
                Check(ZoneDamage(WeaponSniper,HitZone.Thigh)==105,"SR-9 thigh must be 105");
                Check(ZoneDamage(WeaponSniper,HitZone.Limbs)==100,"SR-9 limbs must be 100");
                var r=Create("TDM");r.preferredMode=1;r.practiceBots=3;r.Begin(false);
                var mate=r.roster.FirstOrDefault(p=>p!=r.me && p.faction==r.me.faction);
                Check(mate!=null,"TDM mode must assign at least one teammate");
                mate.shield=0;int beforeHp=mate.hp;
                r.Damage(r.me,mate,115,HitZone.Chest,WeaponSniper);
                Check(mate.hp==beforeHp,"TDM friendly fire must deal 0 damage");
            });
            Case("v0.6.0 SR-9 sniper penetrates 5 lined-up enemies in a single shot",()=>{
                var r=Create("PEN");r.preferredMode=0;r.practiceBots=5;r.ffaFreeSwitch=1;r.Begin(false);
                r.me.Place(Vector3.zero);r.me.yaw=0;r.me.pitch=0;r.me.shield=0;r.me.gun=WeaponSniper;r.me.primaryGun=WeaponSniper;r.me.focus=true;r.me.cool=0;
                var enemies=r.roster.Where(p=>p!=r.me).Take(5).ToArray();
                Check(enemies.Length==5,"expected 5 enemies for penetration test");
                for(int i=0;i<enemies.Length;i++){
                    enemies[i].Place(new Vector3(0,0,8f+i*4f));
                    enemies[i].yaw=180f;enemies[i].shield=0;enemies[i].hp=100;
                }
                int killsBefore=r.me.kills;
                r.Shoot(r.me);
                int dead=enemies.Count(e=>!e.Alive);
                Check(dead==5,"SR-9 must penetrate and kill all 5 lined-up enemies, dead="+dead);
                Check(r.me.kills-killsBefore==5,"SR-9 collateral must award 5 kills, got "+(r.me.kills-killsBefore));
            });
            Case("v0.6.0 200ms lag compensation rewinds remote hit and clamps beyond 200ms",()=>{
                var h=Host(0);var c=Attach(h,Create("REM"),1);
                var shooter=h.ByPeer(1);var target=h.me;
                shooter.Place(Vector3.zero);shooter.yaw=0;shooter.pitch=0;shooter.shield=0;shooter.cool=0;
                target.shield=0;
                Time.unscaledTime=10.00f;target.Place(new Vector3(0,0,10));RecordPoseHistory(target,10.00f);
                Time.unscaledTime=10.10f;target.body.position=new Vector3(0,0,10);RecordPoseHistory(target,10.10f);
                Time.unscaledTime=10.20f;target.body.position=new Vector3(4,0,10);RecordPoseHistory(target,10.20f);
                shooter.rttEstimate=0.20f; // 100ms one-way rewind -> samples 10.10s at (0,0,10)
                int hpBefore=target.hp;
                h.Shoot(shooter);
                Check(target.hp<hpBefore,"expected 100ms lag-comp rewind to hit target at previous position");
                // Beyond 200ms window must clamp to now - 0.20s
                Time.unscaledTime=10.45f;target.body.position=new Vector3(8,0,10);RecordPoseHistory(target,10.45f);
                Check(SamplePoseAt(target,10.00f,10.45f,out var clampedPos,out _,out _),"expected clamped pose sample");
                Check(clampedPos.x>3.9f,"lag-comp rewind exceeded 200ms clamp, got x="+clampedPos.x);
            });
            Case("v0.6.0 Msg.Hello syncs primary gun and Msg.Loadout queues next-life primary",()=>{
                var h=Host(0);
                var c=Create("SNIPER");c.preferredPrimary=WeaponSniper;
                Attach(h,c,1);
                var p=h.ByPeer(1);
                Check(p.primaryGun==WeaponSniper && p.gun==WeaponSniper,"Msg.Hello did not sync preferredPrimary");
                c.SendLoadout(2);ToHost(c,h);
                Check(p.queuedPrimary==2,"Msg.Loadout did not queue next-life primary");
                h.Respawn(p);
                Check(p.primaryGun==2 && p.gun==2,"Respawn did not apply queuedPrimary");
            });
            Case("v0.6.0 Msg.GrenadeThrow broadcasts flying grenade to client",()=>{
                var h=Host(0);var c=Attach(h,Create("GREN"),1);
                h.me.shield=0;h.me.cool=0;h.me.gun=WeaponGrenade;h.me.clip[WeaponGrenade]=2;
                h.wire.sent.Clear();
                h.ThrowGrenade(h.me,false);
                ToClient(h,c);
                Check(h.grenades.Count==1 && c.grenades.Count==1,"client did not spawn broadcast grenade");
            });
            Case("v0.6.0 steady ReceiveSnapshot reuses pooled records without list/hashset churn",()=>{
                var h=Host(2);var c=Attach(h,Create("POOL"),1);
                h.wire.sent.Clear();h.SendSnapshot();ToClient(h,c);
                int beforeCount=c.roster.Count;
                for(int n=0;n<30;n++){h.wire.sent.Clear();h.SendSnapshot();ToClient(h,c);}
                Check(c.roster.Count==beforeCount && c.snapshotCount>=31,"pooled ReceiveSnapshot lost roster integrity");
            });
            Case("v0.6.0 FFA rules enforce primary-only and symmetric mid-life free switch across network",()=>{
                var h=Create("FFA_HOST");h.preferredMode=0;h.ffaPrimaryOnly=1;h.ffaFreeSwitch=1;h.botCount=1;h.Begin(true);
                var c=Attach(h,Create("FFA_CLI"),1);
                Check(c.matchMode==0 && c.IsFfaPrimaryOnly && c.IsFfaFreeSwitch,"FFA rule bits did not sync over snapshot");
                var p=h.ByPeer(1);p.cool=0;
                // Primary-only blocks knife/pistol/grenade
                h.Simulate(p,new Intent{gun=WeaponKnife},1f/60f);
                Check(IsPrimary(p.gun),"primary-only mode allowed knife");
                // Free-switch allows mid-life primary change
                int nextPrimary=(p.primaryGun+1)%PrimaryCount;
                h.Simulate(p,new Intent{gun=nextPrimary},1f/60f);
                Check(p.gun==nextPrimary && p.primaryGun==nextPrimary,"free-switch FFA blocked mid-life primary swap");
                // Locked mode blocks mid-life primary change
                h.matchFfaRule=1; // primary-only + dead-to-switch
                int otherPrimary=(p.primaryGun+1)%PrimaryCount;
                h.Simulate(p,new Intent{gun=otherPrimary},1f/60f);
                Check(p.gun==nextPrimary,"dead-to-switch FFA allowed mid-life primary swap");
            });
            Case("low-latency net EasyTier relay sorting picks lowest RTT and demotes unreachable nodes",()=>{
                var sorted=EasyTierBridge.SortRelaysByRtt(new[]{
                    new RelayProbeResult{Uri="tcp://dead.example:11010",RttMs=-1,Reachable=false},
                    new RelayProbeResult{Uri="tcp://slow.example:11010",RttMs=180,Reachable=true},
                    new RelayProbeResult{Uri="tcp://fast.example:11010",RttMs=28,Reachable=true},
                    new RelayProbeResult{Uri="tcp://mid.example:11010",RttMs=45,Reachable=true},
                    new RelayProbeResult{Uri="tcp://fast.example:11010",RttMs=99,Reachable=true}
                });
                Check(sorted.Length==4,"expected deduplicated 4 relays, got "+sorted.Length);
                Check(sorted[0]=="tcp://fast.example:11010","lowest RTT relay should be first");
                Check(sorted[1]=="tcp://mid.example:11010","second lowest RTT relay should be second");
                Check(sorted[2]=="tcp://slow.example:11010","highest reachable RTT relay should be third");
                Check(sorted[3]=="tcp://dead.example:11010","unreachable relay should be last");
                Check(EasyTierBridge.FormatRelayLabel("tcp://183.230.36.171:11010",32)=="优选节点 183.230.36.171 · 32 ms","label format mismatch");
            });
            Case("low-latency net EasyTier custom relay normalizes, overrides selection, and clears cleanly",()=>{
                string prev=EasyTierBridge.CustomRelay;
                try{
                    Check(EasyTierBridge.TryNormalizeRelayUri("1.2.3.4:11010",out var norm) && norm=="tcp://1.2.3.4:11010","bare host:port normalization failed");
                    Check(!EasyTierBridge.TryNormalizeRelayUri("bad relay uri",out _),"invalid uri with spaces should fail");
                    EasyTierBridge.CustomRelay="1.2.3.4:11010";
                    Check(EasyTierBridge.CustomRelay=="tcp://1.2.3.4:11010","custom relay did not normalize");
                    Check(EasyTierBridge.SelectedRelayLabel.Contains("私有中继"),"selected label should indicate custom relay");
                    EasyTierBridge.CustomRelay="not valid";
                    Check(EasyTierBridge.CustomRelay=="tcp://1.2.3.4:11010","invalid custom relay overwrote previous valid value");
                    EasyTierBridge.CustomRelay="";
                    Check(EasyTierBridge.CustomRelay=="","custom relay did not clear");
                    Check(EasyTierBridge.SelectedRelayLabel.Contains("优选节点"),"clearing custom relay should fall back to probed selection");
                }finally{
                    EasyTierBridge.CustomRelay=prev;
                }
            });
            Case("Tab and M share the tactical map, Esc dismisses it before pause", () =>
            {
                var r = Practice(0);
                r.scores.pressed = true; Frame(r);
                Check(r.TacticalMapVisible && !r.mapOpen, "Tab did not hold the board");
                r.toggleMap.pressed = true; Frame(r);
                r.scores.pressed = r.toggleMap.pressed = false; Frame(r);
                Check(r.TacticalMapVisible && r.mapOpen, "releasing Tab lost the pinned map");
                r.escape.pressed = true; Frame(r);
                Check(!r.TacticalMapVisible && !r.pause, "Esc paused instead of dismissing the pin");
                r.escape.pressed = false; r.toggleMap.pressed = true; Frame(r);
                Check(r.TacticalMapVisible, "M did not open map");
                r.toggleMap.pressed = false; Frame(r);
                r.toggleMap.pressed = true; Frame(r);
                Check(!r.TacticalMapVisible && !r.pause, "M did not close map");
                r.Pause(true); Frame(r);
                Check(!r.mapOpen && !r.TacticalMapVisible, "M opened a map while paused");
            });
            Case("v0.6.0 gunfire sets 1.5s mapRevealUntil window on shooter", () =>
            {
                var r = Practice(1);
                var shooter = r.me;
                var target = r.roster.First(p => p != shooter);
                shooter.Place(Vector3.zero);
                shooter.yaw = 0f; shooter.pitch = 0f;
                shooter.shield = 0f; shooter.gun = 0; shooter.cool = 0f; shooter.reload = 0f;
                shooter.clip[0] = 30; shooter.held = false; shooter.mapRevealUntil = 0f;
                target.Place(new Vector3(0f, 0f, 10f));
                target.yaw = 180f; target.shield = 0f; target.hp = 100; target.mapRevealUntil = 0f;
                Time.unscaledTime = 5.0f;

                r.Simulate(shooter, new Intent { attack = true, gun = 0 }, 1f / 60f);
                Check(shooter.mapRevealUntil > 0f, "gunfire did not arm mapRevealUntil on shooter");
                Check(Math.Abs(shooter.mapRevealUntil - (5.0f + 1.5f)) < 1e-4f,
                    "gunfire reveal window must be now+1.5s, got " + shooter.mapRevealUntil);
                Check(target.mapRevealUntil == 0f, "victim mapRevealUntil must stay 0 when shot at");
                Check(target.hp < 100, "shot did not resolve against the placed target");

                Time.unscaledTime = 6.0f;
                shooter.cool = 0f; shooter.held = false;
                r.Simulate(shooter, new Intent { attack = true, gun = 0 }, 1f / 60f);
                Check(Math.Abs(shooter.mapRevealUntil - (6.0f + 1.5f)) < 1e-4f,
                    "re-firing must refresh the window to now+1.5s, got " + shooter.mapRevealUntil);
                Check(Time.time <= shooter.mapRevealUntil, "reveal expired before 1.5s");
                Time.unscaledTime = 7.5f + 0.001f;
                Check(Time.time > shooter.mapRevealUntil, "reveal did not expire after 1.5s");
            });
            Case("guest sees remote gunfire for 1.5s, secondary pellets never extend it", () =>
            {
                var h = Host();
                var c = Attach(h);
                var remote = c.ById(h.me.id);
                h.me.cool = 0;
                h.Simulate(h.me, new Intent { gun = 0, attack = true }, .016f);
                Time.unscaledTime += .08f;
                ToClient(h, c);
                float until = Time.time + 1.5f;
                Check(Math.Abs(remote.mapRevealUntil - until) < .0001f && c.me.mapRevealUntil == 0,
                    "guest did not reveal the remote shooter on receipt");
                Time.unscaledTime += .15f;
                h.EmitShot(h.me, Vector3.forward, Vector3.zero, false, false);
                ToClient(h, c);
                Check(remote.mapRevealUntil == until, "pellet refreshed fire marker");
                h.Simulate(h.me, new Intent { gun = 0, attack = true }, .2f);
                ToClient(h, c);
                Check(remote.mapRevealUntil > until, "new shot did not refresh remote marker");
            });
            Case("respawn discards old fire marker on host and guest, including remote pilots", () =>
            {
                var h = Host();
                var c = Attach(h);
                var remote = c.ById(h.me.id);
                h.me.mapRevealUntil = remote.mapRevealUntil = c.me.mapRevealUntil = Time.time + 1.5f;
                h.Restart();
                h.SendSnapshot();
                ToClient(h, c);
                Check(h.me.mapRevealUntil == 0 && remote.mapRevealUntil == 0 && c.me.mapRevealUntil == 0,
                    "a new life inherited a shot from the last round");
            });
            Case("remote crouching changes the eye height used for map line of sight", () =>
            {
                var h = Host();
                var c = Attach(h);
                var remote = c.ById(h.me.id);
                float standing = remote.Eye.y - remote.Pos.y;
                h.me.crouch = true;
                h.SendSnapshot();
                ToClient(h, c);
                for (int i = 0; i < 8; i++) Frame(c);
                Check(remote.Eye.y - remote.Pos.y < standing - .1f, "remote eyes stayed at standing height");
                h.me.crouch = false;
                h.SendSnapshot();
                ToClient(h, c);
                for (int i = 0; i < 8; i++) Frame(c);
                Check(Math.Abs(remote.Eye.y - remote.Pos.y - standing) < .001f, "remote eyes stayed crouched");
            });
            Case("v0.6.0 Wave 5 weapon recoil hierarchy preserves VX < AX < MR < SG < SR with increased punch", () =>
            {
                float Wave5PeakPitch(int gun, float ad = 0f, float crouch = 0f)
                {
                    var spring = new FeelSpring();
                    spring.PunchWeapon(gun, ad, crouch);
                    float peak = 0f;
                    const float dt = 1f / 240f;
                    for (int i = 0; i < 240; i++)
                    {
                        spring.Step(dt);
                        float mag = -spring.PitchOffset(1f);
                        if (mag > peak) peak = mag;
                    }
                    return peak;
                }

                float vx = Wave5PeakPitch(2);
                float ax = Wave5PeakPitch(0);
                float mr = Wave5PeakPitch(3);
                float sg = Wave5PeakPitch(1);
                float sr = Wave5PeakPitch(4);
                Check(vx < ax && ax < mr && mr < sg && sg < sr,
                    $"Wave 5 recoil hierarchy broken: VX={vx:F3} AX={ax:F3} MR={mr:F3} SG={sg:F3} SR={sr:F3}");

                Check(vx > 0.56f, $"VX-45 punch not increased over Wave 4 baseline 0.552: {vx:F3}");
                Check(ax > 0.96f, $"AX-30 punch not increased over Wave 4 baseline 0.950: {ax:F3}");
                Check(mr > 2.16f, $"MR-12 punch not increased over Wave 4 baseline 2.152: {mr:F3}");
                Check(sg > 3.39f, $"SG-7 punch not increased over Wave 4 baseline 3.386: {sg:F3}");
                Check(sr > 4.42f, $"SR-9 punch not increased over Wave 4 baseline 4.414: {sr:F3}");

                var pVx = FeelSpring.GetWeaponProfile(2);
                var pAx = FeelSpring.GetWeaponProfile(0);
                var pMr = FeelSpring.GetWeaponProfile(3);
                var pSg = FeelSpring.GetWeaponProfile(1);
                var pSr = FeelSpring.GetWeaponProfile(4);
                Check(pVx.PitchImpulse == -72f && pVx.PitchFrequency == 27f && pVx.YawImpulse == 38f && pVx.YawFrequency == 26f, "VX-45 Wave 5 profile mismatch");
                Check(pAx.PitchImpulse == -96f && pAx.PitchFrequency == 21f && pAx.YawImpulse == 30f && pAx.YawFrequency == 22f, "AX-30 Wave 5 profile mismatch");
                Check(pMr.PitchImpulse == -152f && pMr.PitchFrequency == 18f && pMr.YawImpulse == 24f && pMr.YawFrequency == 20f, "MR-12 Wave 5 profile mismatch");
                Check(pSg.PitchImpulse == -185f && pSg.PitchFrequency == 14f && pSg.YawImpulse == 48f && pSg.YawFrequency == 15f, "SG-7 Wave 5 profile mismatch");
                Check(pSr.PitchImpulse == -215f && pSr.PitchFrequency == 13f && pSr.YawImpulse == 32f && pSr.YawFrequency == 16f, "SR-9 Wave 5 profile mismatch");

                double e = Math.E;
                Check(Math.Abs(vx - 72.0 / (27.0 * e)) < 0.02, $"VX-45 peak {vx:F3} != analytic {72.0 / (27.0 * e):F3}");
                Check(Math.Abs(ax - 96.0 / (21.0 * e)) < 0.02, $"AX-30 peak {ax:F3} != analytic {96.0 / (21.0 * e):F3}");
                Check(Math.Abs(mr - 152.0 / (18.0 * e)) < 0.02, $"MR-12 peak {mr:F3} != analytic {152.0 / (18.0 * e):F3}");
                Check(Math.Abs(sg - 185.0 / (14.0 * e)) < 0.02, $"SG-7 peak {sg:F3} != analytic {185.0 / (14.0 * e):F3}");
                Check(Math.Abs(sr - 215.0 / (13.0 * e)) < 0.02, $"SR-9 peak {sr:F3} != analytic {215.0 / (13.0 * e):F3}");

                float srAds = Wave5PeakPitch(4, 1f, 0f);
                float srCrouchAds = Wave5PeakPitch(4, 1f, 1f);
                Check(Math.Abs(srAds - sr * 0.75f) < 0.02f, $"SR-9 ADS punch {srAds:F3} != 0.75x hip {sr:F3}");
                Check(Math.Abs(srCrouchAds - sr * 0.5625f) < 0.02f, $"SR-9 ADS+crouch punch {srCrouchAds:F3} != 0.5625x hip {sr:F3}");
            });
            Case("v0.6.0 Wave 10 match combat stats accumulate accurately and reset on restart", () =>
            {
                var r = Practice(1);
                var shooter = r.me;
                var target = r.roster.First(p => p != shooter);
                shooter.Place(Vector3.zero); shooter.yaw = 0f; shooter.pitch = 0f; shooter.shield = 0f;
                shooter.primaryGun = 0; shooter.gun = 0; shooter.clip[0] = 30; shooter.cool = 0f; shooter.reload = 0f;
                target.Place(new Vector3(0f, 0f, 5f)); target.yaw = 180f; target.shield = 0f; target.hp = 100;
                UnityEngine.Random.testSpread = Vector2.zero;

                // First shot hits head for 52 damage (not lethal yet)
                r.Shoot(shooter);
                Check(shooter.shotsFired == 1 && shooter.shotsHit == 1, $"expected 1/1 shot hit, got {shooter.shotsHit}/{shooter.shotsFired}");
                Check(shooter.damageDealt == 52, $"expected 52 damageDealt, got {shooter.damageDealt}");
                Check(shooter.headKills == 0 && shooter.bestStreak == 0, "non-lethal hit must not increment headKills or bestStreak");

                // Second shot finishes with a headshot kill
                r.Shoot(shooter);
                Check(shooter.shotsFired == 2 && shooter.shotsHit == 2, $"expected 2/2 shot hit, got {shooter.shotsHit}/{shooter.shotsFired}");
                Check(shooter.damageDealt == 104, $"expected 104 damageDealt, got {shooter.damageDealt}");
                Check(shooter.headKills == 1 && shooter.bestStreak == 1, $"expected headKills=1 bestStreak=1, got {shooter.headKills}/{shooter.bestStreak}");

                // Third shot misses into empty space
                shooter.yaw = 90f;
                r.Shoot(shooter);
                Check(shooter.shotsFired == 3 && shooter.shotsHit == 2, $"expected 2/3 after miss, got {shooter.shotsHit}/{shooter.shotsFired}");

                string summary = r.GetPodiumSummaryText();
                Check(summary.Contains("命中率 67%"), $"expected 67% accuracy in summary: {summary}");
                Check(summary.Contains("爆头率 100%"), $"expected 100% headshot rate in summary: {summary}");
                Check(summary.Contains("最高连杀 1") && summary.Contains("总伤害 104"), $"unexpected summary text: {summary}");

                // Restart cleanly resets all stats and cached summary
                r.Restart();
                Check(shooter.shotsFired == 0 && shooter.shotsHit == 0 && shooter.headKills == 0 && shooter.bestStreak == 0 && shooter.damageDealt == 0,
                    "Restart must zero all combat stats");
                string resetSummary = r.GetPodiumSummaryText();
                Check(resetSummary == "命中率 0% · 爆头率 0% · 最高连杀 0 · 总伤害 0", $"unexpected reset summary: {resetSummary}");
            });
            Case("live client summary includes the winning round in the very first podium packet", () =>
            {
                var h=Host();
                var c=Attach(h);
                var p=h.ByPeer(1);
                h.goal=1;
                p.Place(Vector3.zero);p.yaw=p.pitch=p.shield=0;
                h.me.Place(new Vector3(0,0,5));h.me.shield=0;
                UnityEngine.Random.testSpread=Vector2.zero;
                h.Shoot(p);
                h.SendSnapshot();
                ToClient(h,c);
                Check(c.me.shotsFired==1 && c.me.shotsHit==1 && c.me.damageDealt==52,"missing live stats");
                h.Shoot(p);
                ToClient(h,c);
                Check(c.phase==Phase.Podium && c.me.shotsHit==2 && c.me.shotsFired==2,"winning hit arrived late");
                Check(c.GetPodiumSummaryText()=="命中率 100% · 爆头率 100% · 最高连杀 1 · 总伤害 104",
                    "client summary "+c.GetPodiumSummaryText());
                h.Restart();
                ToClient(h,c);
                Check(c.me.shotsFired==0 && c.me.damageDealt==0 && c.me.bestStreak==0 && c.me.headKills==0,
                    "summary carried into next round");
            });
            Case("invalid personal combat statistics are rejected before applying the roster", () =>
            {
                for(int field=0;field<5;field++){
                    var h=Host();
                    var c=Attach(h);
                    var local=c.me;
                    h.ByPeer(1).hp=13;
                    h.SendSnapshot();
                    var bytes=h.wire.sent.Last().data;
                    PacketBuffer.PutInt(bytes,bytes.Length-PersonalStatsBytes+4*field,field==0 || field==4?-1:1);
                    ToClient(h,c);
                    Check(!c.client && local.hp==100,"bad stats applied at field "+field);
                }
            });
            Case("v0.6.0 Wave 10 weapon inspect triggers and cancels immediately on fire, ADS, reload, or swap", () =>
            {
                var r = Practice(1);
                var p = r.me;
                p.shield = 0f; p.reload = 0f; r.focusPhase = 0f; r.swapDelay = 0f; r.mouseGuard = 0f;
                p.primaryGun = 0; p.gun = 0; r.selected = 0;

                // Trigger inspect
                r.inspect.pressed = true;
                r.ReadControls(p);
                r.inspect.pressed = false;
                Check(r.IsInspecting && r.inspectRemain > 1.4f, "F-key inspect did not start for firearm");

                // Interrupt on fire
                r.fire.pressed = true;
                r.ReadControls(p);
                r.fire.pressed = false;
                Check(!r.IsInspecting && r.inspectRemain == 0f, "fire did not cancel inspect immediately");

                // Trigger again and interrupt on ADS
                r.inspect.pressed = true;
                r.ReadControls(p);
                r.inspect.pressed = false;
                Check(r.IsInspecting, "inspect did not re-trigger before ADS test");
                r.scope.pressed = true;
                r.ReadControls(p);
                r.scope.pressed = false;
                Check(!r.IsInspecting && r.inspectRemain == 0f, "ADS did not cancel inspect immediately");

                // Trigger again and interrupt on reload
                r.inspect.pressed = true;
                r.ReadControls(p);
                r.inspect.pressed = false;
                Check(r.IsInspecting, "inspect did not re-trigger before reload test");
                r.reload.pressed = true;
                r.ReadControls(p);
                r.reload.pressed = false;
                Check(!r.IsInspecting && r.inspectRemain == 0f, "reload did not cancel inspect immediately");

                // Trigger again and interrupt on weapon swap
                r.inspect.pressed = true;
                r.ReadControls(p);
                r.inspect.pressed = false;
                Check(r.IsInspecting, "inspect did not re-trigger before swap test");
                r.SelectWeapon(WeaponKnife);
                Check(!r.IsInspecting && r.inspectRemain == 0f, "weapon swap did not cancel inspect immediately");
            });
            Case("wave11 assist tracking awards teammate kill within 6s and >= 35 damage only", () =>
            {
                var r = Create("ASSIST-HOST");
                r.preferredMode = 1;
                r.Begin(false);
                var ally = r.AddPilot(++r.nextId, "ALLY", true, -1, r.me.faction);
                var enemy = r.roster.First(p => p.faction != r.me.faction);
                r.Respawn(ally);
                r.Respawn(enemy);
                enemy.shield = 0f;
                r.me.assists = 0;

                // Case A: damage >= 35 within 6s -> counts assist and sets assistUntil
                Time.unscaledTime = 10.0f;
                enemy.hp = 100;
                r.Damage(r.me, enemy, 20, HitZone.Chest, 0);
                Time.unscaledTime = 12.0f;
                r.Damage(r.me, enemy, 15, HitZone.Chest, 0);
                Check(QualifiesForAssist(enemy, r.me.id, 12.0f), "35 cumulative damage within 6s should qualify");
                Time.unscaledTime = 15.5f;
                r.Damage(ally, enemy, 65, HitZone.Head, 0);
                Check(r.me.assists == 1, $"expected 1 assist for 35 dmg within 5.5s, got {r.me.assists}");
                Check(r.assistUntil > Time.time, "assist banner timer should be armed");

                // Case B: damage < 35 within 6s -> no assist
                r.Respawn(enemy);
                enemy.shield = 0f;
                r.assistUntil = 0f;
                Time.unscaledTime = 20.0f;
                r.Damage(r.me, enemy, 34, HitZone.Chest, 0);
                Check(!QualifiesForAssist(enemy, r.me.id, 20.5f), "34 damage should not qualify for assist");
                Time.unscaledTime = 21.0f;
                r.Damage(ally, enemy, 66, HitZone.Head, 0);
                Check(r.me.assists == 1, $"expected assist count unchanged for 34 dmg, got {r.me.assists}");
                Check(r.assistUntil <= Time.time, "assist banner should not trigger for 34 dmg");

                // Case C: damage >= 35 but older than 6s -> no assist
                r.Respawn(enemy);
                enemy.shield = 0f;
                r.assistUntil = 0f;
                Time.unscaledTime = 30.0f;
                r.Damage(r.me, enemy, 50, HitZone.Chest, 0);
                Time.unscaledTime = 36.1f;
                Check(!QualifiesForAssist(enemy, r.me.id, 36.1f), "damage older than 6s should expire");
                r.Damage(ally, enemy, 50, HitZone.Head, 0);
                Check(r.me.assists == 1, $"expected assist count unchanged after 6s window, got {r.me.assists}");
                Check(r.assistUntil <= Time.time, "assist banner should not trigger after 6s expiry");
            });
            Case("wave11 shutdown triggers only when killing an enemy on streak >= 3", () =>
            {
                var r = Practice(1);
                var enemy = r.roster.First(p => p != r.me);
                r.me.shield = 0f;
                enemy.shield = 0f;

                Check(!IsShutdownStreak(2), "streak 2 must not trigger shutdown");
                Check(IsShutdownStreak(3), "streak 3 must trigger shutdown");

                // Streak < 3 -> no shutdown
                Time.unscaledTime = 10.0f;
                r.shutdownUntil = 0f;
                enemy.hp = 100;
                enemy.streak = 2;
                r.Damage(r.me, enemy, 100, HitZone.Head, WeaponSniper);
                Check(r.shutdownUntil <= Time.time, "killing streak=2 enemy must not trigger shutdown banner");

                // Streak >= 3 -> triggers shutdown
                r.Respawn(enemy);
                enemy.shield = 0f;
                Time.unscaledTime = 15.0f;
                r.shutdownUntil = 0f;
                enemy.hp = 100;
                enemy.streak = 3;
                r.Damage(r.me, enemy, 100, HitZone.Head, WeaponSniper);
                Check(r.shutdownUntil > Time.time, "killing streak=3 enemy must trigger shutdown banner");
                Check(r.shutdownVictim == enemy.name, "shutdownVictim mismatch");
            });
            Case("wave15 grenadeCharge, assists, and streak sync authoritatively across wire", () =>
            {
                var h = Host();
                var c = Attach(h);
                var hp = h.ByPeer(1);
                hp.assists = 3;
                hp.streak = 4;
                h.wire.sent.Clear();
                h.SendSnapshot();
                foreach (var frame in h.wire.sent.Where(f => f.peer == 1))
                    c.wire.incoming.Enqueue((0, frame.data));
                c.NetworkTick();
                Check(c.me.assists == 3 && c.me.streak == 4, $"expected synced assists=3 streak=4, got {c.me.assists}/{c.me.streak}");

                c.wire.sent.Clear();
                Time.unscaledTime += 1f;
                c.Submit(new Intent { gun = WeaponGrenade, attack = true, grenadeCharge = 1f });
                foreach (var frame in c.wire.sent)
                    h.wire.incoming.Enqueue((1, frame.data));
                h.NetworkTick();
                Check(Mathf.Abs(hp.command.grenadeCharge - 1f) < 0.01f, $"expected remote grenadeCharge=1.0, got {hp.command.grenadeCharge}");
            });
            Case("automatic fire builds feedback heat without changing authoritative ballistics", () =>
            {
                var h = Host();
                var p = h.me;
                int w = p.gun;
                var shot = new Intent { gun = w, attack = true };
                var idle = new Intent { gun = w };
                var ballistics = FeelSpring.GetBallistics(w);
                p.cool = 0f;
                h.Simulate(p, shot, 1f / 60f);
                Check(Mathf.Abs(p.recoilHeat - ballistics.HeatPerShot) < .0001f, "first shot heat mismatch");

                for (int n = 0; n < 9; n++)
                {
                    float previous = p.recoilHeat;
                    h.Simulate(p, shot, Delay[w]);
                    Check(p.recoilHeat > previous || p.recoilHeat == 1f, "automatic fire did not build heat");
                    Check(Mathf.Abs(p.ballisticHeat - ballistics.HeatPerShot) < .0001f && p.burstShots == 1,
                        "feedback heat changed the authoritative shot pattern");
                }
                Check(p.recoilHeat == 1f, "feedback heat did not cap at one");
                h.Simulate(p, idle, .2f);
                Check(p.recoilHeat > 0f && p.recoilHeat < 1f, "feedback heat did not cool after firing stopped");
                h.Simulate(p, idle, .4f);
                Check(p.recoilHeat == 0f && p.ballisticHeat == 0f && p.burstShots == 0, "heat did not fully recover");

                h.Simulate(p, shot, 1f / 60f);
                h.Simulate(p, new Intent { gun = WeaponPistol }, 1f / 60f);
                Check(p.gun == WeaponPistol && p.recoilHeat == 0f && p.recoilHeatHold == 0f &&
                    p.ballisticHeat == 0f && p.burstShots == 0, "authoritative switch retained recoil state");
            });
            Case("client heat builds immediately and shot acknowledgments never add heat", () =>
            {
                var h = Host();
                var c = Attach(h);
                var p = h.ByPeer(1);
                int w = p.gun;
                var shot = new Intent { gun = w, attack = true };
                var idle = new Intent { gun = w };
                c.me.cool = p.cool = 0f;

                shot = c.PredictEffects(c.me, shot, 1f / 60f);
                float firstHeat = c.me.recoilHeat;
                Check(firstHeat > 0f, "predicted first shot missed heat");
                h.Simulate(p, shot, 1f / 60f);
                int confirmations = c.ownShots;
                ToClient(h, c);
                Check(c.ownShots == confirmations + 1 && c.me.recoilHeat == firstHeat,
                    "prompt acknowledgment did not preserve one heat increment");

                shot = c.PredictEffects(c.me, shot, Delay[w]);
                float burstHeat = c.me.recoilHeat;
                Check(burstHeat > firstHeat && c.me.ballisticHeat == 0f, "predicted burst did not build visual heat only");
                h.Simulate(p, shot, Delay[w]);
                c.PredictEffects(c.me, idle, .2f);
                float coolingHeat = c.me.recoilHeat;
                Check(c.predictedShot < -.05f && coolingHeat > 0f && coolingHeat < burstHeat,
                    "late acknowledgment test did not reach the cooling and fallback path");
                ToClient(h, c);
                Check(c.ownShots == confirmations + 2 && c.me.recoilHeat == coolingHeat,
                    "late acknowledgment added heat");
                Check(c.sound.localShots == 2 && c.gun.fired == 2, "late acknowledgment repeated recoil or gunshot");
                c.PredictEffects(c.me, idle, .4f);
                Check(c.me.recoilHeat == 0f, "client heat did not fully recover");
            });
            Case("batched confirmations preserve each predicted shot exactly once and keep impacts", () =>
            {
                var h = Host();
                var c = Attach(h);
                var p = h.ByPeer(1);
                var shot = new Intent { gun = p.gun, attack = true };
                c.me.cool = p.cool = 0;
                for (int i = 0; i < 3; i++)
                {
                    Time.unscaledTime += Delay[p.gun];
                    shot = c.PredictEffects(c.me, shot, Delay[p.gun]);
                    h.Simulate(p, shot, Delay[p.gun]);
                    h.EmitShot(p, Vector3.forward, Vector3.zero, false, false);
                }
                Time.unscaledTime += 1.25f;
                c.PredictEffects(c.me, new Intent { gun = p.gun }, 1.25f);
                c.aimBloom = 0;
                ToClient(h, c);
                Check(c.ownShots == 3 && c.gun.fired == 3 && c.sound.localShots == 3 && c.aimBloom == 0,
                    "delayed burst replayed camera kick, flash or sound");
                Check(c.effects.impacts == 6, "missing main or secondary impact");
                h.Simulate(p, shot, Delay[p.gun]);
                ToClient(h, c);
                Check(c.ownShots == 4 && c.gun.fired == 4 && c.sound.localShots == 4,
                    "unpredicted shot was suppressed");
            });
            Case("a rejected prediction never masks a new press, even inside 100 ms", () =>
            {
                var h = Host();
                var c = Attach(h);
                var p = h.ByPeer(1);
                var shot = new Intent { gun = p.gun, attack = true };
                c.me.cool = p.cool = 0;
                h.Simulate(p, shot, .016f);
                ToClient(h, c);
                Check(c.gun.fired == 1 && c.sound.localShots == 1 && c.me.recoilHeat > 0,
                    "a confirmed shot without prediction did not kick or add heat");
                c.Submit(c.PredictEffects(c.me, shot, .2f));
                ToHost(c,h);
                int rejected=p.command.triggerId;
                Frame(h,.01f);
                Check(p.shotsFired==1 && rejected>0,"host should reject shot during cooldown");
                c.Submit(c.PredictEffects(c.me, new Intent { gun = p.gun }, .04f));
                c.Submit(c.PredictEffects(c.me, shot, .04f));
                ToHost(c,h);
                Check(p.command.triggerId>rejected && c.gun.fired==2,"new press should be unpredicted");
                p.cool=0;
                Frame(h,.01f);
                ToClient(h, c);
                Check(c.gun.fired == 3 && c.sound.localShots == 3 && c.me.recoilHeat > 0 && c.pendingFire.Count==0,
                    "a rejected prediction hid a later valid shot");
            });
            Case("a released tap retains its press id after 1.4 seconds of simulated round trip", () =>
            {
                var h=Host();
                var c=Attach(h);
                var p=h.ByPeer(1);
                c.me.cool=p.cool=0;
                var tap=c.PredictEffects(c.me,new Intent{gun=p.gun,attack=true},.01f);
                c.Submit(tap);
                c.Submit(c.PredictEffects(c.me,new Intent{gun=p.gun},.01f));
                Time.unscaledTime+=.7f;
                ToHost(c,h);
                Check(tap.triggerId>0 && p.tap && !p.command.attack && p.press.triggerId==tap.triggerId,"lost buffered press");
                Frame(h,.01f);
                Time.unscaledTime+=.7f;
                c.PredictEffects(c.me,new Intent{gun=p.gun},1.4f);
                c.aimBloom=0;
                ToClient(h,c);
                Check(c.ownShots==1 && c.gun.fired==1 && c.sound.localShots==1 && c.effects.impacts==1,
                    "tap echoed or lost its impact");
                Check(c.pendingFire.Count==0 && c.me.recoilHeat==0 && c.aimBloom==0,"tap reheated weapon");
            });
            Case("a late rifle round cannot kick or consume a new pistol prediction", () =>
            {
                var h=Host();
                var c=Attach(h);
                var p=h.ByPeer(1);
                c.me.cool=p.cool=0;
                int rifle=p.gun;
                var shot=c.PredictEffects(c.me,new Intent{gun=rifle,attack=true},.01f);
                h.Simulate(p,shot,.01f);
                h.Simulate(p,shot,Delay[rifle]); // only the first was predicted
                c.SelectWeapon(WeaponPistol);
                c.PredictEffects(c.me,new Intent{gun=WeaponPistol},.3f);
                var pistol=c.PredictEffects(c.me,new Intent{gun=WeaponPistol,attack=true},.01f);
                float heat=c.me.recoilHeat;
                c.aimBloom=0;
                ToClient(h,c);
                Check(c.me.gun==WeaponPistol && c.effects.impacts==2 && c.effects.lastImpactGun==rifle,
                    "late impacts lost or attributed to the new weapon");
                Check(c.gun.fired==2 && c.sound.localShots==2 && c.me.recoilHeat==heat && c.aimBloom==0,
                    "late rifle round kicked the pistol");
                Check(c.pendingFire.Count==1 && c.pendingFire.Peek().triggerId==pistol.triggerId,"lost pistol prediction");
                p.gun=WeaponPistol;
                h.EmitShot(p,Vector3.forward,Vector3.zero,false,true,pistol.triggerId);
                ToClient(h,c);
                Check(c.pendingFire.Count==0 && c.gun.fired==2 && c.ownShots==3,"pistol confirmation repeated");
            });
            Case("previous-life impacts cannot reveal or shake a respawned pilot", () =>
            {
                var h=Host();
                var c=Attach(h);
                var p=h.ByPeer(1);
                h.EmitShot(p,Vector3.forward,Vector3.zero,false,true,1);
                var late=h.wire.sent.Last().data;
                h.wire.sent.Clear();
                h.Respawn(p);h.SendSnapshot();ToClient(h,c);
                c.me.cool=0;
                c.PredictEffects(c.me,new Intent{gun=p.gun,attack=true},.01f);
                c.wire.incoming.Enqueue((0,late));c.NetworkTick();
                Check(c.client && c.me.life==p.life && c.ownShots==0 && c.effects.impacts==0 && !c.me.RevealedByShot,
                    "old-life shot applied");
                Check(c.gun.fired==1 && c.pendingFire.Count==1,"old-life confirmation stole the new shot");
            });
            Case("predicted switch, snapshot correction and respawn clear client heat", () =>
            {
                var h = Host();
                var c = Attach(h);
                var p = h.ByPeer(1);
                int w = c.me.gun;
                c.me.cool = 0f;
                c.PredictEffects(c.me, new Intent { gun = w, attack = true }, 1f / 60f);
                Check(c.me.recoilHeat > 0f, "switch test did not start with heat");
                c.SelectWeapon(WeaponPistol);
                Check(c.me.gun == WeaponPistol && c.me.recoilHeat == 0f && c.me.recoilHeatHold == 0f,
                    "predicted switch retained heat");
                c.PredictEffects(c.me, new Intent { gun = WeaponPistol }, .15f);
                c.PredictEffects(c.me, new Intent { gun = WeaponPistol, attack = true }, 1f / 60f);
                Check(c.me.recoilHeat > 0f, "pistol did not start building its own heat");

                Time.unscaledTime += .3f;
                h.SendSnapshot();
                ToClient(h, c);
                Check(c.me.gun == w && c.me.recoilHeat == 0f && c.me.recoilHeatHold == 0f,
                    "snapshot weapon correction retained heat");

                c.me.cool = p.cool = 0f;
                var shot = new Intent { gun = w, attack = true };
                shot = c.PredictEffects(c.me, shot, .25f);
                h.Simulate(p, shot, 1f / 60f);
                Check(c.me.recoilHeat > 0f && p.recoilHeat > 0f && p.ballisticHeat > 0f, "respawn test did not start with heat");
                int life = c.me.life;
                h.Respawn(p);
                h.SendSnapshot();
                ToClient(h, c);
                Check(c.me.life == life + 1 && c.me.recoilHeat == 0f && c.me.recoilHeatHold == 0f && c.predictedShot == 0f,
                    "client respawn retained recoil state");
                Check(p.recoilHeat == 0f && p.recoilHeatHold == 0f && p.ballisticHeat == 0f && p.burstShots == 0,
                    "authoritative respawn retained recoil state");
            });
            Case("wave16 client predicted grenade reconciles with host broadcast without duplicates", () =>
            {
                var h = Host();
                var c = Attach(h);
                c.me.gun = WeaponGrenade;
                c.me.clip[WeaponGrenade] = 1;
                c.me.cool = 0f;
                c.me.held = false;
                c.me.heldAlt = false;
                c.predictedShot = 0f;
                c.grenades.Clear();

                Time.unscaledTime = 50f;
                c.PredictEffects(c.me, new Intent { gun = WeaponGrenade, attack = true, grenadeCharge = 0.8f }, 1f / 60f);
                Check(c.grenades.Count == 1 && c.grenades[0].predicted, "client did not spawn predicted grenade");

                Vector3 authPos = c.grenades[0].pos + new Vector3(0.2f, 0f, 0.2f);
                Vector3 authVel = c.grenades[0].vel * 1.02f;
                Time.unscaledTime = 50.06f;
                c.ReconcileOrSpawnGrenade(authPos, authVel, GrenadeFuse - 0.05f);
                Check(c.grenades.Count == 1, $"expected 1 reconciled grenade, got {c.grenades.Count}");
                Check(!c.grenades[0].predicted && (c.grenades[0].pos - authPos).sqrMagnitude < 1e-5f, "predicted grenade did not reconcile to host state");
            });
            Case("wave16 unconfirmed predicted grenade expires after timeout", () =>
            {
                var h = Host();
                var c = Attach(h);
                c.me.gun = WeaponGrenade;
                c.me.clip[WeaponGrenade] = 1;
                c.me.cool = 0f;
                c.me.held = false;
                c.me.heldAlt = false;
                c.predictedShot = 0f;
                c.grenades.Clear();

                Time.unscaledTime = 60f;
                c.PredictEffects(c.me, new Intent { gun = WeaponGrenade, attack = true, grenadeCharge = 0.5f }, 1f / 60f);
                Check(c.grenades.Count == 1 && c.grenades[0].predicted, "expected predicted grenade spawned");

                Time.unscaledTime = 60f + GrenadePredictTimeout + 0.05f;
                c.TickGrenades(0.02f);
                Check(c.grenades.Count == 0, $"expected unconfirmed predicted grenade to expire, got {c.grenades.Count}");
            });
            Case("wave16 packet reader roundtrip and zero-alloc ranks order", () =>
            {
                var buf = new PacketBuffer(64);
                buf.Begin(Msg.Hello);
                buf.Write("断空Tester");
                buf.Write((byte)2);
                buf.Write(true);
                buf.Write(-42);
                buf.Write(3.25f);
                buf.Write(new Vector3(1.5f, -2.25f, 9f));
                byte[] wire = buf.Finish();

                var reader = new PacketReader();
                reader.Reset(wire);
                Check((Msg)reader.ReadByte() == Msg.Hello, "packet reader msg mismatch");
                Check(reader.ReadString() == "断空Tester", "packet reader string mismatch");
                Check(reader.ReadByte() == 2, "packet reader byte mismatch");
                Check(reader.ReadByte() == 1, "packet reader bool mismatch");
                Check(reader.ReadInt32() == -42, "packet reader int mismatch");
                Check(Mathf.Abs(reader.ReadSingle() - 3.25f) < 1e-6f, "packet reader float mismatch");
                Check(Mathf.Abs(reader.ReadSingle() - 1.5f) < 1e-6f && Mathf.Abs(reader.ReadSingle() + 2.25f) < 1e-6f && Mathf.Abs(reader.ReadSingle() - 9f) < 1e-6f, "packet reader vec mismatch");
                Check(reader.AtEnd, "packet reader expected AtEnd");
                bool threw = false;
                try { reader.ReadByte(); } catch (EndOfStreamException) { threw = true; }
                Check(threw, "packet reader should throw EndOfStreamException past end");

                var h = Host();
                h.roster[0].kills = 3; h.roster[0].deaths = 2;
                var p2 = h.AddPilot(2, "B", true, -1); p2.kills = 5; p2.deaths = 4;
                var p3 = h.AddPilot(3, "C", true, -1); p3.kills = 3; p3.deaths = 1;
                var ranked = h.Ranks();
                Check(ranked.Count == 3 && ranked[0].id == 2 && ranked[1].id == 3 && ranked[2].id == h.roster[0].id,
                    $"unexpected Ranks order: {ranked[0].id},{ranked[1].id},{ranked[2].id}");
            });
            RunTimingChecks();
            RunFeelChecks();
            Console.WriteLine("CASES "+ran+" PASS "+(ran-failed)+" FAIL "+failed);
            return failed==0?0:1;
        }
    }
}
