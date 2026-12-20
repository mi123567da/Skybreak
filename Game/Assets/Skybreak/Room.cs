using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        enum Msg : byte { Hello=11, Input, Snapshot, Shot, Damage }
        LanWire wire;
        readonly System.Collections.Generic.HashSet<int> blocked=new System.Collections.Generic.HashSet<int>();
        int snapshotCount;
        // Keep the authoritative pose cadence explicit so isolated candidates can
        // compare the latency/bandwidth trade-off without changing input cadence.
        internal const int MatchSnapshotHz=25;
        const float MatchSnapshotPeriod=1f/MatchSnapshotHz;
        const double InputPeriod=1.0/60.0;
        double nextInput;
        Intent lastSample;
        static readonly UTF8Encoding SafeUtf8=new UTF8Encoding(false,true);
        static string Addresses()
        {
            // Only show active local IPv4 addresses. No discovery traffic or external lookup.
            var ips=new System.Collections.Generic.List<string>();
            try {
                foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                    if(nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                    foreach(var u in nic.GetIPProperties().UnicastAddresses){
                        var a=u.Address;
                        if(a.AddressFamily!=AddressFamily.InterNetwork||a.ToString().StartsWith("169.254."))continue;
                        if(nic.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 || nic.NetworkInterfaceType==NetworkInterfaceType.Ethernet)ips.Insert(0,a.ToString());
                        else ips.Add(a.ToString());
                    }
                }
            }catch(Exception){ }
            return ips.Count==0?"127.0.0.1":string.Join("   /   ",ips.GetRange(0,Math.Min(ips.Count,3)));
        }
        static string CleanName(string text)
        {
            var sb=new StringBuilder(16);
            foreach(var c in text??""){
                if(sb.Length>=12)break;
                if(char.IsLetterOrDigit(c)||c=='_'||c=='-')sb.Append(c);
            }
            return sb.Length==0?"PILOT":sb.ToString();
        }
        void Disconnect()
        {
            wire?.Dispose();wire=null;blocked.Clear();ResetInputClock();
        }
        bool OpenHost()
        {
            try{wire=new LanWire();wire.Host();return true;}
            catch(Exception ex) {Debug.LogWarning(ex.Message); Home("建房失败：端口 27941 可能被占用，请关闭其他实例后重试");panel=Panel.Room;return false;}
        }
        void Join()
        {
            address=address.Trim();
            if(!IPAddress.TryParse(address,out var ip)||ip.AddressFamily!=AddressFamily.InterNetwork||ip.ToString()!=address){
                notice="地址格式不对：请输入 IPv4，例如 192.168.1.20";return;
            }
            Home();Save();client=true;phase=Phase.Connect;lastNet=Time.unscaledTime;
            try{wire=new LanWire();wire.Join(address);}
            catch(Exception){Home("连接失败：确认房主已开局，并使用同一版本");panel=Panel.Join;}
        }
        static byte[] Packet(Msg m,Action<BinaryWriter> body)
        {
            using var buf=new MemoryStream(128);
            using var w=new BinaryWriter(buf,SafeUtf8,true);
            w.Write((byte)m);body(w);w.Flush();return buf.ToArray();
        }
        static void Vec(BinaryWriter w,Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
        static float Read(BinaryReader r,float max=1000)
        {
            float n=r.ReadSingle();
            if(float.IsNaN(n)||Mathf.Abs(n)>max)throw new InvalidDataException();
            return n;
        }
        static Vector3 ReadVec(BinaryReader r)=>new Vector3(Read(r),Read(r),Read(r));
        Pilot ById(int id){foreach(var p in roster)if(p.id==id)return p;return null;}
        Pilot ByPeer(int peer){foreach(var p in roster)if(p.peer==peer)return p;return null;}
        void Broadcast(byte[] data)
        {
            foreach(var p in roster)if(p.peer>=0)wire.Send(p.peer,data);
        }
        void ResetInputClock()
        {
            nextInput=0;
            lastSample=default;
        }
        static int AxisDirection(float v)=>v>.1f?1:v<-.1f?-1:0;
        void Submit(Intent c)
        {
            // Send edges with their aim immediately. Periodic state packets stay
            // on a fixed timeline even when render and send rates do not divide.
            bool edge=c.attack!=lastSample.attack || c.focus!=lastSample.focus ||
                c.gun!=lastSample.gun || c.sprint!=lastSample.sprint ||
                AxisDirection(c.axis.x)!=AxisDirection(lastSample.axis.x) ||
                AxisDirection(c.axis.y)!=AxisDirection(lastSample.axis.y) ||
                (c.jump&&!lastSample.jump) || (c.reload&&!lastSample.reload);
            lastSample=c;
            double now=Time.unscaledTimeAsDouble;
            if(now+.000001>=nextInput){
                nextInput+=InputPeriod;
                if(nextInput<=now)nextInput=now+InputPeriod;
            }else if(!edge)return;
            wire.Send(0,Packet(Msg.Input,w=>{
                w.Write(me.life);w.Write(c.axis.x);w.Write(c.axis.y);w.Write(c.yaw);w.Write(c.pitch);
                w.Write((byte)c.gun);w.Write(c.sprint);w.Write(c.focus);w.Write(c.jump);w.Write(c.attack);w.Write(c.reload);
            }));
        }
        void EmitShot(Pilot p,Vector3 end,Vector3 normal,bool flesh,bool main)
        {
            ShowShot(p,end,normal,flesh,main);
            if(hosting)Broadcast(Packet(Msg.Shot,w=>{w.Write(p.id);Vec(w,end);Vec(w,normal);w.Write(flesh);w.Write(main);}));
        }
        void EmitHit(Pilot a,Pilot b,int amount,bool head,bool died)
        {
            ShowHit(a,b,amount,head,died);
            if(hosting)Broadcast(Packet(Msg.Damage,w=>{w.Write(a.id);w.Write(b.id);w.Write(amount);w.Write(head);w.Write(died);}));
        }
        void SendSnapshot()
        {
            if(!hosting || wire==null)return;
            foreach(var recipient in roster){
                if(recipient.peer<0)continue;
                wire.Send(recipient.peer,Packet(Msg.Snapshot,w=>{
                    w.Write(recipient.id);w.Write(round);w.Write((byte)stage);w.Write(remaining);w.Write(goal);w.Write(phase==Phase.Podium);
                    w.Write(winner);w.Write((byte)roster.Count);
                    foreach(var p in roster){
                        w.Write(p.id);w.Write(p.life);w.Write(p.name);w.Write(p.bot);
                        Vec(w,p.Pos);w.Write(p.yaw);w.Write(p.pitch);w.Write(p.pace);w.Write(p.hp);
                        w.Write(p.kills);w.Write(p.deaths);w.Write(p.gun);w.Write(p.shield);w.Write(p.respawn);
                        w.Write(p.sprint);w.Write(p.focus);w.Write(p.reload);w.Write(p.cool);
                        for(int n=0;n<Weapons;n++){w.Write(p.clip[n]);w.Write(p.stock[n]);}
                    }
                }));
            }
        }
        void Remove(Pilot p)
        {
            if(p==null)return;
            foreach(var other in roster)if(other.brain.target==p){
                other.brain.target=null;other.brain.sees=false;other.brain.roam=other.brain.nextThink=0;
            }
            nav.Forget(p.id);Destroy(p.body.gameObject);roster.Remove(p);
        }
        void NetworkTick()
        {
            for(int n=0;wire!=null && n<200 && wire.Poll(out int peer,out byte[] bytes);n++){
                if(client)lastNet=Time.unscaledTime;
                if(bytes==null){
                    if(client){ Home("连接已断开：请确认房主仍在运行");return;}
                    blocked.Remove(peer);Debug.Log("[Skybreak] Leave peer="+peer);Remove(ByPeer(peer));continue;
                }
                if(blocked.Contains(peer))continue;
                if(bytes.Length==0){
                    if(client)wire.Send(0,Packet(Msg.Hello,w=>w.Write(playerName)));
                    continue;
                }
                try{
                    using var r=new BinaryReader(new MemoryStream(bytes,false),SafeUtf8);
                    var msg=(Msg)r.ReadByte();
                    if(client)ReadHost(msg,r);else ReadClient(peer,msg,r);
                } catch(Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException || e is FormatException || e is OverflowException){
                    if(client){Home("版本不一致：房主和客户端必须使用同一版本");return;}
                    blocked.Add(peer); Remove(ByPeer(peer)); wire.Drop(peer);
                }
            }
            // A departing player frees a seat for a previously displaced practice opponent.
            if(hosting && phase==Phase.Match && roster.Count<Capacity){
                int bots=0;
                foreach(var member in roster)if(member.bot)bots++;
                while(bots<botCount && roster.Count<Capacity){
                    Respawn(AddPilot(++nextId,FreeCallsign(),true,-1));
                    bots++;
                }
            }
            if(client && Time.unscaledTime-lastNet>10)Home("连接超时：检查房主 IPv4 和局域网后重试");
        }
        void ReadClient(int peer,Msg msg,BinaryReader r)
        {
            var p=ByPeer(peer);
            if(msg==Msg.Hello && p==null){
                string nickname=CleanName(r.ReadString());
                if(roster.Count>=Capacity){
                    var bot=roster.FindLast(other=>other.bot);
                    if(bot==null){blocked.Add(peer);wire.Drop(peer);return;}
                    Remove(bot);
                }
                if(roster.Exists(x=>x.name==nickname))nickname=nickname.Substring(0,Math.Min(nickname.Length,8))+"-"+(nextId+1);
                p=AddPilot(++nextId,nickname,false,peer);
                Respawn(p);SendSnapshot(); Debug.Log("[Skybreak] Join peer="+peer+" slot="+p.id);return;
            }
            if(p==null || msg!=Msg.Input)throw new InvalidDataException();
            if(r.ReadInt32()!=p.life)return;
            var c=new Intent{axis=Vector2.ClampMagnitude(new Vector2(Read(r,1.01f),Read(r,1.01f)),1),
                yaw=Read(r,10000),pitch=Read(r,85.01f),gun=r.ReadByte(),sprint=r.ReadBoolean(),focus=r.ReadBoolean(),
                jump=r.ReadBoolean(),attack=r.ReadBoolean(),reload=r.ReadBoolean()};
            if(c.gun>=Weapons)throw new InvalidDataException();
            c.jump|=p.command.jump;c.reload|=p.command.reload;
            if(c.attack && !p.command.attack){p.press=c;p.tap=true;}
            p.command=c;p.lastPacket=Time.unscaledTime;
        }
        void ReadHost(Msg msg,BinaryReader r)
        {
            if(msg==Msg.Snapshot){ReceiveSnapshot(r);return;}
            if(!playing)throw new InvalidDataException();
            var a=ById(r.ReadInt32()); if(a==null)return;
            if(msg==Msg.Shot)ShowShot(a,ReadVec(r),ReadVec(r),r.ReadBoolean(),r.ReadBoolean());
            else if(msg==Msg.Damage){
                var b=ById(r.ReadInt32());if(b!=null)ShowHit(a,b,r.ReadInt32(),r.ReadBoolean(),r.ReadBoolean());
            }else throw new InvalidDataException();
        }
        void ReceiveSnapshot(BinaryReader r)
        {
            int mine=r.ReadInt32(), epoch=r.ReadInt32();
            bool first=phase==Phase.Connect, newRound=round!=epoch||first;
            // Only a fresh connection may acquire a different local slot.
            if(!first && (me==null || mine!=me.id))throw new InvalidDataException();
            int field=r.ReadByte();
            if(field>=StageCount || !first && stage!=field)throw new InvalidDataException();
            if(first){SelectStage(field);Debug.Log("[Skybreak] Joined stage="+stage);}
            round=epoch;remaining=Read(r);goal=r.ReadInt32();
            bool ended=r.ReadBoolean();winner=ended?CleanName(r.ReadString()):r.ReadString();int count=r.ReadByte();
            if(count>Capacity || count<1 || goal<1 || goal>100)throw new InvalidDataException();
            if(newRound)effects.ClearAll();
            foreach(var p in roster)p.received=false;
            for(int i=0;i<count;i++){
                int id=r.ReadInt32(), life=r.ReadInt32();
                var name=CleanName(r.ReadString());bool bot=r.ReadBoolean();
                var p=ById(id)??AddPilot(id,name,bot,id==mine?-1:0);
                if(p.received)throw new InvalidDataException();
                if(id==mine)me=p;
                p.received=true;
                bool born=life!=p.life||newRound;
                p.life=life;Vector3 at=ReadVec(r);
                p.targetYaw=Read(r,10000);p.targetPitch=Read(r,90);p.pace=Read(r,2);
                p.hp=r.ReadInt32();p.kills=r.ReadInt32();p.deaths=r.ReadInt32();
                var oldGun=p.gun;float oldReload=p.reload;
                p.gun=r.ReadInt32();if(p.gun<0||p.gun>=Weapons)throw new InvalidDataException();
                p.shield=Read(r);p.respawn=Read(r);p.sprint=r.ReadBoolean();p.focus=r.ReadBoolean();
                p.reload=Read(r);p.cool=Read(r);
                for(int n=0;n<Weapons;n++){
                    p.clip[n]=r.ReadInt32();p.stock[n]=r.ReadInt32();
                    if(p.clip[n]<0||p.clip[n]>Mag[n]||p.stock[n]<0||p.stock[n]>5*Mag[n])throw new InvalidDataException();
                }
                if(born){
                    p.held=p.tap=false;p.correction=Vector3.zero;
                    p.grounded=false;p.Place(at);p.yaw=p.targetYaw;p.pitch=p.targetPitch;p.fall=0;p.move=Vector3.zero;
                    if(id==mine)FreshLife(p);else p.motor.enabled=false;
                    effects.Spawn(at);
                }else if(id==mine){
                    if(!p.Alive)p.motor.enabled=false;
                    if(oldReload<=0 && p.reload>0)sound.Cue("reload");
                    if(oldGun!=p.gun)sound.Cue("switch");
                    Vector3 error=at-p.Pos;
                    if(error.sqrMagnitude>4)p.Place(at);
                    else {
                        // At most one snapshot of lead, limited to the host's actual
                        // advance along our horizontal velocity. A stopped host wins.
                        float speed2=p.move.sqrMagnitude;
                        if(speed2>.01f){
                            float lead=-Vector3.Dot(error,p.move)/speed2;
                            float advance=Vector3.Dot(at-p.targetPos,p.move)/speed2;
                            error+=p.move*Mathf.Clamp(Mathf.Min(lead,advance),0,MatchSnapshotPeriod);
                        }
                        p.targetPos=at;
                        p.correction=error.sqrMagnitude>.0016f ? error*.66f : Vector3.zero;
                    }
                }else p.targetPos=at;
            }
            if(me==null||!me.received)throw new InvalidDataException();
            for(int i=roster.Count-1;i>=0;i--)if(!roster[i].received)Remove(roster[i]);
            if(first){sound.Menu(false);Debug.Log("[Skybreak] Connected slot="+mine+" roster="+count);}
            if(newRound){feed.Clear();readyNotice=4;CursorMode(!pause);}
            if(ended&&phase!=Phase.Podium){
                CursorMode(false);pause=false;panel=Panel.Main;
                // A late joiner did not play this round. Match the host's tie-break rules.
                if(!first){
                    var ordered=Ranks();
                    if(!TiedForFirst(ordered))sound.Cue(ordered[0]==me?"victory":"down");
                }
            }
            phase=ended?Phase.Podium:Phase.Match;
            snapshotCount++;
        }
    }
}
