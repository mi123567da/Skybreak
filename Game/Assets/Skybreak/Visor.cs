using UnityEngine;
using UnityEngine.InputSystem;

namespace Skybreak
{
    public sealed partial class Relay
    {
        // Reuse the small numeric labels that otherwise allocate on every HUD update.
        static readonly string[] Padded=Labels("00"), Plain=Labels("0"), Reserve=Labels("0","/  ");
        static string[] Labels(string format,string prefix="")
        {
            var labels=new string[201];
            for(int i=0;i<labels.Length;i++)labels[i]=prefix+i.ToString(format);
            return labels;
        }
        static string Number(int n)=>n>=0 && n<Plain.Length ? Plain[n] : n.ToString();
        static string TwoDigits(int n)=>n>=0 && n<Padded.Length ? Padded[n] : n.ToString("00");
        readonly string[] slots=new string[Weapons];
        int lastSec=-1,lastGoal=-1,lastTenths=-1;
        string clockLabel,goalLabel,spawnLabel;
        void DrawBattle()
        {
            float x=W*.5f,y=H*.5f;
            bool end=phase==Phase.Podium;
            if(end || scores.IsPressed()){Board(end);return;}
            if(!batching)return;
            float hurt=Mathf.Clamp01(damageFx*2);
            if(me.Alive && flashLevel>0 && (hurt>0 || me.hp<=30))
                HudPanel(0,0,W,H,A(Rust,flashLevel*Mathf.Max(hurt*.44f,me.hp<=30?.18f:0)),true);
            if(hurt>0){
                for(int n=-2;n<=2;n++){
                    float ang=(hurtAngle+n*8)*Mathf.Deg2Rad;
                    var p=new Vector2(x+Mathf.Sin(ang)*124,y-Mathf.Cos(ang)*124);
                    Vector2 s=new Vector2(Mathf.Cos(ang),Mathf.Sin(ang))*9;
                    Line(p-s,p+s,6,A(Rust,hurt*.84f));
                }
            }
            Color dark=A(Ink,.85f);
            float top=23;
            int best=0;foreach(var p in roster)if(p!=me)best=Mathf.Max(best,p.kills);
            Box(x-153,top,306,55,dark);Box(x-153,top,76,4,Acid);Box(x+77,top,76,4,Rust);
            Txt(TwoDigits(me.kills),x-153,top+1,76,55,29,Acid,1,2);
            Txt(TwoDigits(best),x+77,top+1,76,55,29,Paper,1,2);
            Box(x-78,top+11,1,33,A(Paper,.2f));Box(x+77,top+11,1,33,A(Paper,.2f));
            int sec=Mathf.CeilToInt(remaining);
            if(sec!=lastSec){clockLabel=TwoDigits(sec/60)+":"+TwoDigits(sec%60);lastSec=sec;}
            Txt(clockLabel,x-78,top,156,55,31,sec<=30?Rust:Paper,1,1);
            Box(x-74,top+55,148,27,A(Ink,.72f));
            if(lastGoal!=goal){goalLabel="目标   "+goal+"   击杀";lastGoal=goal;}
            Txt(goalLabel,x-86,top+55,172,27,14,Paper,1,1);
            if(readyNotice>0 || hosting || client)
                Txt(hosting?"房主   /   "+localAddress:client?"联机   /   "+address:"单人练习     ·     TAB   战绩     ·     ESC   菜单",36,28,650,32,16,Paper,0,1,true);
            DrawVideoStats();
            for(int i=0;i<feed.Count;i++){
                var f=feed[i];float py=34+37*i;
                if(Time.time-f.time>5)continue;
                if(scale<.55f){
                    Box(W-349,py,315,32,A(Ink,f.local?.94f:.82f));
                    if(f.local)Box(W-350,py,3,32,Acid);
                    string summary=f.a+"  "+(f.head?"爆头":"›")+"  "+f.b;
                    Txt(summary,W-344,py,309,32,15,f.head?Rust:f.local?Acid:Paper,0,1,true);
                    continue;
                }
                Box(W-349,py,315,32,A(Ink,f.local?.9f:.63f));
                if(f.local)Box(W-350,py,3,32,Acid);
                Txt(f.a,W-344,py,128,32,15,f.a==me.name?Acid:Paper,2,1);
                Txt(f.head?"爆头":"››",W-215,py,47,32,15,f.head?Rust:Muted,1,1);
                Txt(f.b,W-161,py,121,32,15,f.b==me.name?Rust:Paper,0,1);
            }
            if(!me.Alive){
                float shade=Mathf.Clamp01((2.5f-me.respawn)*5)*.38f+Mathf.Clamp01(1-me.respawn/.22f)*.38f;
                Box(0,0,W,H,A(Ink,shade));
                Txt("被  "+killer+"  击倒",0,y+30,W,70,30,Paper,1,1,true);
                int tenths=Mathf.CeilToInt(Mathf.Max(0,me.respawn)*10);
                if(lastTenths!=tenths){spawnLabel="重新部署    "+(tenths*.1f).ToString("0.0")+" s";lastTenths=tenths;}
                Txt(spawnLabel,0,y+100,W,48,21,Acid,1,1,true);
                return;
            }
            if(respawnFade>0)Box(0,0,W,H,A(Ink,.76f*respawnFade/.22f));
            float by=H-120;
            Box(36,by,264,81,dark);
            Box(52,by+26,24,7,me.hp>30?Acid:Rust);Box(60.5f,by+17.5f,7,24,me.hp>30?Acid:Rust);
            Txt(Number(me.hp),89,by+3,120,54,36,Paper,0,2);
            Txt(me.shield>0?"重生保护":"生命值",153,by+8,126,47,15,me.shield>0?Ice:Muted,2,1);
            for(int i=0;i<10;i++){
                Box(53+i*23,by+59,20,8,A(Paper,.21f));
                Box(53+i*23,by+59,20*Mathf.Clamp01((me.hp-i*10)/10f),8,me.hp>30?Acid:Rust);
            }
            int gunIndex=me.gun;bool empty=me.clip[gunIndex]<=Mag[gunIndex]*.24f;
            float bx=W-345;
            Box(bx,by,309,81,dark);
            Txt(Models[gunIndex],bx+17,by+7,124,35,24,Paper,0,2);
            Txt(Classes[gunIndex],bx+19,by+40,129,29,15,Muted,0,1);
            Txt(TwoDigits(me.clip[gunIndex]),bx+114,by+4,100,70,45,empty?Rust:Acid,2,2);
            int stock=me.stock[gunIndex];
            Txt(stock>=0 && stock<Reserve.Length?Reserve[stock]:"/  "+stock,bx+225,by+21,80,43,20,Paper,0,1);
            Box(bx+139,by+69,149*me.clip[gunIndex]/Mag[gunIndex],3,empty?Rust:Acid);
            for(int i=0;i<Weapons;i++){
                float px=bx+i*79;
                Box(px,by-27,72,23,A(Ink,gunIndex==i?.89f:.66f));
                slots[i]??=(i+1)+"  "+Models[i];
                Txt(slots[i],px,by-27,72,23,12,gunIndex==i?Acid:Muted,1,1);
            }
            if(me.reload>0 || empty){
                Txt(me.reload>0?"换弹中":"R   换弹",0,y+70,W,34,16,Paper,1,1,true);
                if(me.reload>0){
                    Box(x-56,y+108,112,4,dark);Box(x-56,y+108,112*(1-me.reload/ReloadTime[me.gun]),4,Acid);
                }
            }
            if(readyNotice>0 && me.shield>0)
                Txt("自由混战    /    开火即解除保护",0,H-108,W,46,17,Paper,1,1,true);
            if(fragFx>0){
                float a=Mathf.Clamp01(fragFx*3);
                Box(x-150,y+132,300,42,A(Ink,.8f*a));
                Txt("击杀    "+fragLabel+"    +1",x-150,y+132,300,42,20,A(Acid,a),1,1);
            }
            if(HudSizing.UseHipReticle(ad)){
                float dist=(6+(gunIndex==1?17:gunIndex==3?9:gunIndex==2?4:0)+aimBloom*11+me.pace*6)*crosshairSize;
                float gap=HudSizing.MinimumPixels(dist,scale,4f);
                float length=HudSizing.MinimumPixels(8f*crosshairSize,scale,6f);
                float outerWidth=HudSizing.MinimumPixels(4f*crosshairSize,scale,2f);
                float innerWidth=HudSizing.MinimumPixels(2f*crosshairSize,scale,1f);
                for(int k=0;k<4;k++){
                    Vector2 dir=k==0?Vector2.left:k==1?Vector2.right:k==2?Vector2.up:Vector2.down;
                    var a=new Vector2(x,y)+dir*gap;var b=a+dir*length;
                    Line(a,b,outerWidth,A(Ink,.78f));Line(a,b,innerWidth,CrosshairTint);
                }
                float dot=HudSizing.MinimumPixels(5f*crosshairSize,scale,2f);
                float innerDot=HudSizing.MinimumPixels(3f*crosshairSize,scale,1f);
                Box(x-dot*.5f,y-dot*.5f,dot,dot,A(Ink,.8f));
                Box(x-innerDot*.5f,y-innerDot*.5f,innerDot,innerDot,CrosshairTint);
            }else{
                float focus=Mathf.InverseLerp(HudSizing.AdsReticleThreshold,1,ad);
                float gap=HudSizing.MinimumPixels(Mathf.Lerp(5.5f,3.5f,focus)*crosshairSize,scale,3f);
                float length=HudSizing.MinimumPixels(Mathf.Lerp(7f,5f,focus)*crosshairSize,scale,4f);
                float lineWidth=HudSizing.MinimumPixels(2.2f*crosshairSize,scale,1.5f);
                float dot=HudSizing.MinimumPixels(4f*crosshairSize,scale,2f);
                Color reticle=A(CrosshairTint,.78f+.18f*focus);
                Line(new Vector2(x-gap-length,y),new Vector2(x-gap,y),lineWidth,reticle);
                Line(new Vector2(x+gap,y),new Vector2(x+gap+length,y),lineWidth,reticle);
                Line(new Vector2(x,y-gap-length),new Vector2(x,y-gap),lineWidth,reticle);
                Line(new Vector2(x,y+gap),new Vector2(x,y+gap+length),lineWidth,reticle);
                Box(x-dot*.5f,y-dot*.5f,dot,dot,A(CrosshairTint,.9f));
            }
            if(hitFx>0){
                float hitWidth=HudSizing.MinimumPixels(3f,scale,1.5f);
                float hitLength=HudSizing.MinimumPixels(8f,scale,3f);
                for(int i=0;i<4;i++){
                    var dir=new Vector2(i%2==0?1:-1,i<2?1:-1);
                    Line(new Vector2(x,y)+dir*7,new Vector2(x,y)+dir*(7+hitLength),hitWidth,killFx?Rust:headFx?Acid:Paper);
                }
                Txt((headFx?"爆头  ":"")+lastDamage,x+30,y-40,137,35,19,headFx?Acid:Paper,0,1,true);
            }
        }
        // Match the canvas coordinates at any aspect ratio, including a window resize.
        bool ExitHovered()
        {
            var mouse=track?.pointer ?? Mouse.current;
            if(mouse==null)return false;
            float unit=Mathf.Max(.01f,Mathf.Min(Screen.width/1440f,Screen.height/900f));
            var pixel=mouse.position.ReadValue();
            var offset=new Vector2(pixel.x-Screen.width*.5f,Screen.height*.5f-pixel.y)/unit;
            return new Rect(-353,238,249,47).Contains(offset);
        }
        partial void CheckBoardExit()
        {
            var mouse=track?.pointer ?? Mouse.current;
            if((!testing || track?.boardTest==true) && mouse!=null && mouse.leftButton.wasPressedThisFrame && ExitHovered()){
                sound.Cue("click");Home();
            }
        }
        void Board(bool end)
        {
            Box(0,0,W,H,A(Ink,.64f));
            float left=W*.5f-378,top=H*.5f-320;
            Box(left,top,756,621,A(Ink,.91f));Box(left,top,756,5,Acid);
            Txt(end?(winner=="平局"?"平局   /   本局无胜者":"胜者   /   "+winner):"战绩    /    自由混战",left+34,top+21,690,64,34,Paper,0,1);
            Txt(end?Mathf.CeilToInt(remaining)+" 秒后开始下一局":Sectors[stage]+"     /     第 "+round+" 局",left+37,top+83,660,32,17,Acid,0,1);
            string[] heads={"排名","玩家","击杀","阵亡"};
            float[] cols={36,131,515,635};
            for(int i=0;i<4;i++)Txt(heads[i],left+cols[i],top+127,130,37,16,Muted);
            int rank=0;
            foreach(var p in Ranks()){
                float row=top+170+rank*47;var c=p==me?Acid:Paper;
                Box(left+25,row,704,44,A(Paper,p==me?.13f:.038f));
                Txt((++rank).ToString("00"),left+37,row,80,44,20,c,0,1);
                Txt(p.name+(p==me?"    /    你":p.bot?"    ·    AI":""),left+131,row,358,44,20,c,0,1);
                Txt(p.kills.ToString(),left+519,row,108,44,22,c,0,1);Txt(p.deaths.ToString(),left+639,row,90,44,22,c,0,1);
            }
            if(end){
                float x=left+25,y=top+558;
                bool over=ExitHovered();
                Box(x,y,249,47,A(Paper,over?.22f:.078f));
                Box(x,y+46,249,1,A(Paper,.17f));
                if(over)Box(x,y,4,47,Acid);
                Txt("返回大厅",x+20,y,140,47,21,Paper,0,1);
                Txt("ESC",x+160,y,63,47,15,Muted,2,1);
            }
            else Txt("松开 TAB 继续",left+37,top+564,510,34,16,Muted);
        }
    }
}
