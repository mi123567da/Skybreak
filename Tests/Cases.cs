using System;
using System.Collections.Generic;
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
                Check(WeaponSkinKeys.Length==4 && WeaponSkinNames.Length==4,"skin catalog mismatch");
                Check(NormalizeWeaponSkinKey("GunFinish")=="GunFinish","default skin");
                Check(NormalizeWeaponSkinKey("GunFinish_ForgeSignal")=="GunFinish_ForgeSignal","forge skin");
                Check(NormalizeWeaponSkinKey("GunFinish_Saltline")=="GunFinish_Saltline","saltline skin");
                Check(NormalizeWeaponSkinKey("GunFinish_Nightfall")=="GunFinish_Nightfall","nightfall skin");
                Check(NormalizeWeaponSkinKey(null)=="GunFinish","null fallback");
                Check(NormalizeWeaponSkinKey("")=="GunFinish","empty fallback");
                Check(NormalizeWeaponSkinKey("GunFinish_Unknown")=="GunFinish","unknown fallback");
                Check(NormalizeWeaponSkinKey("gunfinish_saltline")=="GunFinish","case-sensitive fallback");
                Check(WeaponSkinIndexOf("GunFinish_ForgeSignal")==1,"forge index");
                Check(WeaponSkinIndexOf("GunFinish_Saltline")==2,"saltline index");
                Check(WeaponSkinIndexOf("GunFinish_Nightfall")==3,"nightfall index");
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
                for(int flag=0;flag<5;flag++){
                    var h=Host();Attach(h);var p=h.ByPeer(1);
                    byte bad=(byte)(flag%2==0?2:255);
                    var invalidFlag=Packet(Msg.Input,w=>{
                        w.Write(p.life);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write((byte)0);
                        for(int i=0;i<5;i++)w.Write(i==flag?bad:(byte)0);
                    });
                    h.wire.incoming.Enqueue((1,invalidFlag));h.NetworkTick();
                    Check(h.wire.dropped.Contains(1)&&h.ByPeer(1)==null,"accepted non-boolean input flag "+flag);
                }
                {
                    var h=Host();Attach(h);var p=h.ByPeer(1);
                    var trailing=Packet(Msg.Input,w=>{
                        w.Write(p.life);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write((byte)0);
                        w.Write(false);w.Write(false);w.Write(false);w.Write(false);w.Write(false);
                    }).Concat(new byte[]{0x7f}).ToArray();
                    h.wire.incoming.Enqueue((1,trailing));h.NetworkTick();
                    Check(h.wire.dropped.Contains(1)&&h.ByPeer(1)==null,"accepted input trailing payload");
                }
                {
                    var h=Host(7);var last=h.roster.Last();
                    var badHello=Packet(Msg.Hello,w=>w.Write("INTRUDER")).Concat(new byte[]{0x01}).ToArray();
                    h.wire.incoming.Enqueue((9,badHello));h.NetworkTick();
                    Check(h.wire.dropped.Contains(9)&&h.ByPeer(9)==null&&h.roster.Contains(last)&&h.wire.sent.Count==0,
                        "hello with trailing payload mutated room or sent snapshot");
                }
            });
            Case("invalid host flags, non-finite vectors and trailing payload are rejected",()=>{
                for(int kind=0;kind<4;kind++){
                    var h=Host();var c=Attach(h);int id=h.me.id;
                    var shot=Packet(Msg.Shot,w=>{
                        w.Write(id);
                        Vec(w,kind==2?new Vector3(float.PositiveInfinity,0,0):kind==3?new Vector3(float.NegativeInfinity,0,0):Vector3.zero);
                        Vec(w,Vector3.forward);
                        w.Write(kind==0?(byte)2:(byte)0);w.Write(kind==1?(byte)255:(byte)1);
                    });
                    c.wire.incoming.Enqueue((0,shot));c.NetworkTick();
                    Check(!c.client&&c.phase==Phase.Home&&c.me==null,"accepted bad shot kind "+kind);
                }
                {
                    var h=Host();var c=Attach(h);int id=h.me.id;
                    var trailingShot=Packet(Msg.Shot,w=>{
                        w.Write(id);Vec(w,Vector3.zero);Vec(w,Vector3.forward);w.Write(false);w.Write(true);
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
                Physics.wall=float.PositiveInfinity;h.Shoot(h.me);Check(p.hp==52,"expected 48 head damage");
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
                var h=Host(1);var bot=h.roster.First(p=>p.bot);
                h.me.Place(Vector3.forward*5);h.me.shield=0;
                bot.Place(Vector3.zero);bot.gun=0;bot.yaw=bot.pitch=0;
                h.Shoot(bot);int original=100-h.me.hp;
                h.me.hp=100;h.difficulty=2;h.Shoot(bot);
                Check(original>0 && 100-h.me.hp==original,"bot head damage changed "+original+" to "+(100-h.me.hp));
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
                for(int w=0;w<Weapons;w++){p.clip[w]=w+1;p.stock[w]=2*w+5;}
                p.gun=3;h.me.gun=2;h.SendSnapshot();ToClient(h,c);
                Check(c.me.gun==3 && c.ById(h.me.id).gun==2 && p.clip.SequenceEqual(c.me.clip)
                    && p.stock.SequenceEqual(c.me.stock),"wrong clip or gun");
            });
            var bodyShots=new (int damage,int effects)[]{(24,1),(9*17,9),(15,1),(56,1)};
            for(int weapon=0;weapon<Weapons;++weapon){
                int w=weapon;
                Case(Models[w]+" single shot body damage and impact count",()=>{
                    var h=Grounded();Attach(h);var target=h.ByPeer(1);
                    target.shield=0;target.Place(Vector3.forward*5);
                    UnityEngine.Random.testSpread=Vector2.zero;
                    h.me.gun=w;h.me.pitch=5; // Aim from eye level at the chest, 5 m away.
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
                    var h=Grounded();var p=h.me;p.gun=w;p.clip[w]=Mag[w]-4;p.stock[w]=3;
                    h.Simulate(p,new Intent{gun=w,reload=true},.01f);
                    Check(p.reload>0 && p.stock[w]==3,"instant transfer");
                    for(int n=0;n<240;n++)h.Simulate(p,new Intent{gun=w},.01f);
                    Check(p.clip[w]==Mag[w]-1 && p.stock[w]==0 && p.reload==0,"reload cap");
                    h.Respawn(p);Check(p.gun==w && p.clip[w]==Mag[w] && p.stock[w]>0,"lost weapon");
                });
            }
            Case("VX-45 keeps close damage and starts falloff before rifle range",()=>{
                var close=Grounded();Attach(close);var closeTarget=close.ByPeer(1);
                closeTarget.shield=0;closeTarget.Place(Vector3.forward*5);
                close.me.gun=2;close.me.pitch=5;UnityEngine.Random.testSpread=Vector2.zero;
                close.Shoot(close.me);
                Check(close.lastDamage==15,"close VX damage "+close.lastDamage);
                var far=Grounded();Attach(far);var farTarget=far.ByPeer(1);
                farTarget.shield=0;farTarget.Place(Vector3.forward*20);
                far.me.gun=2;far.me.pitch=1.2f;UnityEngine.Random.testSpread=Vector2.zero;
                far.Shoot(far.me);
                Check(far.lastDamage<15 && far.lastDamage>=9,"mid-range VX damage "+far.lastDamage);
            });
            Case("MR-12 fires once per press even after cooldown",()=>{
                var h=Grounded();var p=h.me;p.gun=3;
                for(int n=0;n<240;n++)h.Simulate(p,new Intent{gun=3,attack=true},.01f);
                Check(p.clip[3]==11,"repeated fire");
                h.Simulate(p,new Intent{gun=3},.01f);
                h.Simulate(p,new Intent{gun=3,attack=true},.01f);
                Check(p.clip[3]==10,"missed follow-up");
            });
            Case("MR-12 remote click coalesced before a host frame",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);p.gun=3;p.cool=0;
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
            RunTimingChecks();
            RunFeelChecks();
            Console.WriteLine("CASES "+ran+" PASS "+(ran-failed)+" FAIL "+failed);
            return failed==0?0:1;
        }
    }
}
