using UnityEngine;
using UnityEngine.InputSystem;

namespace Skybreak
{
    public sealed partial class Relay
    {
        // Reuse the small numeric labels that otherwise allocate on every HUD update.
        static readonly string[] Padded=Labels("00"), Plain=Labels("0"), Reserve=Labels("0","/  ");
        static string[] Labels(string format,string prefix="",string suffix="")
        {
            var labels=new string[201];
            for(int i=0;i<labels.Length;i++)labels[i]=prefix+i.ToString(format)+suffix;
            return labels;
        }
        static string Number(int n)=>n>=0 && n<Plain.Length ? Plain[n] : n.ToString();
        static string TwoDigits(int n)=>n>=0 && n<Padded.Length ? Padded[n] : n.ToString("00");
        static readonly string[] SlotPrimaryLabels={"1 AX-30","1 SG-7","1 VX-45","1 MR-12","1 SR-9"};
        static readonly string[] SlotOnlyPrimaryLabels={"1 AX-30 · 仅主枪","1 SG-7 · 仅主枪","1 VX-45 · 仅主枪","1 MR-12 · 仅主枪","1 SR-9 · 仅主枪"};
        static readonly string[] SlotGrenadeLabels={"4 HE-1 0","4 HE-1 1","4 HE-1 2"};
        static readonly string[] FreeGrenadeLabels={"8 HE-1 0","8 HE-1 1","8 HE-1 2"};
        static readonly string[] GrenadeCountLabels={"x0","x1","x2"};
        static readonly string[] DeathPickLabels={"1 AX-30","2 SG-7","3 VX-45","4 MR-12","5 SR-9"};
        static readonly string[] GrenadeDistLabels={"1m","2m","3m","4m","5m","6m","7m"};
        static readonly Color FeedHeadColor=new Color32(255,118,56,255);
        static readonly Color MvpGold=new Color32(255,206,68,255);
        readonly string[] slots=new string[Weapons];
        int lastSec=-1,lastGoal=-1,lastTenths=-1,lastBoardStage=-1,lastBoardRound=-1;
        string clockLabel,goalLabel,spawnLabel,boardSubLabel;
        void DrawBattle()
        {
            float x=W*.5f,y=H*.5f;
            float hurt=Mathf.Clamp01(damageFx*2);
            float lowHpPulse=me.hp<=30?(.10f+.08f*(0.5f+0.5f*Mathf.Sin(Time.unscaledTime*6.5f))):0f;
            if(me.Alive && flashLevel>0 && (hurt>0 || me.hp<=30))
                HudPanel(0,0,W,H,A(Rust,flashLevel*Mathf.Max(hurt*.44f,lowHpPulse)),true);
            DrawDamageIndicators(x,y);
            DrawGrenadeWarnings(x,y);
            Color dark=A(Ink,.85f);
            float top=23;
            bool tdm=matchMode==1;
            if(tdm){
                Color blueC=TeamColor(0), orangeC=TeamColor(1);
                Box(x-168,top,336,55,dark);
                Box(x-168,top,90,4,blueC);Box(x+78,top,90,4,orangeC);
                Txt(TwoDigits(teamScore[0]),x-168,top+1,90,55,29,blueC,1,2);
                Txt(TwoDigits(teamScore[1]),x+78,top+1,90,55,29,orangeC,1,2);
                Box(x-78,top+11,1,33,A(Paper,.2f));Box(x+78,top+11,1,33,A(Paper,.2f));
            }else{
                int best=0;foreach(var p in roster)if(p!=me)best=Mathf.Max(best,p.kills);
                Box(x-153,top,306,55,dark);Box(x-153,top,76,4,Acid);Box(x+77,top,76,4,Rust);
                Txt(TwoDigits(me.kills),x-153,top+1,76,55,29,Acid,1,2);
                Txt(TwoDigits(best),x+77,top+1,76,55,29,Paper,1,2);
                Box(x-78,top+11,1,33,A(Paper,.2f));Box(x+77,top+11,1,33,A(Paper,.2f));
            }
            int sec=Mathf.CeilToInt(remaining);
            if(sec!=lastSec){clockLabel=TwoDigits(sec/60)+":"+TwoDigits(sec%60);lastSec=sec;}
            Txt(clockLabel,x-78,top,156,55,31,sec<=30?Rust:Paper,1,1);
            Box(x-92,top+55,184,27,A(Ink,.72f));
            if(lastGoal!=goal || string.IsNullOrEmpty(goalLabel)){
                goalLabel=(tdm?"团队目标  ":"目标  ")+goal+"  击杀";
                lastGoal=goal;
            }
            Txt(goalLabel,x-96,top+55,192,27,14,Paper,1,1);
            if(campaignIndex>=0 && campaignIndex<Campaign.Stages.Length){
                var st=Campaign.Stages[campaignIndex];
                if(st.maxDeaths>0){
                    int leftD=Mathf.Max(0,st.maxDeaths-me.deaths);
                    Box(x-92,top+84,184,24,A(Ink,.76f));
                    Txt("剩余阵亡额度  "+leftD,x-92,top+84,184,24,13,leftD<=1?Rust:Ice,1,1);
                }
            }
            if(readyNotice>0 || hosting || client || tdm){
                string info=hosting?"房主   /   "+localAddress:client?"联机   /   "+address:
                    tdm?(me.faction==0?"蓝队   ·   团队分队":"橙队   ·   团队分队")+(readyNotice>0?"   ·   TAB 地图/战绩   ·   ESC 菜单":""):
                    "自由大乱斗   ·   TAB 地图/战绩   ·   ESC 菜单";
                float badgeW=Mathf.Clamp(info.Length*13.5f+26f,160f,490f);
                Box(36,26,badgeW,32,A(Ink,.68f));
                Box(36,26,3,32,tdm?TeamColor(me.faction):Acid);
                Txt(info,48,26,badgeW-18f,32,15,tdm?TeamColor(me.faction):Paper,0,1,true);
            }
            DrawVideoStats();
            for(int i=0;i<feed.Count;i++){
                var f=feed[i];float py=34+37*i;
                if(Time.time-f.time>5)continue;
                Color fBorder=f.head?FeedHeadColor:Acid;
                if(scale<.55f){
                    Box(W-384,py,350,32,A(Ink,f.local?.94f:.82f));
                    if(f.local || f.head)Box(W-385,py,3,32,fBorder);
                    string summary=f.a+"  "+(f.tag??"")+"  "+f.b;
                    Txt(summary,W-378,py,340,32,14,f.head?FeedHeadColor:f.local?Acid:Paper,0,1,true);
                    continue;
                }
                Box(W-430,py,396,32,A(Ink,f.local?.9f:.66f));
                if(f.local || f.head)Box(W-431,py,3,32,fBorder);
                Txt(f.a,W-424,py,96,32,14,f.a==me.name?Acid:Paper,2,1);
                Txt(f.tag??"",W-323,py,186,32,13,f.head?FeedHeadColor:f.pierce?Acid:Muted,1,1,f.head||f.pierce);
                Txt(f.b,W-132,py,92,32,14,f.b==me.name?Rust:Paper,0,1);
            }
            if(InTeamIntro){
                Color tc=TeamColor(me.faction);
                string teamName=me.faction==0?"蓝队":"橙队";
                Box(x-210,72,420,92,A(Ink,.88f));
                Box(x-210,72,420,4,tc);
                Txt("你属于  "+teamName,x-210,80,420,44,30,tc,1,1,true);
                int introTenths=Mathf.CeilToInt(Mathf.Max(0f,teamIntro)*10f);
                if(lastTenths!=introTenths){spawnLabel="开战倒计时    "+(introTenths*.1f).ToString("0.0")+" s";lastTenths=introTenths;}
                Txt(spawnLabel,x-210,124,420,32,18,Paper,1,1,true);
                float pw=114f, pg=10f, totalW=pw*5f+pg*4f, sx=x-totalW*.5f, sy=H-134f;
                Txt("按 1-5 或滚轮选择开局主武器（当前："+Models[me.primaryGun]+"）",0,sy-34f,W,26,15,Paper,1,1,true);
                for(int k=0;k<PrimaryCount;k++){
                    bool sel=k==me.primaryGun;
                    float px=sx+k*(pw+pg);
                    Box(px,sy,pw,36,A(Ink,sel?.95f:.74f));
                    if(sel)Box(px,sy,pw,3,tc);
                    Txt(DeathPickLabels[k],px,sy,pw,36,15,sel?tc:Paper,1,1);
                }
                return;
            }
            if(!me.Alive){
                float shade=Mathf.Clamp01((2.5f-me.respawn)*5)*.34f+Mathf.Clamp01(1-me.respawn/.22f)*.34f;
                Box(0,0,W,H,A(Ink,shade));
                string wName=Models[Mathf.Clamp(killerWeapon,0,Weapons-1)];
                string zName=HitZoneName(killerZone);
                string deathLine="被 "+killer+" 使用 "+wName+"（"+zName+" · 距离 "+Mathf.RoundToInt(killerDist)+"m）击倒";
                Txt(deathLine,0,y+30,W,70,26,Paper,1,1,true);
                int tenths=Mathf.CeilToInt(Mathf.Max(0,me.respawn)*10);
                if(lastTenths!=tenths){spawnLabel="重新部署    "+(tenths*.1f).ToString("0.0")+" s";lastTenths=tenths;}
                Txt(spawnLabel,0,y+96,W,44,21,Acid,1,1,true);
                Txt("下命主枪 · 按 1-5 或滚轮快捷切换",0,y+146,W,26,14,Muted,1,1,true);
                float pw=110f, pg=10f, totalW=pw*5f+pg*4f, sx=x-totalW*.5f, sy=y+178f;
                for(int k=0;k<PrimaryCount;k++){
                    bool sel=k==preferredPrimary;
                    float px=sx+k*(pw+pg);
                    Box(px,sy,pw,32,A(Ink,sel?.94f:.72f));
                    if(sel)Box(px,sy,pw,3,Acid);
                    Txt(DeathPickLabels[k],px,sy,pw,32,14,sel?Acid:Paper,1,1);
                }
                return;
            }
            if(respawnFade>0)Box(0,0,W,H,A(Ink,.76f*respawnFade/.22f));
            float by=H-120;
            if(scale>=.55f)DrawTacticalRadar(36,by-(me.crouch?170:148),132);
            if(me.crouch){
                Box(36,by-27,76,23,A(Ink,.88f));
                Box(36,by-27,76,2,Ice);
                Txt("下蹲",36,by-27,76,23,13,Ice,1,1);
            }
            Box(36,by,264,81,dark);
            if(tdm)Box(36,by,5,81,TeamColor(me.faction));
            Box(52,by+26,24,7,me.hp>30?Acid:Rust);Box(60.5f,by+17.5f,7,24,me.hp>30?Acid:Rust);
            Txt(Number(me.hp),89,by+3,120,54,36,Paper,0,2);
            Txt(me.shield>0?"重生保护":tdm?(me.faction==0?"蓝队 · 生命值":"橙队 · 生命值"):"生命值",145,by+8,136,47,15,me.shield>0?Ice:tdm?TeamColor(me.faction):Muted,2,1);
            for(int i=0;i<10;i++){
                Box(53+i*23,by+59,20,8,A(Paper,.21f));
                Box(53+i*23,by+59,20*Mathf.Clamp01((me.hp-i*10)/10f),8,me.hp>30?Acid:Rust);
            }
            int gunIndex=me.gun;
            bool melee=IsMelee(gunIndex), utility=IsGrenade(gunIndex);
            bool empty=!melee && !utility && Mag[gunIndex]>0 && me.clip[gunIndex]<=Mag[gunIndex]*.24f;
            float boxW=348f;
            float bx=W-boxW-36f;
            Box(bx,by,boxW,81,dark);
            Txt(Models[gunIndex],bx+17,by+7,130,35,24,Paper,0,2);
            Txt(Classes[gunIndex],bx+19,by+40,136,29,15,Muted,0,1);
            if(melee){
                Txt("近战",bx+152,by+6,178,42,30,Acid,2,1);
                Txt("F 检视 · 右键重击",bx+142,by+48,188,24,13,Muted,2,1);
            }else if(utility){
                int gc=Mathf.Clamp(me.clip[gunIndex],0,GrenadeCountLabels.Length-1);
                Txt(GrenadeCountLabels[gc],bx+152,by+4,178,44,34,me.clip[gunIndex]>0?Acid:Rust,2,2);
                Txt("左键高抛 · 右键低抛",bx+136,by+48,196,24,13,Muted,2,1);
            }else{
                Txt(TwoDigits(me.clip[gunIndex]),bx+148,by+4,100,70,45,empty?Rust:Acid,2,2);
                int stock=me.stock[gunIndex];
                Txt(stock>=0 && stock<Reserve.Length?Reserve[stock]:"/  "+stock,bx+259,by+21,80,43,20,Paper,0,1);
                Box(bx+168,by+69,158f*me.clip[gunIndex]/Mathf.Max(1,Mag[gunIndex]),3,empty?Rust:Acid);
            }
            if(IsFfaPrimaryOnly && !IsFfaFreeSwitch){
                int pIdx=Mathf.Clamp(me.primaryGun,0,PrimaryCount-1);
                Box(bx,by-27,boxW,23,A(Ink,.92f));
                Box(bx,by-27,boxW,2,Acid);
                Txt(SlotOnlyPrimaryLabels[pIdx],bx,by-27,boxW,23,12,Acid,1,1);
            }else if(IsFfaFreeSwitch){
                float pW=(boxW-16f)/5f;
                for(int s=0;s<PrimaryCount;s++){
                    bool activeSlot=gunIndex==s;
                    float px=bx+s*(pW+4f);
                    Box(px,by-27,pW,23,A(Ink,activeSlot?.92f:.68f));
                    if(activeSlot)Box(px,by-27,pW,2,Acid);
                    Txt(DeathPickLabels[s],px,by-27,pW,23,11,activeSlot?Acid:Paper,1,1);
                }
                if(!IsFfaPrimaryOnly){
                    float tW=(boxW-8f)/3f;
                    int gc=Mathf.Clamp(me.clip[WeaponGrenade],0,FreeGrenadeLabels.Length-1);
                    for(int s=0;s<3;s++){
                        int wId=WeaponPistol+s;
                        bool activeSlot=gunIndex==wId;
                        bool hasItem=!IsGrenade(wId) || me.clip[WeaponGrenade]>0;
                        float px=bx+s*(tW+4f);
                        Box(px,by-53,tW,22,A(Ink,activeSlot?.92f:hasItem?.68f:.38f));
                        if(activeSlot)Box(px,by-53,tW,2,Acid);
                        string label=s==0?"6 P-19":s==1?"7 BF-1":FreeGrenadeLabels[gc];
                        Txt(label,px,by-53,tW,22,11,activeSlot?Acid:hasItem?Paper:Muted,1,1);
                    }
                }
            }else{
                float slotW=83f, slotStep=88.3f;
                for(int s=0;s<4;s++){
                    int wId=WeaponOfSlot(me,s);
                    bool activeSlot=gunIndex==wId;
                    bool hasItem=!IsGrenade(wId) || me.clip[WeaponGrenade]>0;
                    float px=bx+s*slotStep;
                    Box(px,by-27,slotW,23,A(Ink,activeSlot?.92f:hasItem?.68f:.38f));
                    if(activeSlot)Box(px,by-27,slotW,2,Acid);
                    int gc=Mathf.Clamp(me.clip[WeaponGrenade],0,SlotGrenadeLabels.Length-1);
                    string label=s==0?SlotPrimaryLabels[Mathf.Clamp(wId,0,PrimaryCount-1)]:s==1?"2 P-19":s==2?"3 BF-1":SlotGrenadeLabels[gc];
                    Txt(label,px,by-27,slotW,23,11,activeSlot?Acid:hasItem?Paper:Muted,1,1);
                }
            }
            if(!melee && !utility && (me.reload>0 || empty)){
                if(me.reload>0){
                    float ratio=Mathf.Clamp01(1f-me.reload/Mathf.Max(.1f,ReloadTime[gunIndex]));
                    Txt("换弹中",x-58,y+34,116,16,11,Paper,1,1,true);
                    Box(x-58,y+52,116,5,dark);
                    Box(x-58,y+52,116*ratio,5,Acid);
                }else{
                    float pulse=.72f+.28f*Mathf.Sin(Time.unscaledTime*10f);
                    Box(x-76,y+72,152,28,A(Ink,.84f*pulse));
                    Box(x-76,y+72,152,2,A(Rust,pulse));
                    Txt(me.clip[gunIndex]==0?"弹匣空 · R 换弹":"低弹药 · R 换弹",x-76,y+72,152,28,14,A(Rust,pulse),1,1,true);
                }
            }
            if(readyNotice>0 && me.shield>0)
                Txt((tdm?"团队竞技":"自由混战")+"    /    开火即解除保护",0,H-108,W,46,17,Paper,1,1,true);
            if(fragFx>0){
                float a=Mathf.Clamp01(fragFx*3);
                Box(x-150,y+132,300,42,A(Ink,.8f*a));
                Txt("击杀    "+fragLabel+"    +1",x-150,y+132,300,42,20,A(Acid,a),1,1);
            }
            float assistRem=assistUntil-Time.time;
            if(assistRem>0f){
                float a=Mathf.Clamp01(assistRem*3f);
                Box(x-118,y+234,236,30,A(Ink,.80f*a));
                Box(x-118,y+234,3,30,A(Ice,a));
                Txt("助攻 · ASSIST",x-118,y+234,236,30,15,A(Ice,a),1,1,true);
            }
            float pierceRem=pierceUntil-Time.time;
            float shutdownRem=shutdownUntil-Time.time;
            if(pierceRem>0f && pierceCount>=2){
                float a=Mathf.Clamp01(pierceRem*2.5f);
                string pText=pierceCount>=5?"一穿"+pierceCount+" · 贯通全灭！":pierceCount==4?"穿甲四杀 · 势不可挡":pierceCount==3?"穿甲三杀 · 贯通连破":"穿甲双杀 · 一箭双雕";
                Box(x-164,116,328,38,A(Ink,.88f*a));
                Box(x-164,116,328,3,A(Rust,a));
                Txt(pText,x-164,116,328,38,19,A(Acid,a),1,2,true);
            }else if(shutdownRem>0f){
                float a=Mathf.Clamp01(shutdownRem*2.4f);
                float pop=shutdownRem>1.95f?1f+(shutdownRem-1.95f)*0.55f:1f;
                Color sGold=new Color32(255,196,64,255);
                float bw=344f*pop, bh=38f;
                Box(x-bw*.5f,116,bw,bh,A(Ink,.90f*a));
                Box(x-bw*.5f,116,bw,3,A(sGold,a));
                Txt("终结连杀 · SHUTDOWN",x-bw*.5f,116,bw,bh,19,A(sGold,a),1,2,true);
            }else if(streakBannerUntil>Time.time && streakBannerCount>=2){
                float sRem=streakBannerUntil-Time.time;
                float a=Mathf.Clamp01(sRem*2.8f);
                float pop=sRem>1.55f?1f+(sRem-1.55f)*0.55f:1f;
                int tier=streakBannerCount>=6?6:streakBannerCount;
                string sText=tier>=6?"超神 · UNSTOPPABLE":tier==5?"五杀 · RAMPAGE":tier==4?"四杀 · QUADRA KILL":tier==3?"三杀 · TRIPLE KILL":"双杀 · DOUBLE KILL";
                Color sAccent=tier>=6?new Color32(255,196,64,255):tier>=4?Rust:Acid;
                float bw=328f*pop, bh=38f;
                Box(x-bw*.5f,116,bw,bh,A(Ink,.88f*a));
                Box(x-bw*.5f,116,bw,3,A(sAccent,a));
                Txt(sText,x-bw*.5f,116,bw,bh,tier>=5?20:19,A(tier>=6?sAccent:Paper,a),1,2,true);
            }
            DrawKillStreakBanner(x,y);
            Color aimColor=aimingTeammate?TeamColor(me.faction):CrosshairTint;
            if(aimingTeammate)Txt("友军",x-40,y+24,80,24,14,aimColor,1,1,true);
            int optic=WeaponOpticOf(gunIndex);
            int effectiveOptic=optic>0?optic:(gunIndex==4?4:(gunIndex==3?2:1));
            if(melee || utility){
                DrawCrosshairStyle(x,y,0f,aimColor,1,1f);
                if(utility && grenadeCharging){
                    Box(x-46,y+28,92,5,A(Ink,.82f));
                    Box(x-46,y+28,92*grenadeCharge,5,Acid);
                    Txt("蓄力",x-46,y+35,92,20,12,Acid,1,1,true);
                }
            }else if(HudSizing.UseHipReticle(ad)){
                var wb=FeelSpring.GetBallistics(gunIndex);
                float airBonus=me.grounded?0f:wb.AirSpread*2.4f;
                float heatBonus=me.recoilHeat*wb.MaxHeatSpread*6.5f;
                float dist=(6+(gunIndex==1?17:gunIndex==4?20:gunIndex==3?9:gunIndex==2?4:0)+aimBloom*9+heatBonus+airBonus+me.pace*6)*crosshairSize;
                DrawCrosshairStyle(x,y,dist,aimColor,crosshairStyle,1f);
            }else if(effectiveOptic==4){
                // 8× 狙击镜：像素对齐密位刻度细十字 + 暗边高亮中心点。
                float s=Mathf.Max(scale,.01f), inv=1f/s;
                float cx=Mathf.Round(x*s)*inv, cy=Mathf.Round(y*s)*inv;
                float focus=Mathf.InverseLerp(HudSizing.AdsReticleThreshold,1,ad);
                float lineW=Mathf.Max(1,Mathf.RoundToInt(1.5f*s))*inv;
                float halfW=lineW*.5f;
                Color scopeInk=A(Ink,.76f*focus);
                Color scopeTint=A(aimColor,.96f*focus);
                float gap=10f, span=220f;
                Box(cx-span,cy-halfW,span-gap,lineW,scopeInk);
                Box(cx+gap,cy-halfW,span-gap,lineW,scopeInk);
                Box(cx-halfW,cy-span,lineW,span-gap,scopeInk);
                Box(cx-halfW,cy+gap,lineW,span-gap,scopeInk);
                for(int k=1;k<=4;k++){
                    float off=Mathf.Round((gap+k*26f)*s)*inv;
                    Box(cx-4.5f,cy+off-halfW,9f,lineW,scopeInk);
                    Box(cx-off-halfW,cy-3.5f,lineW,7f,scopeInk);
                    Box(cx+off-halfW,cy-3.5f,lineW,7f,scopeInk);
                }
                float dotW=Mathf.Max(2,Mathf.RoundToInt(3f*crosshairSize*s*.5f)*2)*inv;
                float pad=Mathf.Max(1,Mathf.RoundToInt(1f*crosshairSize*s))*inv;
                DrawOutlinedBox(cx-dotW*.5f,cy-dotW*.5f,dotW,dotW,pad,A(Ink,.78f*focus),scopeTint);
            }else if(effectiveOptic==3){
                // 4× 精确镜：像素对齐双线测距十字 + 2 档风偏/弹道刻度 + 高亮中心点。
                float s=Mathf.Max(scale,.01f), inv=1f/s;
                float cx=Mathf.Round(x*s)*inv, cy=Mathf.Round(y*s)*inv;
                float focus=Mathf.InverseLerp(HudSizing.AdsReticleThreshold,1,ad);
                float lineW=Mathf.Max(1,Mathf.RoundToInt(1.6f*s))*inv;
                float halfW=lineW*.5f;
                Color scopeInk=A(Ink,.72f*focus);
                Color scopeTint=A(aimColor,.94f*focus);
                float gap=8f, span=115f;
                Box(cx-span,cy-halfW,span-gap,lineW,scopeInk);
                Box(cx+gap,cy-halfW,span-gap,lineW,scopeInk);
                Box(cx-halfW,cy-span*.75f,lineW,span*.75f-gap,scopeInk);
                Box(cx-halfW,cy+gap,lineW,span-gap,scopeInk);
                for(int k=1;k<=2;k++){
                    float off=Mathf.Round((gap+k*24f)*s)*inv;
                    Box(cx-4f,cy+off-halfW,8f,lineW,scopeInk);
                    Box(cx-off-halfW,cy-3f,lineW,6f,scopeInk);
                    Box(cx+off-halfW,cy-3f,lineW,6f,scopeInk);
                }
                float dotW=Mathf.Max(2,Mathf.RoundToInt(3f*crosshairSize*s*.5f)*2)*inv;
                float pad=Mathf.Max(1,Mathf.RoundToInt(1f*crosshairSize*s))*inv;
                DrawOutlinedBox(cx-dotW*.5f,cy-dotW*.5f,dotW,dotW,pad,A(Ink,.75f*focus),scopeTint);
            }else if(effectiveOptic==2){
                // 2× 战术镜：ACOG 风格倒 V 尖端瞄准标 + 像素对齐弹道下坠刻度。
                float s=Mathf.Max(scale,.01f), inv=1f/s;
                float cx=Mathf.Round(x*s)*inv, cy=Mathf.Round(y*s)*inv;
                float focus=Mathf.InverseLerp(HudSizing.AdsReticleThreshold,1,ad);
                float arm=9.5f*crosshairSize;
                float outerW=HudSizing.MinimumPixels(3.8f*crosshairSize,scale,2f);
                float innerW=HudSizing.MinimumPixels(2f*crosshairSize,scale,1.2f);
                Color rim=A(Ink,.74f*focus);
                Color tint=A(aimColor,.92f*focus);
                Vector2 apex=new Vector2(cx,cy);
                Vector2 left=new Vector2(cx-arm,cy+arm*.95f);
                Vector2 right=new Vector2(cx+arm,cy+arm*.95f);
                Line(left,apex,outerW,rim); Line(apex,right,outerW,rim);
                Line(left,apex,innerW,tint); Line(apex,right,innerW,tint);
                float stadiaW=Mathf.Max(1,Mathf.RoundToInt(1.5f*s))*inv;
                float halfW=stadiaW*.5f;
                Box(cx-halfW,cy+arm*1.3f,stadiaW,arm*2.5f,rim);
                Box(cx-5f,cy+arm*2.1f-halfW,10f,stadiaW,rim);
                Box(cx-3.5f,cy+arm*3.1f-halfW,7f,stadiaW,rim);
            }else{
                // 1× 全息红点：像素对齐圆环 + 四向微刻度 + 清晰中心红点。
                float s=Mathf.Max(scale,.01f), inv=1f/s;
                float cx=Mathf.Round(x*s)*inv, cy=Mathf.Round(y*s)*inv;
                float focus=Mathf.InverseLerp(HudSizing.AdsReticleThreshold,1,ad);
                float rad=Mathf.Round(Mathf.Lerp(21f,17f,focus)*crosshairSize*s)*inv;
                float ringW=HudSizing.MinimumPixels(1.8f*crosshairSize,scale,1.2f);
                float halfR=ringW*.5f;
                Color ringColor=A(aimColor,.62f+.22f*focus);
                const int segs=24;
                for(int i=0;i<segs;i++){
                    float a0=i*(Mathf.PI*2f/segs), a1=(i+1)*(Mathf.PI*2f/segs);
                    Vector2 p0=new Vector2(cx+Mathf.Cos(a0)*rad,cy+Mathf.Sin(a0)*rad);
                    Vector2 p1=new Vector2(cx+Mathf.Cos(a1)*rad,cy+Mathf.Sin(a1)*rad);
                    Line(p0,p1,ringW,ringColor);
                }
                float tick=4.5f*crosshairSize;
                Box(cx-rad-tick,cy-halfR,tick+1f,ringW,ringColor);
                Box(cx+rad-1f,cy-halfR,tick+1f,ringW,ringColor);
                Box(cx-halfR,cy-rad-tick,ringW,tick+1f,ringColor);
                Box(cx-halfR,cy+rad-1f,ringW,tick+1f,ringColor);
                float dotW=Mathf.Max(2,Mathf.RoundToInt(3f*crosshairSize*s*.5f)*2)*inv;
                float pad=Mathf.Max(1,Mathf.RoundToInt(1f*crosshairSize*s))*inv;
                DrawOutlinedBox(cx-dotW*.5f,cy-dotW*.5f,dotW,dotW,pad,A(Ink,.72f),A(aimColor,.96f));
            }
            DrawHitConfirmation(x,y);
        }
        void DrawOutlinedBox(float bx,float by,float bw,float bh,float pad,Color rim,Color fg)
        {
            Box(bx-pad,by-pad,bw+pad*2f,bh+pad*2f,rim);
            Box(bx,by,bw,bh,fg);
        }
        void DrawCrosshairStyle(float x,float y,float dist,Color aimColor,int style,float alpha)
        {
            var g=HudSizing.ComputeCrosshairGeometry(x,y,dist,crosshairSize,scale,style);
            Color rim=A(Ink,.82f*alpha);
            Color fg=A(aimColor,alpha);
            if(g.HasRing){
                const int segs=24;
                Color ringRim=A(Ink,.68f*alpha);
                for(int i=0;i<segs;i++){
                    float a0=i*(Mathf.PI*2f/segs), a1=(i+1)*(Mathf.PI*2f/segs);
                    Vector2 p0=new Vector2(g.Cx+Mathf.Cos(a0)*g.RingRadius,g.Cy+Mathf.Sin(a0)*g.RingRadius);
                    Vector2 p1=new Vector2(g.Cx+Mathf.Cos(a1)*g.RingRadius,g.Cy+Mathf.Sin(a1)*g.RingRadius);
                    Line(p0,p1,g.RingOuterW,ringRim);
                }
                for(int i=0;i<segs;i++){
                    float a0=i*(Mathf.PI*2f/segs), a1=(i+1)*(Mathf.PI*2f/segs);
                    Vector2 p0=new Vector2(g.Cx+Mathf.Cos(a0)*g.RingRadius,g.Cy+Mathf.Sin(a0)*g.RingRadius);
                    Vector2 p1=new Vector2(g.Cx+Mathf.Cos(a1)*g.RingRadius,g.Cy+Mathf.Sin(a1)*g.RingRadius);
                    Line(p0,p1,g.RingInnerW,fg);
                }
            }
            if(g.HasLeft)DrawOutlinedBox(g.Left.X,g.Left.Y,g.Left.W,g.Left.H,g.Pad,rim,fg);
            if(g.HasRight)DrawOutlinedBox(g.Right.X,g.Right.Y,g.Right.W,g.Right.H,g.Pad,rim,fg);
            if(g.HasTop)DrawOutlinedBox(g.Top.X,g.Top.Y,g.Top.W,g.Top.H,g.Pad,rim,fg);
            if(g.HasBottom)DrawOutlinedBox(g.Bottom.X,g.Bottom.Y,g.Bottom.W,g.Bottom.H,g.Pad,rim,fg);
            if(g.HasDot)DrawOutlinedBox(g.Dot.X,g.Dot.Y,g.Dot.W,g.Dot.H,g.Pad,rim,fg);
        }
        void DrawGrenadeWarnings(float x,float y)
        {
            if(!me.Alive || grenades.Count==0)return;
            for(int i=0;i<grenades.Count;i++){
                var g=grenades[i];
                if(g.owner!=null && IsTeammate(me,g.owner))continue;
                Vector3 diff=g.pos-me.Pos;
                float dist=diff.magnitude;
                if(dist>GrenadeRadius+0.5f)continue;
                float ang=Mathf.DeltaAngle(me.yaw,Mathf.Atan2(diff.x,diff.z)*Mathf.Rad2Deg)*Mathf.Deg2Rad;
                float sin=Mathf.Sin(ang), cos=Mathf.Cos(ang);
                float radius=152f;
                float gx=x+sin*radius, gy=y-cos*radius;
                float pulse=0.68f+0.32f*Mathf.Sin(Time.unscaledTime*(g.fuse<0.7f?26f:14f));
                Color warn=A(Rust,pulse);
                Box(gx-28,gy-22,56,42,A(Ink,.86f));
                Box(gx-28,gy-22,56,3,warn);
                int dm=Mathf.Clamp(Mathf.RoundToInt(dist),1,GrenadeDistLabels.Length);
                Txt("危!",gx-28,gy-18,56,18,13,warn,1,1);
                Txt(GrenadeDistLabels[dm-1],gx-28,gy-2,56,18,13,Paper,1,1);
                Box(gx-22,gy+15,44*Mathf.Clamp01(g.fuse/GrenadeFuse),3,warn);
            }
        }
        Vector2 PointerOffset()
        {
            var mouse=track?.pointer ?? Mouse.current;
            if(mouse==null)return new Vector2(-9999,-9999);
            float unit=Mathf.Max(.01f,Mathf.Min(Screen.width/1440f,Screen.height/900f));
            var pixel=mouse.position.ReadValue();
            return new Vector2(pixel.x-Screen.width*.5f,Screen.height*.5f-pixel.y)/unit;
        }
        bool ExitHovered()=>new Rect(-353,238,220,47).Contains(PointerOffset());
        bool ReplayHovered()=>campaignIndex>=0 && new Rect(-118,238,200,47).Contains(PointerOffset());
        bool NextStageHovered()=>campaignIndex>=0 && campaignIndex+1<Campaign.Stages.Length && campaignLastStars>0 && new Rect(98,238,220,47).Contains(PointerOffset());
        int PodiumHoverBits()=>(ExitHovered()?1:0)|(ReplayHovered()?2:0)|(NextStageHovered()?4:0);
        partial void CheckBoardExit()
        {
            var mouse=track?.pointer ?? Mouse.current;
            if((!testing || track?.boardTest==true) && mouse!=null && mouse.leftButton.wasPressedThisFrame){
                if(ExitHovered()){sound.Cue("click");Home();}
                else if(ReplayHovered()){sound.Cue("click");BeginCampaign(campaignIndex);}
                else if(NextStageHovered()){sound.Cue("click");BeginCampaign(campaignIndex+1);}
            }
        }
        static readonly string[] StatLabels={"命中率","爆头率","最高连杀","总伤害"};
        static readonly string[] PercentLabels=Labels("0",suffix:"%");
        const float StatColumn=90f;
        float liveStatsX,liveStatsY;
        int lastBoardDamage=-1;
        string boardDamage;
        void DrawLiveStats()
        {
            if(lastBoardDamage!=me.damageDealt){
                lastBoardDamage=me.damageDealt;
                boardDamage=Number(lastBoardDamage);
            }
            void Value(int column,string text) =>
                Txt(text,liveStatsX+column*StatColumn,liveStatsY+30,StatColumn,40,24,Paper,1,1);
            Value(0,PercentLabels[CombatPercent(me.shotsHit,me.shotsFired)]);
            Value(1,PercentLabels[CombatPercent(me.headKills,me.kills)]);
            Value(2,Number(me.bestStreak));
            Value(3,boardDamage);
        }
        void Board(bool end)
        {
            Box(0,0,W,H,A(Ink,.66f));
            float top=H*.5f-320;
            float left, panelW;
            if(end){
                panelW=756;
                left=W*.5f-378;
            }else{
                float fullLeft=W*.5f-610;
                DrawTacticalFullMap(fullLeft,top,486,621);
                left=fullLeft+500;
                panelW=720;
            }
            float rowW=panelW-52;
            Box(left,top,panelW,621,A(Ink,.91f));Box(left,top,panelW,5,Acid);
            bool tdm=matchMode==1;
            string headText=end?(winner=="平局"?"平局   /   本局无胜者":tdm?winner+"   ("+teamScore[0]+" : "+teamScore[1]+")":"胜者   /   "+winner):
                tdm?"战绩    /    团队竞技":"战绩    /    自由混战";
            Txt(headText,left+34,top+21,end?panelW-66:285,64,34,Paper,0,1);
            string subText;
            if(end){
                subText=campaignIndex>=0?(campaignLastStars>0?"通关评价  "+new string('★',campaignLastStars)+new string('☆',3-campaignLastStars):"未通关 · 可重玩本关"):Mathf.CeilToInt(remaining)+" 秒后开始下一局";
            }else{
                if(lastBoardStage!=stage || lastBoardRound!=round || string.IsNullOrEmpty(boardSubLabel)){
                    boardSubLabel=Sectors[stage]+"     /     第 "+round+" 局";
                    lastBoardStage=stage;lastBoardRound=round;
                }
                subText=boardSubLabel;
                liveStatsX=left+panelW-25-StatColumn*StatLabels.Length;
                liveStatsY=top+32;
                for(int i=0;i<StatLabels.Length;i++){
                    float x=liveStatsX+StatColumn*i;
                    Box(x,liveStatsY+8,1,56,A(Paper,.16f));
                    Txt(StatLabels[i],x,liveStatsY,StatColumn,30,15,Muted,1,1);
                }
            }
            Txt(subText,left+37,top+83,end?panelW-96:280,32,17,Acid,0,1);
            float killCol=panelW-294, deathCol=panelW-204, assistCol=panelW-114;
            Txt("排名",left+36,top+127,80,37,16,Muted);
            Txt("玩家",left+131,top+127,150,37,16,Muted);
            Txt("击杀",left+killCol,top+127,80,37,16,Muted,1);
            Txt("阵亡",left+deathCol,top+127,80,37,16,Muted,1);
            Txt("助攻",left+assistCol,top+127,80,37,16,Muted,1);
            var ordered=Ranks();
            int mvpId=ordered.Count>0?ordered[0].id:-1;
            if(tdm){
                float rowY=top+168;
                float rowH=end?33:36, rowStep=end?35:38, maxRowY=end?top+482:top+530;
                for(int team=0;team<2;team++){
                    Color tc=TeamColor(team);
                    Box(left+25,rowY,rowW,26,A(tc,.22f));
                    Box(left+25,rowY,4,26,tc);
                    Txt((team==0?"蓝队":"橙队")+"   ·   总击杀 "+teamScore[team],left+38,rowY,400,26,15,tc,0,1);
                    rowY+=30;
                    int teamRank=0;
                    foreach(var p in ordered){
                        if(p.faction!=team)continue;
                        var c=p==me?Acid:Paper;
                        Box(left+25,rowY,rowW,rowH,A(Paper,p==me?.13f:.038f));
                        Txt(TwoDigits(++teamRank),left+37,rowY,80,rowH,18,c,0,1);
                        bool isMvp=end && p.id==mvpId;
                        string tag=p==me?"  /  你":p.bot?"  ·  AI":"";
                        Txt(p.name+tag,left+131,rowY,killCol-(isMvp?218:145),rowH,18,c,0,1);
                        if(isMvp){
                            float mx=left+killCol-74;
                            Box(mx,rowY+5,64,rowH-10,A(MvpGold,.18f));
                            Box(mx,rowY+5,3,rowH-10,MvpGold);
                            Txt("[MVP]",mx,rowY+5,64,rowH-10,13,MvpGold,1,2,true);
                        }
                        Txt(Number(p.kills),left+killCol,rowY,80,rowH,20,c,1,1);
                        Txt(Number(p.deaths),left+deathCol,rowY,80,rowH,20,c,1,1);
                        Txt(Number(p.assists),left+assistCol,rowY,80,rowH,20,c,1,1);
                        rowY+=rowStep;
                        if(rowY>maxRowY)break;
                    }
                    rowY+=6;
                }
            }else{
                int rank=0;
                float rowH=end?39:44, rowStep=end?42:47;
                foreach(var p in ordered){
                    float row=top+170+rank*rowStep;var c=p==me?Acid:Paper;
                    Box(left+25,row,rowW,rowH,A(Paper,p==me?.13f:.038f));
                    Txt(TwoDigits(++rank),left+37,row,80,rowH,20,c,0,1);
                    bool isMvp=end && p.id==mvpId;
                    string tag=p==me?"    /    你":p.bot?"    ·    AI":"";
                    Txt(p.name+tag,left+131,row,killCol-(isMvp?224:145),rowH,20,c,0,1);
                    if(isMvp){
                        float mx=left+killCol-78;
                        Box(mx,row+7,68,rowH-14,A(MvpGold,.18f));
                        Box(mx,row+7,3,rowH-14,MvpGold);
                        Txt("[MVP]",mx,row+7,68,rowH-14,14,MvpGold,1,2,true);
                    }
                    Txt(Number(p.kills),left+killCol,row,80,rowH,22,c,1,1);
                    Txt(Number(p.deaths),left+deathCol,row,80,rowH,22,c,1,1);
                    Txt(Number(p.assists),left+assistCol,row,80,rowH,22,c,1,1);
                }
            }
            if(end){
                float sy=top+514;
                Box(left+25,sy,rowW,34,A(Paper,.065f));
                Box(left+25,sy,3,34,MvpGold);
                Txt(GetPodiumSummaryText(),left+38,sy,rowW-24,34,15,Paper,1,1,true);
                float x=left+25,y=top+558;
                bool over=ExitHovered();
                Box(x,y,220,47,A(Paper,over?.22f:.078f));
                Box(x,y+46,220,1,A(Paper,.17f));
                if(over)Box(x,y,4,47,Acid);
                Txt("返回大厅",x+20,y,130,47,20,Paper,0,1);
                Txt("ESC",x+148,y,52,47,14,Muted,2,1);
                if(campaignIndex>=0){
                    float rx=left+260;
                    bool rOver=ReplayHovered();
                    Box(rx,y,200,47,A(Paper,rOver?.22f:.078f));
                    if(rOver)Box(rx,y,4,47,Acid);
                    Txt("重玩本关",rx+20,y,160,47,20,Paper,0,1);
                    if(campaignIndex+1<Campaign.Stages.Length && campaignLastStars>0){
                        float nx=left+476;
                        bool nOver=NextStageHovered();
                        Box(nx,y,220,47,nOver?Paper:Acid);
                        Txt("下一关",nx+20,y,180,47,20,Ink,1,1);
                    }
                }
            }
            else{
                Txt(mapOpen?"按 M 或 ESC 关闭地图":"松开 TAB 继续   ·   按 M 固定地图",left+37,top+564,panelW-60,34,16,Muted);
            }
        }

        struct MapSpan { public float minX, maxX, minZ, maxZ; public byte kind; }
        const int MapGrid = 44;
        readonly MapSpan[] mapSpans = new MapSpan[1024];
        int mapSpanCount;
        GameObject cachedMapTerrain;
        float mapHalfExtent = 28f;
        Rect tacticalGrid;

        void EnsureTacticalMapCache()
        {
            if(terrain==null || terrain==cachedMapTerrain)return;
            cachedMapTerrain=terrain;
            mapSpanCount=0;
            float maxAbs=22f;
            if(starts!=null){
                for(int i=0;i<starts.Length;i++){
                    float ax=Mathf.Abs(starts[i].x), az=Mathf.Abs(starts[i].z);
                    if(ax>maxAbs)maxAbs=ax;
                    if(az>maxAbs)maxAbs=az;
                }
            }
            mapHalfExtent=Mathf.Clamp(maxAbs+6f,24f,42f);
            float cell=(mapHalfExtent*2f)/MapGrid;
            for(int gz=0;gz<MapGrid;gz++){
                float wz=-mapHalfExtent+(gz+.5f)*cell;
                byte runKind=0;
                int runStart=0;
                for(int gx=0;gx<=MapGrid;gx++){
                    byte kind=0;
                    if(gx<MapGrid){
                        float wx=-mapHalfExtent+(gx+.5f)*cell;
                        if(Physics.Raycast(new Vector3(wx,18f,wz),Vector3.down,out var hit,24f,1,QueryTriggerInteraction.Ignore)){
                            if(hit.point.y>=2.2f)kind=2;
                            else if(hit.point.y>=0.75f)kind=1;
                        }
                    }
                    if(kind!=runKind){
                        if(runKind!=0 && mapSpanCount<mapSpans.Length){
                            mapSpans[mapSpanCount++]=new MapSpan{
                                minX=-mapHalfExtent+runStart*cell,
                                maxX=-mapHalfExtent+gx*cell,
                                minZ=-mapHalfExtent+gz*cell,
                                maxZ=-mapHalfExtent+(gz+1)*cell,
                                kind=runKind
                            };
                        }
                        runKind=kind;
                        runStart=gx;
                    }
                }
            }
        }

        bool InSightOf(Pilot observer,Pilot enemy)
        {
            if(observer==null || enemy==null || !observer.Alive || !enemy.Alive)return false;
            Vector3 diff=enemy.Pos-observer.Pos;
            float distSq=diff.x*diff.x+diff.z*diff.z;
            if(distSq>0.01f && distSq>=16f){
                float yawRad=observer.yaw*Mathf.Deg2Rad;
                float inv=1f/Mathf.Sqrt(distSq);
                float dot=(diff.x*inv)*Mathf.Sin(yawRad)+(diff.z*inv)*Mathf.Cos(yawRad);
                if(dot<0.22f)return false;
            }
            return Visible(observer,enemy);
        }

        bool EnemyVisibleOnMap(Pilot enemy)
        {
            if(enemy==null || !enemy.Alive || me==null)return false;
            if(enemy.RevealedByShot)return true;
            if(me.Alive && InSightOf(me,enemy))return true;
            for(int i=0;i<roster.Count;i++){
                var ally=roster[i];
                if(ally==me || !ally.Alive || !IsTeammate(me,ally))continue;
                if(InSightOf(ally,enemy))return true;
            }
            return false;
        }

        void DrawMapMarker(float px,float py,float yawDeg,Color c,float dotSize,bool showFacing)
        {
            Box(px-dotSize*.5f,py-dotSize*.5f,dotSize,dotSize,c);
            if(showFacing){
                float rad=yawDeg*Mathf.Deg2Rad;
                float fx=Mathf.Sin(rad), fz=Mathf.Cos(rad);
                Line(new Vector2(px,py),new Vector2(px+fx*(dotSize+4f),py-fz*(dotSize+4f)),1.6f,Paper);
            }
        }

        void DrawFovCone(float px,float py,float yawDeg,float coneLen)
        {
            float leftRad=(yawDeg-36f)*Mathf.Deg2Rad;
            float rightRad=(yawDeg+36f)*Mathf.Deg2Rad;
            Line(new Vector2(px,py),new Vector2(px+Mathf.Sin(leftRad)*coneLen,py-Mathf.Cos(leftRad)*coneLen),1.3f,A(Acid,.34f));
            Line(new Vector2(px,py),new Vector2(px+Mathf.Sin(rightRad)*coneLen,py-Mathf.Cos(rightRad)*coneLen),1.3f,A(Acid,.34f));
        }

        void DrawTacticalFullMap(float rx,float ry,float w,float h)
        {
            EnsureTacticalMapCache();
            Box(rx,ry,w,h,A(Ink,.93f));
            Box(rx,ry,w,5,Acid);
            Txt("战术大地图",rx+24,ry+20,260,36,24,Paper,0,1);
            Txt(Sectors[stage],rx+24,ry+54,280,24,14,Acid,0,1);
            Txt("N ↑",rx+w-56,ry+24,36,24,14,Muted,2,1);

            float pad=24f, mapSize=w-pad*2f;
            float mx=rx+pad, my=ry+90f;
            tacticalGrid=new Rect(mx,my,mapSize,mapSize);
            Box(mx,my,mapSize,mapSize,A(Ink,.96f));
            Box(mx,my,mapSize,1,A(Paper,.22f));
            Box(mx,my+mapSize-1,mapSize,1,A(Paper,.22f));
            Box(mx,my,1,mapSize,A(Paper,.22f));
            Box(mx+mapSize-1,my,1,mapSize,A(Paper,.22f));
            for(int g=1;g<4;g++){
                float off=mapSize*(g/4f);
                Box(mx+off,my,1,mapSize,A(Paper,.06f));
                Box(mx,my+off,mapSize,1,A(Paper,.06f));
            }

            float ext=mapHalfExtent;
            float invSpan=1f/(ext*2f);
            for(int i=0;i<mapSpanCount;i++){
                var s=mapSpans[i];
                float sx=mx+(s.minX+ext)*invSpan*mapSize;
                float ex=mx+(s.maxX+ext)*invSpan*mapSize;
                float sy=my+(ext-s.maxZ)*invSpan*mapSize;
                float ey=my+(ext-s.minZ)*invSpan*mapSize;
                Color wc=s.kind==2?A(Paper,.34f):A(Paper,.16f);
                Box(sx,sy,Mathf.Max(1.5f,ex-sx),Mathf.Max(1.5f,ey-sy),wc);
            }

            float ly=my+mapSize+18f;
            Box(mx,ly+5,9,9,Acid); Txt("你",mx+14,ly,36,20,13,Paper,0,1);
            if(matchMode==1){
                Box(mx+54,ly+5,9,9,TeamColor(me.faction)); Txt("队友",mx+68,ly,72,20,13,Paper,0,1);
            }
            float enemyX=mx+(matchMode==1?132:68);
            Box(enemyX,ly+5,9,9,Rust); Txt("敌人(视线/开火1.5s)",enemyX+14,ly,180,20,13,Paper,0,1);
            Box(mx+350,ly+5,9,9,Ice); Txt("手雷",mx+364,ly,60,20,13,Paper,0,1);
            Txt("浅灰 = 墙体/建筑     ·     暗灰 = 掩体/矮台",mx,ly+26,mapSize,20,12,Muted,0,1);
        }

        void DrawTacticalMarkers()
        {
            float mx=tacticalGrid.x, my=tacticalGrid.y, mapSize=tacticalGrid.width;
            float ext=mapHalfExtent, invSpan=1f/(2f*ext);
            for(int i=0;i<grenades.Count;i++){
                var gp=grenades[i].pos;
                float gx=mx+Mathf.Clamp01((gp.x+ext)*invSpan)*mapSize;
                float gy=my+Mathf.Clamp01((ext-gp.z)*invSpan)*mapSize;
                Box(gx-3.5f,gy-3.5f,7f,7f,Ice);
            }

            if(me!=null){
                for(int i=0;i<roster.Count;i++){
                    var other=roster[i];
                    if(other==me || !other.Alive)continue;
                    bool mate=IsTeammate(me,other);
                    if(!mate && !EnemyVisibleOnMap(other))continue;
                    var op=other.Pos;
                    float px=mx+Mathf.Clamp01((op.x+ext)*invSpan)*mapSize;
                    float py=my+Mathf.Clamp01((ext-op.z)*invSpan)*mapSize;
                    if(mate){
                        DrawMapMarker(px,py,other.yaw,TeamColor(other.faction),7.5f,true);
                    }else{
                        bool firing=other.RevealedByShot;
                        float ds=firing?9f:7.5f;
                        if(firing)Box(px-6.5f,py-6.5f,13f,13f,A(Rust,.32f));
                        DrawMapMarker(px,py,other.yaw,Rust,ds,false);
                    }
                }
                if(me.Alive){
                    var mp=me.Pos;
                    float px=mx+Mathf.Clamp01((mp.x+ext)*invSpan)*mapSize;
                    float py=my+Mathf.Clamp01((ext-mp.z)*invSpan)*mapSize;
                    DrawFovCone(px,py,me.yaw,56f);
                    DrawMapMarker(px,py,me.yaw,Acid,8.5f,true);
                }
            }

        }

        void DrawTacticalRadar(float rx,float ry,float size)
        {
            if(me==null)return;
            EnsureTacticalMapCache();
            float cx=rx+size*.5f, cy=ry+size*.5f, rad=size*.5f-6f;
            const float range=26f;
            Box(rx,ry,size,size,A(Ink,.80f));
            Box(rx,ry,size,2,Acid);
            Box(rx,ry+size-1,size,1,A(Paper,.20f));
            Box(rx,ry,1,size,A(Paper,.20f));
            Box(rx+size-1,ry,1,size,A(Paper,.20f));

            Vector3 myPos=me.Pos;
            float pxPerMeter=rad/range;
            float clipL=rx+3f, clipR=rx+size-3f, clipT=ry+3f, clipB=ry+size-3f;
            for(int i=0;i<mapSpanCount;i++){
                var s=mapSpans[i];
                float x0=cx+(s.minX-myPos.x)*pxPerMeter;
                float x1=cx+(s.maxX-myPos.x)*pxPerMeter;
                float y0=cy-(s.maxZ-myPos.z)*pxPerMeter;
                float y1=cy-(s.minZ-myPos.z)*pxPerMeter;
                if(x1<clipL || x0>clipR || y1<clipT || y0>clipB)continue;
                x0=Mathf.Max(x0,clipL); x1=Mathf.Min(x1,clipR);
                y0=Mathf.Max(y0,clipT); y1=Mathf.Min(y1,clipB);
                if(x1-x0<0.8f || y1-y0<0.8f)continue;
                Box(x0,y0,x1-x0,y1-y0,s.kind==2?A(Paper,.32f):A(Paper,.15f));
            }

            Box(cx-rad,cy,rad*2f,1,A(Paper,.08f));
            Box(cx,cy-rad,1,rad*2f,A(Paper,.08f));
            DrawFovCone(cx,cy,me.yaw,rad*.72f);

            for(int i=0;i<roster.Count;i++){
                var other=roster[i];
                if(other==me || !other.Alive)continue;
                bool mate=IsTeammate(me,other);
                var pos=other.Pos;
                float dx=pos.x-myPos.x, dz=pos.z-myPos.z;
                float distSq=dx*dx+dz*dz;
                if(!mate && (distSq>range*range || !EnemyVisibleOnMap(other)))continue;
                float dist=Mathf.Sqrt(distSq);
                float norm=Mathf.Min(1f,dist/range);
                float inv=dist>0.001f?1f/dist:0f;
                float px=cx+(dx*inv)*norm*rad;
                float py=cy-(dz*inv)*norm*rad;
                if(mate){
                    DrawMapMarker(px,py,other.yaw,TeamColor(other.faction),5.5f,true);
                }else{
                    bool firing=other.RevealedByShot;
                    if(firing)Box(px-5f,py-5f,10f,10f,A(Rust,.34f));
                    DrawMapMarker(px,py,other.yaw,Rust,firing?6.5f:5.5f,false);
                }
            }
            for(int i=0;i<grenades.Count;i++){
                float dx=grenades[i].pos.x-myPos.x, dz=grenades[i].pos.z-myPos.z;
                if(Mathf.Abs(dx)>range || Mathf.Abs(dz)>range)continue;
                float px=cx+dx*pxPerMeter, py=cy-dz*pxPerMeter;
                Box(px-3f,py-3f,6f,6f,Ice);
            }
            DrawMapMarker(cx,cy,me.yaw,Acid,6f,true);
            Txt("N",cx-8,ry+3,16,14,10,Muted,1,1);
            Txt("TAB",rx+size-30,ry+size-16,26,14,10,Muted,2,1);
        }
    }
}
