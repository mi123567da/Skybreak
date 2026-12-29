using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Skybreak
{
    // Test-only room measurements. This file is never imported into Assets.
    public sealed partial class Relay
    {
        static Relay MetricCreate(string name)
        {
            var r=new GameObject(name).AddComponent<Relay>();
            r.playerName=name; r.address="127.0.0.1"; r.rng=new System.Random(42);
            r.starts=new[]{new Vector3(0,0,10),new Vector3(0,0,-10),new Vector3(10,0,0),new Vector3(-10,0,0),new Vector3(0,0,20),new Vector3(0,0,-20),new Vector3(20,0,0),new Vector3(-20,0,0)};
            r.nav=new ArenaNav();
            r.view=r.gameObject.AddComponent<Camera>(); r.gunCam=r.gameObject.AddComponent<Camera>();
            r.effects=r.gameObject.AddComponent<ImpactFX>(); r.sound=r.gameObject.AddComponent<Soundscape>();
            r.gun=new GameObject("gun").AddComponent<ViewGun>();
            r.Bind(); r.Home();
            return r;
        }

        static Relay MetricHost()
        {
            var h=MetricCreate("HOST");
            h.botCount=0; h.Begin(true);
            return h;
        }

        static void MetricToHost(Relay c,Relay h,int peer)
        {
            foreach(var frame in c.wire.sent)h.wire.incoming.Enqueue((peer,frame.data));
            c.wire.sent.Clear();h.NetworkTick();
        }

        static void MetricToClient(Relay h,Relay c,int peer)
        {
            foreach(var frame in h.wire.sent)if(frame.peer==peer)c.wire.incoming.Enqueue((0,frame.data));
            h.wire.sent.RemoveAll(frame=>frame.peer==peer);c.NetworkTick();
        }

        static Relay MetricAttach(Relay h,int peer)
        {
            var c=MetricCreate("GUEST"+peer);c.Join();
            c.wire.incoming.Enqueue((0,Array.Empty<byte>()));c.NetworkTick();
            MetricToHost(c,h,peer);MetricToClient(h,c,peer);
            if(!c.client||c.me==null||h.ByPeer(peer)==null)throw new Exception("metric attach failed");
            return c;
        }

        static double SnapshotSchedule(int hz,int renderHz)
        {
            float period=1f/hz,dt=1f/renderHz,timer=period;
            double last=-1,maxGap=0;int count=0;
            for(int frame=0;frame<renderHz*3;frame++)
            {
                float now=(frame+1)*dt;timer-=dt;
                if(timer<=.000001f)
                {
                    if(last>=0)maxGap=Math.Max(maxGap,now-last);
                    last=now;count++;
                    timer+=period;
                    if(timer<=0)timer=period;
                }
            }
            Console.WriteLine($"SCHEDULE hz={hz,2} render={renderHz,3} count3s={count,3} maxGapMs={maxGap*1000,7:F3}");
            return maxGap;
        }

        static void LegacySendSnapshot(Relay h)
        {
            if(!h.hosting || h.wire==null)return;
            foreach(var recipient in h.roster){
                if(recipient.peer<0)continue;
                h.wire.Send(recipient.peer,Packet(Msg.Snapshot,w=>{
                    w.Write(recipient.id);w.Write(h.round);w.Write((byte)h.stage);
                    w.Write((byte)((h.matchMode&1)|((h.matchFfaRule&3)<<1)));
                    w.Write(h.teamScore[0]);w.Write(h.teamScore[1]);
                    w.Write(h.remaining);w.Write(h.goal);w.Write(h.phase==Phase.Podium);
                    w.Write(h.winner);w.Write((byte)h.roster.Count);
                    foreach(var p in h.roster){
                        w.Write(p.id);w.Write(p.life);w.Write(p.name);w.Write(p.bot);w.Write((byte)p.faction);
                        Vec(w,p.Pos);w.Write(p.yaw);w.Write(p.pitch);w.Write(p.pace);w.Write(p.hp);
                        w.Write(p.kills);w.Write(p.deaths);w.Write(p.assists);w.Write(p.streak);w.Write(p.gun);w.Write((byte)p.primaryGun);w.Write(p.shield);w.Write(p.respawn);
                        w.Write(p.sprint);w.Write(p.focus);w.Write(p.crouch);w.Write(p.reload);w.Write(p.cool);
                        for(int n=0;n<Weapons;n++){w.Write(p.clip[n]);w.Write(p.stock[n]);}
                    }
                    w.Write(recipient.shotsFired);w.Write(recipient.shotsHit);w.Write(recipient.headKills);
                    w.Write(recipient.bestStreak);w.Write(recipient.damageDealt);
                }));
            }
        }

        static void LegacySubmitInput(Relay c,Intent cmd)
        {
            c.wire.Send(0,Packet(Msg.Input,w=>{
                w.Write(c.me.life);w.Write(cmd.axis.x);w.Write(cmd.axis.y);w.Write(cmd.yaw);w.Write(cmd.pitch);
                w.Write((byte)cmd.gun);w.Write(cmd.sprint);w.Write(cmd.focus);w.Write(cmd.jump);w.Write(cmd.attack);w.Write(cmd.reload);w.Write(cmd.crouch);
                w.Write((byte)Mathf.RoundToInt(Mathf.Clamp01(cmd.grenadeCharge)*255f));w.Write(cmd.triggerId);
            }));
        }

        static (double us,double allocBytes) Measure(Action action,int iterations=1000)
        {
            action(); // Warmup reusable buffers and JIT paths.
            long before=GC.GetAllocatedBytesForCurrentThread();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            for(int n=0;n<iterations;n++)action();
            watch.Stop();
            long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            return (watch.Elapsed.TotalMilliseconds*1000.0/iterations,(double)allocated/iterations);
        }

        public static int RunNetworkMetrics()
        {
            int snapshotsPerSecond=int.TryParse(Environment.GetEnvironmentVariable("SKYBREAK_SNAPSHOT_HZ"),out int configuredHz) ? configuredHz : MatchSnapshotHz;
            const int inputsPerSecond=60;
            Console.WriteLine($"ROOM METRICS defaultHz={MatchSnapshotHz} reportHz={snapshotsPerSecond} protocol=v3");
            foreach(int clientCount in new[]{1,2,4,7})
            {
                Time.unscaledTime=1;Time.deltaTime=1f/60;
                var h=MetricHost();var clients=new List<Relay>();
                for(int peer=1;peer<=clientCount;peer++)clients.Add(MetricAttach(h,peer));

                // Compare per-recipient BinaryWriter with the shared roster plus personal stats.
                foreach(var player in h.roster){
                    player.shotsFired=player.id*10;player.shotsHit=player.id;player.damageDealt=player.id*52;
                }
                h.wire.copyOnSend=true;
                h.wire.sent.Clear();LegacySendSnapshot(h);
                var legacyPackets=h.wire.sent.Where(f=>f.data!=null && f.data.Length>0 && f.data[0]==(byte)Msg.Snapshot).ToArray();
                h.wire.sent.Clear();h.SendSnapshot();
                var packets=h.wire.sent.Where(f=>f.data!=null && f.data.Length>0 && f.data[0]==(byte)Msg.Snapshot).ToArray();
                if(packets.Length!=clientCount || legacyPackets.Length!=clientCount)throw new Exception("snapshot fanout mismatch");
                for(int i=0;i<clientCount;i++){
                    if(packets[i].peer!=legacyPackets[i].peer || !packets[i].data.SequenceEqual(legacyPackets[i].data))
                        throw new Exception($"byte equivalence mismatch at peer index {i}");
                }

                int payload=packets[0].data.Length;
                int egressWireBytes=packets.Sum(f=>f.data.Length+2);
                var c=clients[0];c.wire.sent.Clear();
                var sample=new Intent { attack=true,triggerId=1025,grenadeCharge=.75f };
                c.Submit(sample);
                var input=c.wire.sent.Last().data;
                LegacySubmitInput(c,sample);
                if(!input.SequenceEqual(c.wire.sent.Last().data))throw new Exception("input byte equivalence mismatch");

                // Measure pure Room serialization (copyOnSend=false) before vs after.
                h.wire.copyOnSend=false;
                var beforeSer=Measure(()=>{h.wire.sent.Clear();LegacySendSnapshot(h);});
                var afterSer=Measure(()=>{h.wire.sent.Clear();h.SendSnapshot();});

                // Measure end-to-end send including synchronous per-peer frame copy (copyOnSend=true).
                h.wire.copyOnSend=true;
                var beforeCopy=Measure(()=>{h.wire.sent.Clear();LegacySendSnapshot(h);});
                var afterCopy=Measure(()=>{h.wire.sent.Clear();h.SendSnapshot();});

                double serTimeDropPct=beforeSer.us>0 ? (1.0-afterSer.us/beforeSer.us)*100.0 : 0;
                double serAllocDropPct=beforeSer.allocBytes>0 ? (1.0-afterSer.allocBytes/beforeSer.allocBytes)*100.0 : 0;
                double copyAllocDropPct=beforeCopy.allocBytes>0 ? (1.0-afterCopy.allocBytes/beforeCopy.allocBytes)*100.0 : 0;

                Console.WriteLine($"PLAYERS={clientCount+1} SNAPSHOT_BYTES={payload} HOST_EGRESS_KIBPS_{snapshotsPerSecond}HZ={egressWireBytes*snapshotsPerSecond/1024.0:F2} INPUT_BYTES={input.Length} CLIENT_INPUT_KIBPS_60HZ={(input.Length+2)*inputsPerSecond/1024.0:F2} SNAPSHOT_US={afterSer.us:F2} SNAPSHOT_ALLOC_BYTES={afterSer.allocBytes:F1}");
                Console.WriteLine($"COMPARE PLAYERS={clientCount+1} SER_US={beforeSer.us:F2}->{afterSer.us:F2} ({-serTimeDropPct:+0.0;-0.0;0.0}%) SER_ALLOC_B={beforeSer.allocBytes:F1}->{afterSer.allocBytes:F1} ({-serAllocDropPct:+0.0;-0.0;0.0}%) WIRECOPY_US={beforeCopy.us:F2}->{afterCopy.us:F2} WIRECOPY_ALLOC_B={beforeCopy.allocBytes:F1}->{afterCopy.allocBytes:F1} ({-copyAllocDropPct:+0.0;-0.0;0.0}%)");

                if(clientCount==7){
                    c.wire.copyOnSend=false;
                    var inBefore=Measure(()=>{c.wire.sent.Clear();LegacySubmitInput(c,default);});
                    var inAfter=Measure(()=>{c.wire.sent.Clear();Time.unscaledTime+=.02f;c.Submit(default);});
                    double inAllocDropPct=inBefore.allocBytes>0 ? (1.0-inAfter.allocBytes/inBefore.allocBytes)*100.0 : 0;
                    Console.WriteLine($"INPUT_COMPARE SER_US={inBefore.us:F2}->{inAfter.us:F2} SER_ALLOC_B={inBefore.allocBytes:F1}->{inAfter.allocBytes:F1} ({-inAllocDropPct:+0.0;-0.0;0.0}%)");
                }
                foreach(var item in clients)item.wire.Dispose();
                h.wire.Dispose();
            }
            foreach(int hz in new[]{25,30,60})foreach(int render in new[]{60,144,240})SnapshotSchedule(hz,render);
            Console.WriteLine("METRICS PASS");
            return 0;
        }
    }

    public static class NetworkMetricsMain
    {
        public static int Main()=>Relay.RunNetworkMetrics();
    }
}
