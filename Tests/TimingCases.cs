// Compiled by Verify.ps1 with the deterministic transport, never into a player.
using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static readonly int[] Frequencies={60,75,90,120,144,165,240};
        sealed class Measure
        {
            public int hz,inputs,snapshots;
            public float sprint,brake,peak,rifle30,rifle31,shotgun8,manual,swap;
        }
        static Relay Grounded()
        {
            var h=Host();var p=h.me;p.Place(Vector3.zero);p.grounded=true;
            p.move=Vector3.zero;p.fall=p.cool=0;p.yaw=p.pitch=0;
            return h;
        }
        static List<float> Times(int hz,int gun,int count,bool reload=false,bool swap=false)
        {
            var h=Grounded();var p=h.me;
            if(IsPrimary(gun) && !swap)p.primaryGun=gun;
            p.gun=swap?0:gun;
            if(reload)p.clip[gun]=1;
            var result=new List<float>();int shots=h.shotsSeen;
            for(int frame=0;frame<10*hz && result.Count<count;frame++){
                bool fire=!IsSemiAuto(gun) || !swap || (frame>0 && p.cool<=1f/hz+.0001f);
                h.Simulate(p,new Intent{gun=gun,attack=fire,reload=reload && frame==0},1f/hz);
                if(shots!=h.shotsSeen){
                    Check(h.shotsSeen==shots+1,"multiple trigger pulls on one frame");
                    result.Add(frame/(float)hz);shots=h.shotsSeen;
                }
            }
            Check(result.Count==count,"missing shot");return result;
        }
        static Measure Sample(int hz)
        {
            var m=new Measure{hz=hz};float dt=1f/hz;
            var h=Grounded();var p=h.me;
            for(int i=0;i<hz;i++)h.Move(p,new Intent{axis=new Vector2(0,1),sprint=true},dt);
            m.sprint=p.Pos.z;
            for(int i=0;i<hz;i++)h.Move(p,default,dt);
            m.brake=p.Pos.z-m.sprint;
            for(int i=0;i<hz;i++){
                h.Move(p,new Intent{jump=i==0},dt);
                m.peak=Math.Max(m.peak,p.Pos.y);
            }
            var rifle=Times(hz,0,31);
            m.rifle30=rifle[29];m.rifle31=rifle[30];
            m.shotgun8=Times(hz,1,8)[7];m.manual=Times(hz,0,1,true)[0];m.swap=Times(hz,WeaponPistol,1,false,true)[0];
            Time.unscaledTime=1;h=Host();var c=Attach(h);
            h.packetTimer=MatchSnapshotPeriod;h.wire.sent.Clear();c.wire.sent.Clear();
            for(int i=0;i<hz*2;i++){
                Time.unscaledTime=1+i/(float)hz;Time.deltaTime=dt;
                c.Submit(default);h.Update();
            }
            m.inputs=c.wire.sent.Count;
            m.snapshots=h.wire.sent.Count(f=>f.data[0]==(byte)Msg.Snapshot);
            Console.WriteLine($"HZ {hz,3}  sprint {m.sprint:F5} brake {m.brake:F5} apex {m.peak:F5}  R30 {m.rifle30:F5} R31 {m.rifle31:F5} SG8 {m.shotgun8:F5} reload {m.manual:F5} swap {m.swap:F5}  inputs {m.inputs} snapshots {m.snapshots}");
            return m;
        }
        static void CheckShotTiming(IEnumerable<Measure> ms,Func<Measure,float> time,float expected)
        {
            foreach(var m in ms){
                float delay=time(m)-expected;
                Check(delay>=-.00003f && delay<=1f/m.hz+.00003f,$"{m.hz} Hz error {delay*1000:F2} ms");
            }
        }
        // Deliver input and snapshots through the real serializers. Simulate both
        // render clocks and a fixed one-way delay without opening network sockets.
        static void DelayedSprint(int hostHz,int clientHz)
        {
            Time.unscaledTime=1;
            var h=Host();var c=Attach(h);var peer=h.ByPeer(1);
            peer.Place(Vector3.zero);c.me.Place(Vector3.zero);
            peer.grounded=c.me.grounded=true;
            var up=new Queue<(int tick,byte[] data)>();
            var down=new Queue<(int tick,byte[] data)>();
            const int ticks=720,delay=10; // 13.89 ms each way
            float homeError=0,maxReverse=0,maxSteady=0,prev=0;
            for(int t=0;t<4*ticks;t++){
                Time.unscaledTime=1+t/(float)ticks;
                if(t%(ticks/hostHz)==0){
                    while(up.Count>0 && up.Peek().tick<=t)h.wire.incoming.Enqueue((1,up.Dequeue().data));
                    Time.deltaTime=1f/hostHz;h.Update();
                    foreach(var f in h.wire.sent)down.Enqueue((t+delay,f.data));
                    h.wire.sent.Clear();
                }
                if(t%(ticks/clientHz)==0){
                    while(down.Count>0 && down.Peek().tick<=t)c.wire.incoming.Enqueue((0,down.Dequeue().data));
                    Time.deltaTime=1f/clientHz;c.NetworkTick();
                    var input=t<ticks?new Intent{axis=new Vector2(0,1),sprint=true}:
                        t<2*ticks?new Intent{axis=new Vector2(0,1),sprint=true,yaw=180}:new Intent{yaw=180};
                    c.Move(c.me,input,Time.deltaTime);c.Submit(input);
                    foreach(var f in c.wire.sent)up.Enqueue((t+delay,f.data));
                    c.wire.sent.Clear();
                    if(t>ticks/2 && t<ticks){
                        maxSteady=Math.Max(maxSteady,c.me.correction.magnitude);
                        maxReverse=Math.Max(maxReverse,prev-c.me.Pos.z);
                    }
                    prev=c.me.Pos.z;
                }
            }
            homeError=(c.me.Pos-peer.Pos).magnitude;
            Console.WriteLine($"LAN {hostHz}/{clientHz} Hz peakSteadyCorrection {maxSteady:F5} reverse {maxReverse:F5} endError {homeError:F5}");
            Check(c.client && homeError<.041f && maxReverse==0 && maxSteady<.081f,"delayed sprint or stop failed");
        }
        static void DelayedSprintStop(int hostHz,int clientHz,int delayTicks)
        {
            Time.unscaledTime=1;
            var h=Host();var c=Attach(h);var peer=h.ByPeer(1);
            peer.Place(Vector3.zero);c.me.Place(Vector3.zero);
            peer.grounded=c.me.grounded=true;
            var up=new Queue<(int tick,byte[] data)>();
            var down=new Queue<(int tick,byte[] data)>();
            const int ticks=720;
            float maxReverse=0,maxSteady=0,prev=0;
            // 1.5 s steady sprint followed by 1.5 s abrupt brake to full stop.
            for(int t=0;t<3*ticks;t++){
                Time.unscaledTime=1+t/(float)ticks;
                if(t%(ticks/hostHz)==0){
                    while(up.Count>0 && up.Peek().tick<=t)h.wire.incoming.Enqueue((1,up.Dequeue().data));
                    Time.deltaTime=1f/hostHz;h.Update();
                    foreach(var f in h.wire.sent)down.Enqueue((t+delayTicks,f.data));
                    h.wire.sent.Clear();
                }
                if(t%(ticks/clientHz)==0){
                    while(down.Count>0 && down.Peek().tick<=t)c.wire.incoming.Enqueue((0,down.Dequeue().data));
                    Time.deltaTime=1f/clientHz;c.NetworkTick();
                    var input=t<3*ticks/2 ? new Intent{axis=new Vector2(0,1),sprint=true} : default;
                    c.Move(c.me,input,Time.deltaTime);c.Submit(input);
                    foreach(var f in c.wire.sent)up.Enqueue((t+delayTicks,f.data));
                    c.wire.sent.Clear();
                    if(t>ticks/2 && t<3*ticks/2){
                        maxSteady=Math.Max(maxSteady,c.me.correction.magnitude);
                        maxReverse=Math.Max(maxReverse,prev-c.me.Pos.z);
                    }
                    prev=c.me.Pos.z;
                }
            }
            float stopError=(c.me.Pos-peer.Pos).magnitude;
            Console.WriteLine($"STOP {hostHz}/{clientHz} Hz delay={delayTicks*1000f/ticks:F2}ms peakSteady={maxSteady:F5} reverse={maxReverse:F5} stopError={stopError:F5}");
            Check(c.client && maxSteady<.005f && maxReverse==0 && stopError<.020f,
                $"sprint/stop gate failed: steady={maxSteady:F4} reverse={maxReverse:F4} stopError={stopError:F4}");
        }
        static void RunTimingChecks()
        {
            var ms=Frequencies.Select(Sample).ToArray();
            const float brake=8.5f*8.5f/(2*46);
            Case("sprint travel within 0.2 mm of analytic distance",()=>
                Check(ms.All(m=>Math.Abs(m.sprint-(8.5f-brake))<.0002f),"acceleration depends on frame rate"));
            Case("braking within 0.2 mm of analytic distance",()=>
                Check(ms.All(m=>Math.Abs(m.brake-brake)<.0002f),"braking depends on frame rate"));
            Case("sampled jump apex within 1 mm",()=>
                Check(ms.All(m=>Math.Abs(m.peak-7.25f*7.25f/46)<.001f),"frame-dependent height"));
            Case("rifle 30th shot within one render interval",()=>CheckShotTiming(ms,m=>m.rifle30,29*.108f));
            Case("rifle automatic reload and 31st shot",()=>CheckShotTiming(ms,m=>m.rifle31,30*.108f+1.55f));
            Case("shotgun automatic reload and 8th shot",()=>CheckShotTiming(ms,m=>m.shotgun8,7*.78f+2.12f));
            Case("hold to shoot on first manual reload completion frame",()=>CheckShotTiming(ms,m=>m.manual,1.55f));
            Case("weapon switch cooldown",()=>CheckShotTiming(ms,m=>m.swap,.28f));
            Case("60 Hz continuous input at all tested render rates",()=>
                Check(ms.All(m=>Math.Abs(m.inputs-120)<=1),"unstable update count in two seconds"));
            Case(MatchSnapshotHz+" Hz match snapshots at all tested render rates",()=>
                Check(ms.All(m=>m.snapshots==MatchSnapshotHz*2),"snapshot drift over two seconds"));
            Case("first snapshot after restart within one network tick",()=>{
                var h=Host();Attach(h);h.Finish();h.Restart();h.wire.sent.Clear();
                for(int i=0;i<6;i++)Frame(h,1f/120);
                Check(h.wire.sent.Any(f=>f.data[0]==(byte)Msg.Snapshot),"podium timer carried over");
            });
            Case("settled authoritative position cancels stale pull",()=>{
                var h=Host();var c=Attach(h);var remote=h.ByPeer(1);var at=c.me.Pos;
                remote.Place(at+Vector3.forward*.8f);h.SendSnapshot();ToClient(h,c);
                Check(c.me.correction.z>0,"no initial correction");
                remote.Place(at);h.SendSnapshot();ToClient(h,c);
                Check(c.me.correction.sqrMagnitude<1e-10f,"queued correction survived a matching snapshot");
            });
            Case("one snapshot of steady sprint lead does not pull backwards",()=>{
                var h=Host();var c=Attach(h);var p=c.me;var host=h.ByPeer(1);
                p.move=Vector3.forward*8.5f;
                p.targetPos=p.Pos-p.move*.08f;
                host.Place(p.Pos-p.move*.04f);h.SendSnapshot();ToClient(h,c);
                Check(p.correction.magnitude<.001f,$"backward debt {p.correction.magnitude:F3} m");
                host.Place(p.Pos-Vector3.forward*.9f);h.SendSnapshot();ToClient(h,c);
                Check(p.correction.z<-.1f,"genuine divergence not corrected");
                var hard=p.Pos+Vector3.forward*3;host.Place(hard);h.SendSnapshot();ToClient(h,c);
                Check((p.Pos-hard).sqrMagnitude<1e-9f && p.correction.sqrMagnitude==0,"large correction not snapped");
            });
            Case("fire pulse between packets sends the press angle",()=>{
                var h=Host();var c=Attach(h);c.Submit(default);ToHost(c,h);
                Time.unscaledTime+=1f/240;
                c.Submit(new Intent{attack=true,yaw=57,focus=true});ToHost(c,h);
                var input=h.ByPeer(1).command;
                Check(input.attack && input.focus && input.yaw==57,"trigger delayed until later mouse direction");
            });
            Case("release and second look in same host frame keep tap ray",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);
                h.me.shield=0;h.me.Place(Vector3.forward*5);p.Place(Vector3.zero);p.cool=0;
                c.Submit(new Intent{attack=true,yaw=0,focus=true});Time.unscaledTime+=.02f;
                c.Submit(new Intent{yaw=90});ToHost(c,h);Frame(h);
                Check(h.me.hp==52 && p.clip[0]==29 && !p.command.attack,"later aim redirected a short tap");
                Frame(h);Check(p.yaw==90,"new look direction did not resume");
            });
            Case("short tap keeps ADS spread at press time",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);
                h.me.shield=0;h.me.Place(Vector3.forward*65);p.Place(Vector3.zero);p.cool=0;
                UnityEngine.Random.testSpread=new Vector2(1,0);
                try {
                    c.Submit(new Intent{attack=true,focus=true});Time.unscaledTime+=.02f;
                    c.Submit(default);ToHost(c,h);Frame(h);
                    Check(h.me.hp==52 && !p.focus,"release changed the spread of the prior shot");
                } finally {UnityEngine.Random.testSpread=default;}
            });
            Case("winning tap keeps latest view in the final snapshot",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);h.goal=1;
                h.me.shield=0;h.me.hp=48;h.me.Place(Vector3.forward*5);p.Place(Vector3.zero);p.cool=0;
                c.Submit(new Intent{attack=true,focus=true});Time.unscaledTime+=.02f;
                c.Submit(new Intent{yaw=90,pitch=17});ToHost(c,h);Frame(h);ToClient(h,c);
                Check(c.phase==Phase.Podium && c.me.kills==1,"the winning shot missed");
                Check(c.me.targetYaw==90 && c.me.targetPitch==17 && !c.me.focus,"press angle leaked into the podium");
            });
            Case("an updated held sample followed by release is not a second press",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);p.cool=0;
                c.Submit(new Intent{attack=true});ToHost(c,h);Frame(h);
                p.cool=0;Time.unscaledTime+=.02f;c.Submit(new Intent{attack=true});
                Time.unscaledTime+=.02f;c.Submit(default);ToHost(c,h);Frame(h);
                Check(p.clip[0]==29 && !p.command.attack,"late shot after release");
            });
            Case("a tap on a different weapon is never transferred",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);p.cool=0;
                c.Submit(new Intent{gun=1,attack=true});Time.unscaledTime+=.02f;
                c.Submit(default);ToHost(c,h);Frame(h);
                Check(p.clip[0]==30 && p.clip[1]==7,"a shotgun press fired a rifle");
            });
            Case("a fall cannot apply the prior life's switch to the new pilot",()=>{
                var h=Host();var c=Attach(h);var p=h.ByPeer(1);int life=p.life;
                p.motor.testVoid=true;p.Place(Vector3.up*(-7));
                c.Submit(new Intent{gun=1,attack=true});ToHost(c,h);Frame(h);
                Check(p.life==life+1 && p.gun==0 && !p.command.attack,"pre-respawn input applied");
            });
            Case("unchanged host, perpendicular or vertical error still corrected",()=>{
                var h=Host();var c=Attach(h);var p=c.me;var host=h.ByPeer(1);
                p.move=Vector3.forward*8.5f;
                host.Place(p.Pos-p.move*.04f);
                h.SendSnapshot();ToClient(h,c);h.SendSnapshot();ToClient(h,c);
                Check(p.correction.z<-.1f,"stationary server treated as predicted travel");
                host.Place(p.Pos+new Vector3(.25f,.15f,0));h.SendSnapshot();ToClient(h,c);
                Check(p.correction.x>.1f && p.correction.y>.05f,"side or vertical error suppressed");
            });
            Case("movement direction and stop edges reach host without waiting",()=>{
                var h=Host();var c=Attach(h);
                c.Submit(default);ToHost(c,h);
                Time.unscaledTime+=1f/240;c.Submit(new Intent{axis=new Vector2(0,1)});ToHost(c,h);
                Check(h.ByPeer(1).command.axis.y==1,"movement start delayed");
                Time.unscaledTime+=1f/240;c.Submit(new Intent{axis=new Vector2(0,-1)});ToHost(c,h);
                Check(h.ByPeer(1).command.axis.y==-1,"reversal delayed");
                Time.unscaledTime+=1f/240;c.Submit(default);ToHost(c,h);
                Check(h.ByPeer(1).command.axis.y==0,"stop delayed");
            });
            Case("post-hitch input has no backlog burst",()=>{
                var h=Host();var c=Attach(h);
                c.Submit(default);Time.unscaledTime+=.25f;c.Submit(default);
                Time.unscaledTime+=.004f;c.Submit(default);
                Check(c.wire.sent.Count==2,"input backlog after hitch");
            });
            Case("gun swap cancels reload without granting rounds",()=>{
                var h=Grounded();var p=h.me;p.clip[0]=4;
                h.Simulate(p,new Intent{reload=true},1f/60);
                h.Simulate(p,new Intent{gun=WeaponPistol,attack=true},1f/60);
                Check(p.clip[0]==4 && p.stock[0]==120 && p.clip[WeaponPistol]==Mag[WeaponPistol] && p.reload==0 && p.cool>0,"switch/reload order");
            });
            Case("mixed 60/240 Hz delayed sprint and reversal",()=>DelayedSprint(60,240));
            Case("mixed 240/60 Hz delayed sprint and reversal",()=>DelayedSprint(240,60));
            Case("mixed 144/120 Hz delayed sprint and reversal",()=>DelayedSprint(144,120));
            Case("delayed sprint and abrupt stop gate (60/60, 144/240, 240/60 Hz)",()=>{
                DelayedSprintStop(60,60,10);
                DelayedSprintStop(144,240,10);
                DelayedSprintStop(240,60,10);
            });
            Case("prediction correction scales lead by authoritative snapshot span and honors stops",()=>{
                var h=Host();var c=Attach(h);var p=c.me;var host=h.ByPeer(1);
                p.move=Vector3.forward*8.5f;
                // Seed a 40 ms steady lead behind local prediction at real non-dividing 144 Hz host intervals.
                p.Place(Vector3.forward*20f);
                host.Place(p.Pos-p.move*.04f);
                h.SendSnapshot();ToClient(h,c);
                foreach(float span in new[]{MatchSnapshotPeriod,4f/144f,5f/144f,1f/60f}){
                    h.remaining-=span;
                    p.body.position+=p.move*span;
                    host.Place(host.Pos+p.move*span);
                    h.SendSnapshot();ToClient(h,c);
                    Check(p.correction.magnitude<.001f,$"steady sprint pulled back {p.correction.magnitude:F4} m on span {span*1000:F2} ms");
                }
                // Half-speed wall scrape trims allowed lead to 50% and pulls back the excess.
                h.remaining-=MatchSnapshotPeriod;
                p.body.position+=p.move*MatchSnapshotPeriod;
                host.Place(host.Pos+p.move*(MatchSnapshotPeriod*.5f));
                h.SendSnapshot();ToClient(h,c);
                Check(p.correction.z<-.08f,$"partial wall obstruction not pulled back: {p.correction.z:F4} m");
                // Full stop on host sets progress == 0 and pulls back immediately.
                h.remaining-=MatchSnapshotPeriod;
                p.body.position+=p.move*MatchSnapshotPeriod;
                h.SendSnapshot();ToClient(h,c);
                Check(p.correction.z<-.18f,$"stopped host did not override prediction: {p.correction.z:F4} m");
            });
            Case("idle time never accelerates a new burst",()=>{
                var h=Grounded();var p=h.me;var cmd=new Intent{attack=true};
                h.Simulate(p,cmd,1f/60);for(int i=0;i<40;i++)h.Simulate(p,default,1f/60);
                h.Simulate(p,cmd,1f/60);Check(Math.Abs(p.cool-.108f)<1e-5f,"idle time counted toward new shot");
            });
            Case("uneven frame times do not change sustained fire cadence",()=>{
                var h=Grounded();var p=h.me;int shots=0;float t=0;
                for(int i=0;shots<30 && i<800;i++){
                    float dt=1f/Frequencies[(i*3)%Frequencies.Length];
                    if(i>0)t+=dt;
                    h.Simulate(p,new Intent{attack=true},dt);
                    if(shots==h.shotsSeen)continue;
                    float error=t-shots*.108f;
                    Check(error>=-.00003f && error<=dt+.00003f,$"shot {shots+1} error {error*1000:F2} ms");
                    shots=h.shotsSeen;
                }
                Check(shots==30,"not enough rounds fired");
            });
        }
    }
}
