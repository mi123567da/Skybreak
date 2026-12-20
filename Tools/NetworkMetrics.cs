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

        public static int RunNetworkMetrics()
        {
            Console.WriteLine("ROOM METRICS source=f0d4556 isolated-fixture");
            foreach(int clientCount in new[]{1,2,4,7})
            {
                Time.unscaledTime=1;Time.deltaTime=1f/60;
                var h=MetricHost();var clients=new List<Relay>();
                for(int peer=1;peer<=clientCount;peer++)clients.Add(MetricAttach(h,peer));
                h.wire.sent.Clear();h.SendSnapshot();
                var packets=h.wire.sent.Where(f=>f.data!=null && f.data.Length>0 && f.data[0]==(byte)Msg.Snapshot).ToArray();
                if(packets.Length!=clientCount)throw new Exception("snapshot fanout mismatch");
                int payload=packets[0].data.Length;
                int egressWireBytes=packets.Sum(f=>f.data.Length+2);
                var c=clients[0];c.wire.sent.Clear();c.Submit(default);
                var input=c.wire.sent.Last().data;
                int snapshotsPerSecond=int.TryParse(Environment.GetEnvironmentVariable("SKYBREAK_SNAPSHOT_HZ"),out int configuredHz) ? configuredHz : MatchSnapshotHz;
                const int inputsPerSecond=60;
                long before=GC.GetAllocatedBytesForCurrentThread();
                var watch=System.Diagnostics.Stopwatch.StartNew();
                for(int n=0;n<1000;n++){h.wire.sent.Clear();h.SendSnapshot();}
                watch.Stop();long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                Console.WriteLine($"PLAYERS={clientCount+1} SNAPSHOT_BYTES={payload} HOST_EGRESS_KIBPS_{snapshotsPerSecond}HZ={egressWireBytes*snapshotsPerSecond/1024.0:F2} INPUT_BYTES={input.Length} CLIENT_INPUT_KIBPS_60HZ={(input.Length+2)*inputsPerSecond/1024.0:F2} SNAPSHOT_US={(watch.Elapsed.TotalMilliseconds*1000/1000):F2} SNAPSHOT_ALLOC_BYTES={(double)allocated/1000:F1}");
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
