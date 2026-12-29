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
        enum Msg : byte { Hello=11, Input, Snapshot, Shot, Damage, Explode, GrenadeThrow, Loadout }
        LanWire wire;
        readonly System.Collections.Generic.HashSet<int> blocked=new System.Collections.Generic.HashSet<int>();
        int snapshotCount;
        // Keep the authoritative pose cadence explicit so isolated candidates can
        // compare the latency/bandwidth trade-off without changing input cadence.
        internal const int MatchSnapshotHz=30;
        const float MatchSnapshotPeriod=1f/MatchSnapshotHz;
        // Decouple steady-state lead headroom from snapshot cadence so higher snapshot
        // rates do not shrink RTT tolerance and pull sprinting clients backwards.
        const float MaxPredictionLead=MatchSnapshotPeriod>.04f ? MatchSnapshotPeriod : .04f;
        const double InputPeriod=1.0/60.0;
        double nextInput;
        float lastSnapshotRemaining=-1;
        Intent lastSample;
        static readonly UTF8Encoding SafeUtf8=new UTF8Encoding(false,true);
        sealed class PacketBuffer
        {
            byte[] data;
            byte[] payload;
            int length;
            public PacketBuffer(int capacity) => data=new byte[capacity];
            void Grow(int extra)
            {
                int need=length+extra;
                if(need<=data.Length)return;
                int size=data.Length;
                while(size<need)size*=2;
                Array.Resize(ref data,size);
            }
            public void Begin(Msg m){ length=0; Write((byte)m); }
            public void Write(byte v){ Grow(1); data[length++]=v; }
            public void Write(bool v)=>Write(v?(byte)1:(byte)0);
            public static void PutInt(byte[] bytes, int offset, int value)
            {
                bytes[offset]=(byte)value;bytes[offset+1]=(byte)(value>>8);
                bytes[offset+2]=(byte)(value>>16);bytes[offset+3]=(byte)(value>>24);
            }
            public void Write(int v)
            {
                Grow(4);
                PutInt(data,length,v);
                length+=4;
            }
            public void Write(float v)=>Write(BitConverter.SingleToInt32Bits(v));
            public void Write(Vector3 v){ Write(v.x); Write(v.y); Write(v.z); }
            public void Write(string v)
            {
                if(v==null)throw new ArgumentNullException(nameof(v));
                int count=SafeUtf8.GetByteCount(v);
                Grow(5+count);
                uint n=(uint)count;
                do{
                    byte b=(byte)(n&0x7f);
                    n>>=7;
                    if(n!=0)b|=0x80;
                    data[length++]=b;
                }while(n!=0);
                if(count>0)length+=SafeUtf8.GetBytes(v,0,v.Length,data,length);
            }
            public byte[] Finish(int suffixBytes=0)
            {
                int size=length+suffixBytes;
                if(payload==null || payload.Length!=size)payload=new byte[size];
                if(length>0)Buffer.BlockCopy(data,0,payload,0,length);
                return payload;
            }
        }
        sealed class PacketReader
        {
            byte[] data;
            int pos,len;
            public void Reset(byte[] bytes){ data=bytes; pos=0; len=bytes?.Length ?? 0; }
            public bool AtEnd => pos==len;
            public byte ReadByte()
            {
                if(pos>=len)throw new EndOfStreamException();
                return data[pos++];
            }
            public int ReadInt32()
            {
                if(pos+4>len)throw new EndOfStreamException();
                int v=data[pos]|(data[pos+1]<<8)|(data[pos+2]<<16)|(data[pos+3]<<24);
                pos+=4;
                return v;
            }
            public float ReadSingle()=>BitConverter.Int32BitsToSingle(ReadInt32());
            public string ReadString()
            {
                int count=0, shift=0;
                while(true){
                    if(shift==35)throw new FormatException();
                    byte b=ReadByte();
                    count|=(b&0x7f)<<shift;
                    shift+=7;
                    if((b&0x80)==0)break;
                }
                if(count<0||count>len-pos)throw new EndOfStreamException();
                if(count==0)return "";
                string text=SafeUtf8.GetString(data,pos,count);
                pos+=count;
                return text;
            }
        }
        readonly PacketBuffer snapshotBuffer=new PacketBuffer(1024);
        readonly PacketBuffer inputBuffer=new PacketBuffer(64);
        readonly PacketBuffer eventBuffer=new PacketBuffer(64);
        readonly PacketReader packetReader=new PacketReader();
        const int MaxWireId=1000000;
        const int MaxWireScore=1000000;
        const float MaxWireCoordinate=1000;
        static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        static bool Finite(Vector3 value)=>Finite(value.x)&&Finite(value.y)&&Finite(value.z);
        static float SafePreference(float value,float fallback,float min,float max)=>
            Finite(value)?Mathf.Clamp(value,min,max):fallback;
        static int ReadInt(PacketReader r,int min,int max)
        {
            int value=r.ReadInt32();
            if(value<min||value>max)throw new InvalidDataException();
            return value;
        }
        static bool ReadFlag(PacketReader r)
        {
            byte value=r.ReadByte();
            if(value>1)throw new InvalidDataException();
            return value!=0;
        }
        static float ReadRange(PacketReader r,float min,float max)
        {
            float value=Read(r,max);
            if(value<min)throw new InvalidDataException();
            return value;
        }
        static bool ValidAddress(string text,out IPAddress address)
        {
            text=text?.Trim();address=null;
            if(!IPAddress.TryParse(text,out address)||address.AddressFamily!=AddressFamily.InterNetwork||
                address.ToString()!=text||address.Equals(IPAddress.Any)||address.Equals(IPAddress.Broadcast))
            {
                address=null;return false;
            }
            return true;
        }
        static bool TryParseEndpoint(string text,out string ip,out int port)
        {
            ip=null;port=LanWire.Port;
            text=(text??"").Trim();
            if(text.Length==0)return false;
            int colon=text.IndexOf(':');
            string host=colon>=0?text.Substring(0,colon):text;
            if(!ValidAddress(host,out var addr))return false;
            if(colon>=0){
                if(text.IndexOf(':',colon+1)>=0)return false;
                string portText=text.Substring(colon+1);
                if(portText.Length==0||!int.TryParse(portText,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out port)||port<1||port>65535||port.ToString(System.Globalization.CultureInfo.InvariantCulture)!=portText)
                    return false;
            }
            ip=addr.ToString();
            return true;
        }
        static string SafeAddress(string text)=>EasyTierBridge.TryNormalizeRoomCode(text,out var code)?code:(TryParseEndpoint(text,out var ip,out var port)?(port==LanWire.Port?ip:$"{ip}:{port}"):"127.0.0.1");
        string easyTierRoomCode,easyTierPendingCode;
        int easyTierPendingPort;
        float easyTierDeadline,easyTierNextDial;
        static string CleanWinner(string text)=>text=="平局"||text=="蓝队获胜"||text=="橙队获胜"?text:CleanName(text);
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
            wire?.Dispose();wire=null;blocked.Clear();lastSnapshotRemaining=-1;ResetInputClock();
            EasyTierBridge.Stop();easyTierPendingPort=0;easyTierPendingCode=null;
        }
        bool OpenHost()
        {
            try{wire=new LanWire();wire.Host(loopbackOnly:testing);return true;}
            catch(Exception ex) {Debug.LogWarning(ex.Message); Home("建房失败：端口 27941 可能被占用，请关闭其他实例后重试");panel=Panel.Room;return false;}
        }
        void BeginEasyTierHost()
        {
            if(string.IsNullOrEmpty(easyTierRoomCode))easyTierRoomCode=EasyTierBridge.GenerateRoomCode();
            Begin(true);
            if(!hosting)return;
            if(!EasyTierBridge.StartHost(easyTierRoomCode,out string err)){
                notice="跨网通道未启动："+err+"（仍可用局域网 IPv4 直连）";
            }else{
                notice="跨网房间已就绪，房间码："+easyTierRoomCode;
            }
        }
        void Join()
        {
            address=(address??"").Trim();
            if(EasyTierBridge.TryNormalizeRoomCode(address,out var code)){
                address=code;
                Home();Save();
                if(!EasyTierBridge.StartClient(code,out int localPort,out string err)){
                    Home("内置 EasyTier 启动失败："+err);panel=Panel.Join;return;
                }
                client=true;phase=Phase.Connect;lastNet=Time.unscaledTime;
                easyTierPendingPort=localPort;easyTierPendingCode=code;
                easyTierDeadline=Time.unscaledTime+15f;easyTierNextDial=Time.unscaledTime+1.8f;
                notice="正在通过内置 EasyTier 连接房间码 "+code+"...";
                return;
            }
            if(!TryParseEndpoint(address,out var ip,out var port)){
                notice="地址格式不对：请输入 IPv4、IPv4:端口 或 6 位跨网房间码";return;
            }
            address=port==LanWire.Port?ip:$"{ip}:{port}";
            Home();Save();client=true;phase=Phase.Connect;lastNet=Time.unscaledTime;
            try{wire=new LanWire();wire.Join(ip,port);}
            catch(Exception){Home("连接失败：确认房主已开局，并使用同一版本");panel=Panel.Join;}
        }
        static byte[] Packet(Msg m,Action<BinaryWriter> body)
        {
            using var buf=new MemoryStream(128);
            using var w=new BinaryWriter(buf,SafeUtf8,true);
            w.Write((byte)m);body(w);w.Flush();return buf.ToArray();
        }
        static void Vec(BinaryWriter w,Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
        static float Read(PacketReader r,float max=1000)
        {
            float n=r.ReadSingle();
            if(!Finite(n)||Mathf.Abs(n)>max)throw new InvalidDataException();
            return n;
        }
        static Vector3 ReadVec(PacketReader r)=>new Vector3(Read(r,MaxWireCoordinate),Read(r,MaxWireCoordinate),Read(r,MaxWireCoordinate));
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
                c.gun!=lastSample.gun || c.sprint!=lastSample.sprint || c.crouch!=lastSample.crouch ||
                AxisDirection(c.axis.x)!=AxisDirection(lastSample.axis.x) ||
                AxisDirection(c.axis.y)!=AxisDirection(lastSample.axis.y) ||
                (c.jump&&!lastSample.jump) || (c.reload&&!lastSample.reload);
            lastSample=c;
            double now=Time.unscaledTimeAsDouble;
            if(now+.000001>=nextInput){
                nextInput+=InputPeriod;
                if(nextInput<=now)nextInput=now+InputPeriod;
            }else if(!edge)return;
            inputBuffer.Begin(Msg.Input);
            inputBuffer.Write(me.life);inputBuffer.Write(c.axis.x);inputBuffer.Write(c.axis.y);inputBuffer.Write(c.yaw);inputBuffer.Write(c.pitch);
            inputBuffer.Write((byte)c.gun);inputBuffer.Write(c.sprint);inputBuffer.Write(c.focus);inputBuffer.Write(c.jump);inputBuffer.Write(c.attack);inputBuffer.Write(c.reload);inputBuffer.Write(c.crouch);
            inputBuffer.Write((byte)Mathf.RoundToInt(Mathf.Clamp01(c.grenadeCharge)*255f));
            inputBuffer.Write(c.triggerId);
            wire.Send(0,inputBuffer.Finish());
        }
        void EmitShot(Pilot p,Vector3 end,Vector3 normal,bool flesh,bool main,int triggerId=0)
        {
            ShowShot(p,end,normal,flesh,main,p.gun,triggerId);
            if(hosting && main)RecordShot(p,end,flesh);
            if(hosting){
                eventBuffer.Begin(Msg.Shot);
                eventBuffer.Write(p.id);eventBuffer.Write(end);eventBuffer.Write(normal);eventBuffer.Write(flesh);eventBuffer.Write(main);
                eventBuffer.Write(p.life);eventBuffer.Write((byte)p.gun);eventBuffer.Write(triggerId);
                Broadcast(eventBuffer.Finish());
            }
        }
        void EmitHit(Pilot a,Pilot b,int amount,int weapon,HitZone zone,bool died)
        {
            ShowHit(a,b,amount,weapon,zone,died);
            if(hosting){
                eventBuffer.Begin(Msg.Damage);
                eventBuffer.Write(a.id);eventBuffer.Write(b.id);eventBuffer.Write(amount);
                eventBuffer.Write((byte)weapon);eventBuffer.Write((byte)zone);eventBuffer.Write(died);
                Broadcast(eventBuffer.Finish());
            }
        }
        void EmitExplosion(Vector3 pos)
        {
            effects.Explode(pos);
            sound.Explode(pos);
            if(me!=null)feel.AddExplosionShake(Vector3.Distance(me.Eye,pos));
            if(hosting){
                eventBuffer.Begin(Msg.Explode);
                eventBuffer.Write(pos);
                Broadcast(eventBuffer.Finish());
            }
        }
        void EmitGrenadeThrow(Vector3 pos,Vector3 vel,float fuse)
        {
            if(!hosting || wire==null)return;
            eventBuffer.Begin(Msg.GrenadeThrow);
            eventBuffer.Write(pos);eventBuffer.Write(vel);eventBuffer.Write(fuse);
            Broadcast(eventBuffer.Finish());
        }
        void SendLoadout(int primaryGun)
        {
            if(!client || wire==null)return;
            eventBuffer.Begin(Msg.Loadout);
            eventBuffer.Write((byte)Mathf.Clamp(primaryGun,0,PrimaryCount-1));
            wire.Send(0,eventBuffer.Finish());
        }
        const int PersonalStatsBytes=5*sizeof(int);
        static void PatchRecipient(byte[] packet,Pilot p)
        {
            PacketBuffer.PutInt(packet,1,p.id);
            int offset=packet.Length-PersonalStatsBytes;
            PacketBuffer.PutInt(packet,offset,p.shotsFired);
            PacketBuffer.PutInt(packet,offset+4,p.shotsHit);
            PacketBuffer.PutInt(packet,offset+8,p.headKills);
            PacketBuffer.PutInt(packet,offset+12,p.bestStreak);
            PacketBuffer.PutInt(packet,offset+16,p.damageDealt);
        }
        void WriteSnapshotBody(PacketBuffer w)
        {
            byte modeWire=(byte)((matchMode&1)|((matchFfaRule&3)<<1));
            w.Write(0);w.Write(round);w.Write((byte)stage);w.Write(modeWire);
            w.Write(teamScore[0]);w.Write(teamScore[1]);
            w.Write(remaining);w.Write(goal);w.Write(phase==Phase.Podium);
            w.Write(winner);w.Write((byte)roster.Count);
            foreach(var p in roster){
                w.Write(p.id);w.Write(p.life);w.Write(p.name);w.Write(p.bot);w.Write((byte)p.faction);
                w.Write(p.Pos);w.Write(p.yaw);w.Write(p.pitch);w.Write(p.pace);w.Write(p.hp);
                w.Write(p.kills);w.Write(p.deaths);w.Write(p.assists);w.Write(p.streak);w.Write(p.gun);w.Write((byte)p.primaryGun);w.Write(p.shield);w.Write(p.respawn);
                w.Write(p.sprint);w.Write(p.focus);w.Write(p.crouch);w.Write(p.reload);w.Write(p.cool);
                for(int n=0;n<Weapons;n++){w.Write(p.clip[n]);w.Write(p.stock[n]);}
            }
        }
        void SendSnapshot()
        {
            if(!hosting || wire==null)return;
            RecordSnapshot();
            // Serialize the roster once. Patch the slot and only that recipient's
            // 20-byte combat summary before each synchronous LanWire.Send copy.
            byte[] snapshot=null;
            foreach(var recipient in roster){
                if(recipient.peer<0)continue;
                if(snapshot==null){
                    snapshotBuffer.Begin(Msg.Snapshot);
                    WriteSnapshotBody(snapshotBuffer);
                    snapshot=snapshotBuffer.Finish(PersonalStatsBytes);
                }
                PatchRecipient(snapshot,recipient);
                wire.Send(recipient.peer,snapshot);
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
            if(client && phase==Phase.Connect && easyTierPendingPort>0){
                if(wire==null && Time.unscaledTime>=easyTierNextDial){
                    try{wire=new LanWire();wire.Join("127.0.0.1",easyTierPendingPort);lastNet=Time.unscaledTime;easyTierNextDial=Time.unscaledTime+2.0f;}
                    catch(Exception){wire?.Dispose();wire=null;easyTierNextDial=Time.unscaledTime+1.5f;}
                }
            }
            for(int n=0;wire!=null && n<200 && wire.Poll(out int peer,out byte[] bytes);n++){
                if(client)lastNet=Time.unscaledTime;
                if(bytes==null){
                    if(client && phase==Phase.Connect && easyTierPendingPort>0 && Time.unscaledTime<easyTierDeadline){
                        wire?.Dispose();wire=null;easyTierNextDial=Time.unscaledTime+1.5f;return;
                    }
                    if(client){ Home("连接已断开：请确认房主仍在运行");return;}
                    blocked.Remove(peer);var departing=ByPeer(peer);RecordLeave(departing,peer);
                    Debug.Log("[Skybreak] Leave peer="+peer);Remove(departing);continue;
                }
                if(blocked.Contains(peer))continue;
                if(bytes.Length==0){
                    if(client)wire.Send(0,Packet(Msg.Hello,w=>{w.Write(playerName);w.Write((byte)Mathf.Clamp(teamChoice,0,2));w.Write((byte)Mathf.Clamp(preferredPrimary,0,PrimaryCount-1));}));
                    continue;
                }
                try{
                    packetReader.Reset(bytes);
                    var msg=(Msg)packetReader.ReadByte();
                    if(client)ReadHost(msg,packetReader);else ReadClient(peer,msg,packetReader);
                    if(!packetReader.AtEnd)throw new InvalidDataException();
                } catch(Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException || e is FormatException || e is OverflowException || e is DecoderFallbackException){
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
            if(client && phase==Phase.Connect && easyTierPendingPort>0){
                if(Time.unscaledTime>easyTierDeadline)Home("跨网房间码连接超时：请确认房主已点击「跨网房间码开启」且房间码一致");
            }else if(client && Time.unscaledTime-lastNet>10)Home("连接超时：检查房主 IPv4 和局域网后重试");
        }
        void ReadClient(int peer,Msg msg,PacketReader r)
        {
            var p=ByPeer(peer);
            if(msg==Msg.Hello && p==null){
                string nickname=CleanName(r.ReadString());
                int pref=r.ReadByte();
                int primaryPref=r.ReadByte();
                if(pref>2 || primaryPref>=PrimaryCount || !r.AtEnd)throw new InvalidDataException();
                if(roster.Count>=Capacity){
                    var bot=roster.FindLast(other=>other.bot);
                    if(bot==null){blocked.Add(peer);wire.Drop(peer);return;}
                    Remove(bot);
                }
                if(roster.Exists(x=>x.name==nickname)){
                    string baseName=nickname;int suffix=1;
                    while(roster.Exists(x=>x.name==nickname)){
                        string tail="-"+suffix++;
                        nickname=baseName.Substring(0,Math.Min(baseName.Length,12-tail.Length))+tail;
                    }
                }
                p=AddPilot(++nextId,nickname,false,peer,PickFaction(pref));
                p.primaryGun=p.queuedPrimary=primaryPref;
                RecordJoin(p);
                Respawn(p);SendSnapshot(); Debug.Log("[Skybreak] Join peer="+peer+" slot="+p.id+" faction="+p.faction);return;
            }
            if(p!=null && msg==Msg.Loadout){
                int nextPrimary=r.ReadByte();
                if(nextPrimary>=PrimaryCount)throw new InvalidDataException();
                p.queuedPrimary=nextPrimary;
                return;
            }
            if(p==null || msg!=Msg.Input)throw new InvalidDataException();
            int life=ReadInt(r,1,MaxWireId);
            var c=new Intent{axis=Vector2.ClampMagnitude(new Vector2(Read(r,1.01f),Read(r,1.01f)),1),
                yaw=Read(r,10000),pitch=Read(r,90),gun=r.ReadByte(),sprint=ReadFlag(r),focus=ReadFlag(r),
                jump=ReadFlag(r),attack=ReadFlag(r),reload=ReadFlag(r),crouch=ReadFlag(r),grenadeCharge=r.ReadByte()/255f,
                triggerId=ReadInt(r,0,MaxWireId)};
            if(c.gun>=Weapons || !r.AtEnd)throw new InvalidDataException();
            if(life!=p.life)return;
            c.jump|=p.command.jump;c.reload|=p.command.reload;
            if((c.attack && !p.command.attack) || ((IsMelee(c.gun) || IsGrenade(c.gun)) && c.focus && !p.command.focus)){p.press=c;p.tap=true;}
            float nowNet=Time.unscaledTime;
            if(p.lastPacket>0f){
                float gap=nowNet-p.lastPacket;
                if(gap>0.004f && gap<0.40f)p.rttEstimate=Mathf.Lerp(p.rttEstimate>0f?p.rttEstimate:gap,gap,0.2f);
            }
            p.command=c;p.lastPacket=nowNet;
        }
        void ReadHost(Msg msg,PacketReader r)
        {
            if(msg==Msg.Snapshot){ReceiveSnapshot(r);return;}
            if(!playing)throw new InvalidDataException();
            if(msg==Msg.Shot){
                var a=ById(ReadInt(r,1,MaxWireId));var end=ReadVec(r);var normal=ReadVec(r);bool flesh=ReadFlag(r),main=ReadFlag(r);
                int life=ReadInt(r,1,MaxWireId),weapon=r.ReadByte(),triggerId=ReadInt(r,0,MaxWireId);
                if(weapon>=Weapons || IsMelee(weapon) || IsGrenade(weapon) || !r.AtEnd)throw new InvalidDataException();
                if(a!=null && a.life==life)ShowShot(a,end,normal,flesh,main,weapon,triggerId);
            }
            else if(msg==Msg.Damage){
                var a=ById(ReadInt(r,1,MaxWireId));var b=ById(ReadInt(r,1,MaxWireId));
                int amount=ReadInt(r,0,1000);
                int weapon=r.ReadByte(); if(weapon>=Weapons)throw new InvalidDataException();
                byte rawZone=r.ReadByte(); if(rawZone>(byte)HitZone.Backstab)throw new InvalidDataException();
                bool died=ReadFlag(r);
                if(a!=null&&b!=null)ShowHit(a,b,amount,weapon,(HitZone)rawZone,died);
            }
            else if(msg==Msg.Explode){
                var pos=ReadVec(r);
                effects.Explode(pos);
                sound.Explode(pos);
                if(me!=null)feel.AddExplosionShake(Vector3.Distance(me.Eye,pos));
            }
            else if(msg==Msg.GrenadeThrow){
                var pos=ReadVec(r);var vel=ReadVec(r);float fuse=ReadRange(r,0.05f,GrenadeFuse+0.5f);
                ReconcileOrSpawnGrenade(pos,vel,fuse);
            }else throw new InvalidDataException();
        }
        sealed class SnapshotPilot
        {
            public int id,life,hp,kills,deaths,assists,streak,gun,primaryGun,faction;
            public string name;
            public bool bot,sprint,focus,crouch;
            public Vector3 position;
            public float yaw,pitch,pace,shield,respawn,reload,cool;
            public readonly int[] clip=new int[Weapons], stock=new int[Weapons];
        }
        static SnapshotPilot[] CreateSnapshotPool()
        {
            var pool=new SnapshotPilot[Capacity];
            for(int i=0;i<Capacity;i++)pool[i]=new SnapshotPilot();
            return pool;
        }
        readonly SnapshotPilot[] incomingPool=CreateSnapshotPool();
        void ReceiveSnapshot(PacketReader r)
        {
            // Parse the complete message into pre-allocated records first (zero managed heap
            // allocation per snapshot). A malformed snapshot must not leave half a room applied.
            int mine=ReadInt(r,1,MaxWireId), epoch=ReadInt(r,1,MaxWireId);
            bool first=phase==Phase.Connect, newRound=round!=epoch||first;
            // Only a fresh connection may acquire a different local slot.
            if(!first && (me==null || mine!=me.id))throw new InvalidDataException();
            int field=r.ReadByte();
            if(field>=StageCount || !first && stage!=field)throw new InvalidDataException();
            int modeWire=r.ReadByte();
            if(modeWire>7)throw new InvalidDataException();
            int nextMode=modeWire&1;
            int nextFfaRule=nextMode==0?((modeWire>>1)&3):0;
            int nextBlue=ReadInt(r,0,MaxWireScore), nextOrange=ReadInt(r,0,MaxWireScore);
            float nextRemaining=ReadRange(r,0,RoundLength);
            int nextGoal=ReadInt(r,1,100);
            bool ended=ReadFlag(r);
            string rawWinner=r.ReadString();
            if(!ended && rawWinner.Length!=0)throw new InvalidDataException();
            string nextWinner=ended?CleanWinner(rawWinner):"";
            int count=r.ReadByte();
            if(count<1||count>Capacity)throw new InvalidDataException();
            SnapshotPilot mineRecord=null;
            for(int i=0;i<count;i++){
                int idVal=ReadInt(r,1,MaxWireId), lifeVal=ReadInt(r,1,MaxWireId);
                string nameVal=CleanName(r.ReadString());
                bool botVal=ReadFlag(r);
                int facVal=r.ReadByte(); if(facVal>1)throw new InvalidDataException();
                var item=incomingPool[i];
                item.id=idVal;item.life=lifeVal;item.name=nameVal;item.bot=botVal;item.faction=facVal;
                item.position=ReadVec(r);
                item.yaw=Read(r,10000);item.pitch=ReadRange(r,-90,90);item.pace=ReadRange(r,0,2);
                item.hp=ReadInt(r,0,100);item.kills=ReadInt(r,0,MaxWireScore);item.deaths=ReadInt(r,0,MaxWireScore);item.assists=ReadInt(r,0,MaxWireScore);item.streak=ReadInt(r,0,MaxWireScore);
                item.gun=ReadInt(r,0,Weapons-1);item.primaryGun=r.ReadByte();item.shield=ReadRange(r,0,2.1f);item.respawn=ReadRange(r,0,2.5f);
                item.sprint=ReadFlag(r);item.focus=ReadFlag(r);item.crouch=ReadFlag(r);
                if(item.primaryGun>=PrimaryCount)throw new InvalidDataException();
                item.reload=ReadRange(r,0,ReloadTime[item.gun]);
                item.cool=ReadRange(r,0,1.45f);
                if(item.id==mine&&item.bot)throw new InvalidDataException();
                for(int j=0;j<i;j++)if(incomingPool[j].id==item.id||incomingPool[j].name==item.name)throw new InvalidDataException();
                for(int n=0;n<Weapons;n++){
                    item.clip[n]=ReadInt(r,0,Mag[n]);item.stock[n]=ReadInt(r,0,5*Mag[n]);
                }
                if(item.id==mine)mineRecord=item;
            }
            if(mineRecord==null)throw new InvalidDataException();
            int fired=ReadInt(r,0,MaxWireScore),hitsLanded=ReadInt(r,0,fired);
            int heads=ReadInt(r,0,mineRecord.kills),best=ReadInt(r,0,mineRecord.kills);
            int dealt=ReadInt(r,0,MaxWireScore);
            if(!r.AtEnd)throw new InvalidDataException();

            if(first){easyTierPendingPort=0;easyTierPendingCode=null;notice="";SelectStage(field);Debug.Log("[Skybreak] Joined stage="+stage);}
            float snapshotSpan=!newRound && lastSnapshotRemaining>=0 ? lastSnapshotRemaining-nextRemaining : 0;
            float snapshotDt=snapshotSpan>.0005f ? snapshotSpan : MatchSnapshotPeriod;
            round=epoch;matchMode=nextMode;matchFfaRule=nextFfaRule;teamScore[0]=nextBlue;teamScore[1]=nextOrange;
            remaining=nextRemaining;goal=nextGoal;winner=nextWinner;
            if(newRound){effects.ClearAll();if(matchMode==1 && !testing)teamIntro=TeamIntroSeconds;}
            for(int i=0;i<roster.Count;i++)roster[i].received=false;
            for(int i=0;i<count;i++){
                var item=incomingPool[i];
                var p=ById(item.id);
                if(p==null)p=AddPilot(item.id,item.name,item.bot,item.id==mine?-1:0,item.faction);
                if(p.received)throw new InvalidDataException();
                if(item.id==mine)me=p;
                p.received=true;
                bool born=item.life!=p.life||newRound;
                int oldGun=p.gun, oldFac=p.faction;float oldReload=p.reload;
                p.name=item.name;p.bot=item.bot;p.faction=item.faction;p.life=item.life;p.hp=item.hp;p.kills=item.kills;p.deaths=item.deaths;p.assists=item.assists;p.streak=item.streak;
                if(newRound)p.ClearAssists();
                bool keepPredictedGun=item.id==mine && !born && p.Alive && item.gun!=selected && Time.unscaledTime<predictedGunUntil;
                if(item.id==mine && item.gun==selected)predictedGunUntil=0f;
                if(!keepPredictedGun)p.gun=item.gun;
                p.primaryGun=item.primaryGun;p.targetYaw=item.yaw;p.targetPitch=item.pitch;p.pace=item.pace;
                p.shield=item.shield;p.respawn=item.respawn;p.sprint=item.sprint;
                p.focus=(item.id==mine && !born && p.Alive)?(!IsMelee(p.gun) && !IsGrenade(p.gun) && lastSample.focus):item.focus;
                p.crouch=item.crouch;
                if(!keepPredictedGun)p.reload=item.reload;
                p.cool=item.cool;
                if((oldFac!=p.faction || newRound) && p.rig!=null)p.rig.SetFaction(VisualFaction(p),visionMode);
                for(int n=0;n<Weapons;n++){p.clip[n]=item.clip[n];p.stock[n]=item.stock[n];}
                if(born){
                    p.held=p.heldAlt=p.tap=false;p.correction=Vector3.zero;
                    p.mapRevealUntil=0f;p.crouchBlend=p.crouch?1f:0f;
                    p.grounded=false;p.Place(item.position);p.yaw=p.targetYaw;p.pitch=p.targetPitch;p.fall=0;p.move=Vector3.zero;
                    if(item.id==mine){predictedGunUntil=0f;FreshLife(p);}else p.motor.enabled=false;
                    effects.Spawn(item.position);
                }else if(item.id==mine){
                    if(!p.Alive)p.motor.enabled=false;
                    if(oldReload<=0 && p.reload>0)sound.Cue("reload");
                    else if(p.Alive && oldGun==p.gun && oldReload>0 && p.reload<=0)sound.Cue("reload_done");
                    if(oldGun!=p.gun)sound.Cue(IsMelee(p.gun)?"butterfly":"switch");
                    Vector3 error=item.position-p.Pos;
                    if(error.sqrMagnitude>4)p.Place(item.position);
                    else {
                        // Allow up to MaxPredictionLead along horizontal velocity,
                        // scaled by the host's actual advance over this snapshot
                        // interval. A stopped host yields progress == 0 and wins.
                        float speed2=p.move.sqrMagnitude;
                        if(speed2>.01f){
                            float lead=-Vector3.Dot(error,p.move)/speed2;
                            float advance=Vector3.Dot(item.position-p.targetPos,p.move)/speed2;
                            float progress=Mathf.Clamp01(advance/snapshotDt);
                            error+=p.move*Mathf.Clamp(lead,0,MaxPredictionLead*progress);
                        }
                        p.targetPos=item.position;
                        p.correction=error.sqrMagnitude>.0016f ? error*.66f : Vector3.zero;
                    }
                }else p.targetPos=item.position;
            }
            if(me==null||!me.received)throw new InvalidDataException();
            me.shotsFired=fired;me.shotsHit=hitsLanded;me.headKills=heads;me.bestStreak=best;me.damageDealt=dealt;
            for(int i=roster.Count-1;i>=0;i--)if(!roster[i].received)Remove(roster[i]);
            if(first){sound.Menu(false);Debug.Log("[Skybreak] Connected slot="+mine+" roster="+count);}
            if(newRound){feed.Clear();readyNotice=4;CursorMode(!pause);}
            if(ended&&phase!=Phase.Podium){
                CursorMode(false);pause=false;panel=Panel.Main;
                // A late joiner did not play this round. Match the host's tie-break rules.
                if(!first){
                    if(matchMode==1){
                        if(teamScore[0]!=teamScore[1])sound.Cue((teamScore[0]>teamScore[1]?0:1)==me.faction?"victory":"down");
                    }else{
                        var ordered=Ranks();
                        if(!TiedForFirst(ordered))sound.Cue(ordered[0]==me?"victory":"down");
                    }
                }
            }
            phase=ended?Phase.Podium:Phase.Match;
            lastSnapshotRemaining=nextRemaining;
            snapshotCount++;
        }
    }
}
