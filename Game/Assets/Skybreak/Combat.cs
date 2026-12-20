using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        struct Elim { public string a,b; public bool head,local; public float time; }
        readonly List<Elim> feed=new List<Elim>(6);
        float predictedShot, aimBloom;
        int shotsSeen, ownShots, contacts, totalKills, lastDamage;
        const float VxFalloffStart=10f, VxFalloffSpan=16f;
        sealed class Brain {
            public Pilot target;
            public Vector3 goal, error;
            public float nextThink, react, roam, dodge, burst, rest, jumpAt, evadeUntil, sign=1;
            public bool sees;
        }
        bool Visible(Pilot a,Pilot b)
        {
            return !Physics.Linecast(a.Eye,b.Eye-Vector3.up*.14f,1,QueryTriggerInteraction.Ignore);
        }
        Intent Think(Pilot p,float dt)
        {
            Brain brain=p.brain;
            var input=new Intent{gun=p.gun, yaw=p.yaw,pitch=p.pitch};
            float now=Time.time;
            if(brain.nextThink<=now || brain.target!=null && !brain.target.Alive){
                brain.nextThink=now+Rand(.10f,.20f);
                Pilot best=null;float bestCost=100;
                foreach(var other in roster) {
                    if(other==p || !other.Alive || other.shield>.02f) continue;
                    var gap=other.Pos-p.Pos;
                    float cost=gap.magnitude;
                    if(other==brain.target)cost*=.7f;
                    else if(Vector3.Dot(p.Aim,gap.normalized)<-.3f && cost>6) cost+=15;
                    if(cost<bestCost && cost<44 && Visible(p,other)) {best=other;bestCost=cost;}
                }
                if(best!=null && brain.target!=best){
                    brain.react=now+Rand(.34f,.7f)*(1.28f-matchDifficulty*.24f);
                    brain.rest=brain.burst=0;
                }
                brain.sees=best!=null;
                brain.target=best;
                if(best!=null) {
                    brain.goal=best.Pos;brain.roam=now+1.4f;
                    float distance=Vector3.Distance(best.Pos,p.Pos);
                    float scatter=(.33f+distance*.033f)*(1.29f-matchDifficulty*.31f);
                    brain.error=Random.insideUnitSphere*scatter;
                }
                if(brain.dodge<now){brain.sign=rng.Next(2)==0?1:-1; brain.dodge=now+Rand(.65f,1.6f);}
            }
            Vector3 stride;
            if(brain.target!=null && brain.target.Alive){
                var enemy=brain.target;
                Vector3 delta=enemy.Pos+Vector3.up*1.22f+brain.error-p.Eye;
                float distance=delta.magnitude;
                var aim=Quaternion.LookRotation(delta).eulerAngles;
                input.yaw=Mathf.MoveTowardsAngle(p.yaw,aim.y,dt*220);
                input.pitch=Mathf.MoveTowardsAngle(p.pitch,Mathf.DeltaAngle(0,aim.x),dt*150);
                if(now>brain.rest && now>brain.burst){brain.burst=now+Rand(.29f,.68f);brain.rest=brain.burst+Rand(.30f,.66f);}
                input.attack=now>brain.react && now<brain.burst && Vector3.Angle(delta,p.Aim)<9f;
                if(p.gun==1 && distance>17)input.gun=0;
                else if(p.id%3==0 && distance<7)input.gun=1;
                else if(p.gun==3 && distance<8)input.gun=2;
                else if(p.id%4==1 && distance>19)input.gun=3;
                if(p.gun==3){input.focus=true;input.attack&=!p.held && p.cool<=dt;}
                float desired=p.gun==0?10:p.gun==3?16:p.gun==2?7:5;
                Vector3 flank=Vector3.Cross(Vector3.up,delta.normalized)*brain.sign;
                float evade=now<brain.evadeUntil?1.25f:.72f;
                Vector3 moveGoal=BotTactics.ResolveGoal(p.id,p.Pos,brain.goal,enemy.Pos,p.hp,brain.sees,p.sinceHurt,now,desired,out bool retreat);
                stride=retreat || distance>desired+3 || p.reload>0 ? nav.Steer(p.id,p.Pos,moveGoal)+flank*(retreat?.12f:now<brain.evadeUntil?.78f:.28f) :
                    (distance<desired*.54f ? -delta.normalized*.6f : Vector3.zero)+flank*evade;
                stride=BotTactics.ClampStride(p.Pos,stride,flank,ref brain.sign);
            } else {
                if(now>=brain.roam || (brain.goal-p.Pos).sqrMagnitude<2.5f){
                    var other=roster[rng.Next(roster.Count)];
                    brain.goal=other!=p&&other.Alive&&rng.Next(4)!=0 ? other.Pos:starts[rng.Next(starts.Length)];
                    brain.roam=now+Rand(2.5f,5.5f);
                }
                stride=nav.Steer(p.id,p.Pos,brain.goal);
                if(stride.sqrMagnitude>.05f)
                    input.yaw=Mathf.MoveTowardsAngle(p.yaw,Mathf.Atan2(stride.x,stride.z)*Mathf.Rad2Deg,dt*165);
                input.pitch=Mathf.MoveTowardsAngle(p.pitch,0,dt*80);
            }
            if(p.grounded && stride.sqrMagnitude>.15f && now>=brain.jumpAt &&
               Physics.Raycast(p.Pos+Vector3.up*.35f,stride,1.1f,1)&&!Physics.Raycast(p.Pos+Vector3.up*1.25f,stride,1.1f,1)){
                input.jump=true;brain.jumpAt=now+1.3f;
            }
            var local=Quaternion.Euler(0,-input.yaw,0)*stride;
            input.axis=Vector2.ClampMagnitude(new Vector2(local.x,local.z),1);
            input.reload=p.clip[p.gun]==0 || brain.target==null && p.clip[p.gun]<Mag[p.gun]/2;
            return input;
        }

        void AlertBot(Pilot bot,Pilot attacker,bool head)
        {
            if(client || !bot.bot || attacker==null || !attacker.Alive)return;
            var brain=bot.brain??(bot.brain=new Brain());
            float reaction=Mathf.Lerp(.24f,.10f,matchDifficulty*.5f)*(head?.8f:1);
            brain.target=attacker;brain.sees=true;brain.goal=attacker.Pos;brain.error=Vector3.zero;
            brain.react=Time.time+reaction;brain.nextThink=Time.time+.06f;
            brain.burst=brain.rest=0;brain.sign=rng.Next(2)==0?1:-1;
            brain.evadeUntil=Time.time+Mathf.Lerp(.28f,.46f,matchDifficulty*.5f);
        }

        void PredictEffects(Pilot p,Intent i,float dt)
        {
            p.command=i;
            predictedShot-=dt;
            bool trigger=i.attack && (p.gun!=3 || !p.held);
            p.held=i.attack;
            if(trigger && p.reload<=0 && p.cool<=.05f && p.clip[p.gun]>0 && predictedShot<=0 && p.gun==i.gun) {
                predictedShot=Delay[p.gun]; Kick(p);
            }
        }
        void Kick(Pilot p)
        {
            float factor=p.gun==0?1:p.gun==1?2.15f:p.gun==2?.85f:1.55f;
            aimBloom=Mathf.Min(1,aimBloom+.42f*factor);
            feel.PunchWeapon(p.gun,ad);
            gun.Fire();sound.Shot(p.Eye,p.gun,true);
        }
        // Carry only the portion of this frame past an active deadline.
        // Idle time must not accumulate into a burst when fire is pressed again.
        static float TickWeaponTimer(ref float timer,float dt)
        {
            if(timer<=0)return 0;
            timer-=dt;
            if(timer>.00001f)return 0;
            float excess=Mathf.Max(0,-timer);
            timer=0;
            return excess;
        }
        void Simulate(Pilot p,Intent input,float dt)
        {
            p.shield=Mathf.Max(0,p.shield-dt);
            bool trigger=input.attack && (input.gun!=3 || !p.held || p.tap);
            p.held=input.attack;
            float carry=TickWeaponTimer(ref p.cool,dt);
            p.sinceHurt+=dt;
            if(p.sinceHurt>=5 && p.hp<100){
                int ticks=Mathf.FloorToInt((p.sinceHurt-5)*18)-Mathf.FloorToInt(Mathf.Max(0,p.sinceHurt-5-dt)*18);
                p.hp=Mathf.Min(100,p.hp+ticks);
            }
            if(input.gun!=p.gun){
                p.gun=input.gun;p.cool=Mathf.Max(.28f,p.cool);p.reload=0;
                if(p==me)sound.Cue("switch");
            }
            int w=p.gun;
            if(p.reload>0){
                carry=TickWeaponTimer(ref p.reload,dt);
                if(p.reload>0)return;
                int load=Mathf.Min(Mag[w]-p.clip[w],p.stock[w]);
                p.clip[w]+=load;p.stock[w]-=load;
                if(p==me)sound.Cue("reload_done");
                // A held trigger may fire on this very frame.
            }
            if(p.stock[w]==0&&p.clip[w]==0 && p.cool<=0) {
                // The relay supplies a reserve magazine after an empty-weapon delay.
                p.stock[w]=Mag[w];p.cool=1.3f-carry;
            }
            if((input.reload||p.clip[w]==0 && p.cool<=0) && p.stock[w]>0 && p.clip[w]<Mag[w]){
                p.reload=ReloadTime[w]-(input.reload?0:carry);
                if(p==me)sound.Cue("reload");
                return;
            }
            if(!trigger || p.cool>0 || p.clip[w]<=0)return;
            p.shield=0;p.clip[w]--;p.cool=Delay[w]-carry;Shoot(p);
        }
        // Analytical hit zones match the rig and ignore the shooter's own controller.
        static float Sphere(Vector3 from, Vector3 dir, Vector3 center,float radius)
        {
            var v=center-from; float b=Vector3.Dot(v,dir);
            float d=b*b-(v.sqrMagnitude-radius*radius);
            if(d<0 || b<0)return float.PositiveInfinity;
            return Mathf.Max(0,b-Mathf.Sqrt(d));
        }
        bool HitPilotShield(Vector3 origin,Vector3 ray,float maxDist,Pilot shooter)
        {
            for(int k=0;k<roster.Count;k++){
                var other=roster[k];
                if(other==shooter||!other.Alive||other.shield<=0)continue;
                Vector3 basePos=other.Pos;
                float d=Mathf.Min(Sphere(origin,ray,basePos+Vector3.up*1.62f,.235f),
                        Mathf.Min(Sphere(origin,ray,basePos+Vector3.up*1.17f,.385f),
                        Mathf.Min(Sphere(origin,ray,basePos+Vector3.up*.74f,.34f),
                        Sphere(origin,ray,basePos+Vector3.up*.31f,.31f))));
                if(d<maxDist)return true;
            }
            return false;
        }
        readonly int[] hits=new int[Capacity];
        readonly bool[] heads=new bool[Capacity];
        void Shoot(Pilot p)
        {
            var origin=p.Eye;int w=p.gun;
            // Resolve the first ray from the press without changing the pilot's
            // latest pose. Damage can publish the final snapshot inside Shoot.
            var aim=p.tap && p.press.gun==w ? p.press :
                new Intent{yaw=p.yaw,pitch=p.pitch,focus=p.focus};
            int count=w==1?9:1;
            bool shieldHit=false;
            System.Array.Clear(hits,0,Capacity);System.Array.Clear(heads,0,Capacity);
            for(int i=0;i<count;i++){
                float spread=w==1?(aim.focus?3.65f:5.55f):
                    w==2?(aim.focus?.32f:.82f)+p.pace*.51f:
                    w==3?(aim.focus?0:1.42f)+p.pace*.18f:(aim.focus?.10f:.32f)+p.pace*.32f;
                var ang=Random.insideUnitCircle*spread;
                if(i==0&&w==1)ang=Vector2.zero;
                var ray=Quaternion.Euler(aim.pitch+ang.y,aim.yaw+ang.x,0)*Vector3.forward;
                float distance=95;Vector3 normal=Vector3.zero;
                if(Physics.Raycast(origin,ray,out var hit,95,1,QueryTriggerInteraction.Ignore)){
                    distance=hit.distance;normal=hit.normal;
                }
                int index=-1; bool head=false;
                for(int k=0;k<roster.Count;k++){
                    var other=roster[k];if(other==p||!other.Alive||other.shield>0)continue;
                    Vector3 basePos=other.Pos;
                    var h=Sphere(origin,ray,basePos+Vector3.up*1.62f,.235f);
                    var body=Mathf.Min(Sphere(origin,ray,basePos+Vector3.up*1.17f,.385f),
                             Mathf.Min(Sphere(origin,ray,basePos+Vector3.up*.74f,.34f),
                             Sphere(origin,ray,basePos+Vector3.up*.31f,.31f)));
                    if(Mathf.Min(h,body)>=distance)continue;
                    distance=Mathf.Min(h,body);index=k;head=h<=body;normal=-ray;
                }
                if(p==me && !client && !shieldHit && HitPilotShield(origin,ray,distance,p))shieldHit=true;
                if(index>=0) {
                    int raw=w==0?(head?48:24):w==1?(head?25:17):
                        w==2?(head?25:15):(head?108:56);
                    if(w==2 && distance>VxFalloffStart)
                        raw=Mathf.RoundToInt(raw*Mathf.Lerp(1,.62f,(distance-VxFalloffStart)/VxFalloffSpan));
                    hits[index]+=Mathf.RoundToInt(raw*(p.bot?(.64f+.12f*matchDifficulty):1));
                    heads[index]|=head;
                }
                if(w==0 || i<4 || index>=0)EmitShot(p,origin+distance*ray,normal,index>=0,i==0);
            }
            if(shieldHit)combatFeedback.RecordHit(HitKind.Shielded,0);
            for(int k=0;k<roster.Count && phase==Phase.Match;k++)if(hits[k]>0)Damage(p,roster[k],hits[k],heads[k]);
        }
        void Damage(Pilot a,Pilot b,int amount,bool head)
        {
            b.hp=Mathf.Max(0,b.hp-amount);b.sinceHurt=0;
            if(b.Alive)AlertBot(b,a,head);
            if(!b.Alive) {
                a.kills++;b.deaths++;a.streak++;b.streak=0;
                b.motor.enabled=false;b.respawn=2.5f;b.reload=0;
                a.stock[a.gun]=Mathf.Min(Mag[a.gun]*5,a.stock[a.gun]+Mag[a.gun]);
            }
            EmitHit(a,b,amount,head,!b.Alive);
            if(hosting){RecordDamage(a,b,amount,head,!b.Alive);if(!b.Alive)RecordKill(a,b,head);}
            if(a.kills>=goal)Finish();
        }
        void ShowShot(Pilot p,Vector3 end,Vector3 normal,bool flesh,bool main)
        {
            if(main){
                shotsSeen++;
                if(p==me) { ownShots++; if(!client||predictedShot<-.05f)Kick(p); }
                else {p.rig.Fire();sound.Shot(p.Eye,p.gun,false);}
            }
            if(client && p==me && !flesh){
                var delta=end-p.Eye;float dist=delta.magnitude;
                if(dist>.001f && HitPilotShield(p.Eye,delta*(1f/dist),dist,p))
                    combatFeedback.RecordHit(HitKind.Shielded,0);
            }
            var muzzle=p==me?gun.Muzzle:p.rig.Muzzle;
            if((muzzle-p.Eye).sqrMagnitude>5)muzzle=p.Eye+p.Aim*.6f;
            effects.Shot(muzzle,end,normal,flesh,p.gun,p==me);
        }
        void ShowHit(Pilot a,Pilot b,int damage,bool head,bool died)
        {
            contacts++;
            if(b==me){
                var v=a.Pos-b.Pos;
                hurtAngle=Mathf.DeltaAngle(me.yaw,Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg);
                combatFeedback.RegisterDamageFrom(me.Pos.x,me.Pos.z,me.yaw,a.Pos.x,a.Pos.z,damage);
                damageFx=.52f;sound.Cue(died?"down":"hurt");
                if(died){killer=a.name;combatFeedback.OnDeath();}
            } else b.rig.Hit();
            if(a==me) {
                lastDamage=damage; hitFx=died?.32f:.17f; headFx=head;killFx=died;
                combatFeedback.RecordHit(died?HitKind.Kill:(head?HitKind.Headshot:HitKind.Normal),damage,head);
                sound.Cue(died?"kill":(head?"head":"hit"));
                if(died){fragFx=1.65f;fragLabel=b.name;combatFeedback.RegisterKill(b.name,head);}
            }
            if(!died)return;
            totalKills++;
            effects.Eliminate(b.Pos);
            feed.Insert(0,new Elim{a=a.name,b=b.name,head=head,local=a==me||b==me,time=Time.time});
            if(feed.Count>4)feed.RemoveAt(feed.Count-1);
            Debug.Log("[Skybreak] Elimination "+a.id+" > "+b.id+" head="+head);
        }
    }
}
