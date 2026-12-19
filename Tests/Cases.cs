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
                c.Submit(new Intent{gun=2});Time.unscaledTime+=.017f;
                c.Submit(new Intent{attack=true});
                ToHost(c,h);Frame(h);
                Check(h.wire.dropped.Contains(1),"missing Drop");
                Check(p.clip[0]==30 && h.ByPeer(1)==null,"rejected peer fired or retained a seat");
            });
            Case("disconnect invalidates bot target before next Think",()=>{
                var h=Host(1);Attach(h);var b=h.roster.First(p=>p.bot);
                b.brain.target=h.ByPeer(1);b.brain.nextThink=Time.time+.2f;b.brain.sees=true;
                h.wire.incoming.Enqueue((1,null));h.NetworkTick();
                Check(b.brain.target==null && !b.brain.sees && b.brain.nextThink<=Time.time,"bot retained player");
                h.Think(b,.01f);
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
            RunTimingChecks();
            Console.WriteLine("CASES "+ran+" PASS "+(ran-failed)+" FAIL "+failed);
            return failed==0?0:1;
        }
    }
}
