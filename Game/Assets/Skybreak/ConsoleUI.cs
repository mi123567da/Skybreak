using System;
using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static readonly Color Paper=new Color32(243,248,239,255), Ink=new Color32(9,23,35,255),
            Muted=new Color32(183,202,210,255);
        Color Acid=>HudAccent;
        Color Ice=>HudInfo;
        Color Rust=>HudDanger;
        static Color A(Color c,float alpha){c.a=alpha;return c;}
        GUIStyle label,field;
        Font display,body,digits;
        Texture2D fade;
        float W,H,scale;
        bool rebindMode;
#if UNITY_ANDROID || UNITY_IOS
        bool menuTouchDown,menuTouchHeld,menuTouchUp,menuTouchConsumed;
        Vector2 menuTouchScreenPos,menuTouchGuiPos;
        int menuSliderTouchId;
#endif
        void SampleMenuTouch()
        {
#if UNITY_ANDROID || UNITY_IOS
            if(TouchControls.SampleMenuPointer(out var pos,out bool down,out bool held,out bool up)){
                menuTouchScreenPos=pos;
                if(down){menuTouchDown=true;menuTouchConsumed=false;}
                menuTouchHeld=held;
                if(up)menuTouchUp=true;
            }else{
                menuTouchHeld=false;
            }
#endif
        }
        void ResetMenuTouch()
        {
#if UNITY_ANDROID || UNITY_IOS
            menuTouchDown=menuTouchHeld=menuTouchUp=menuTouchConsumed=false;
            menuSliderTouchId=0;
            TouchControls.ResetMenuPointer();
#endif
        }
        Vector2 ActivePointerGuiPos()
        {
#if UNITY_ANDROID || UNITY_IOS
            if(menuTouchDown || menuTouchHeld)return menuTouchGuiPos;
#endif
            return Event.current.mousePosition;
        }
        bool MenuRectClicked(Rect r)
        {
            var ev=Event.current;
            if(ev.type==EventType.MouseDown && ev.button==0 && r.Contains(ev.mousePosition)){
#if UNITY_ANDROID || UNITY_IOS
                if(menuTouchConsumed)return false;
                menuTouchDown=false;
                menuTouchConsumed=true;
#endif
                ev.Use();
                return true;
            }
#if UNITY_ANDROID || UNITY_IOS
            if(ev.type==EventType.Repaint && menuTouchDown && !menuTouchConsumed && r.Contains(menuTouchGuiPos)){
                menuTouchDown=false;
                menuTouchConsumed=true;
                return true;
            }
#endif
            return false;
        }
        bool MenuAnyClicked()
        {
            var ev=Event.current;
            if(ev.type==EventType.MouseDown && ev.button==0){
                ev.Use();
#if UNITY_ANDROID || UNITY_IOS
                menuTouchDown=false;
                menuTouchConsumed=true;
#endif
                return true;
            }
#if UNITY_ANDROID || UNITY_IOS
            if(ev.type==EventType.Repaint && menuTouchDown && !menuTouchConsumed){
                menuTouchDown=false;
                menuTouchConsumed=true;
                return true;
            }
#endif
            return false;
        }
        static bool Cjk(string v)
        {
            for(int i=0;i<v.Length;i++)if(v[i]>255)return true;
            return false;
        }
        void EnsureUI()
        {
            if(label!=null)return;
#if UNITY_ANDROID || UNITY_IOS
            display=Font.CreateDynamicFontFromOSFont(new[]{"Roboto","Noto Sans CJK SC","Source Han Sans CN","Droid Sans Fallback","Arial"},64);
            body=Font.CreateDynamicFontFromOSFont(new[]{"Noto Sans CJK SC","Source Han Sans CN","Droid Sans Fallback","Roboto","Arial"},32);
            digits=Font.CreateDynamicFontFromOSFont(new[]{"Roboto","Noto Sans CJK SC","Droid Sans Fallback","Arial"},40);
#else
            display=Font.CreateDynamicFontFromOSFont(new[]{"Arial Black","Arial"},64);
            body=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","DengXian","SimHei","Noto Sans CJK SC","Source Han Sans CN","Droid Sans Fallback","Roboto","Arial"},32);
            digits=Font.CreateDynamicFontFromOSFont(new[]{"Bahnschrift","Arial"},40);
#endif
            label=new GUIStyle(GUI.skin.label) {richText=false,wordWrap=false,padding=new RectOffset(),clipping=TextClipping.Overflow};
            field=new GUIStyle(GUI.skin.textField){font=body,fontSize=22,padding=new RectOffset(15,12,0,0),alignment=TextAnchor.MiddleLeft};
            foreach(var state in new[]{field.normal,field.hover,field.active,field.focused}){state.background=Texture2D.whiteTexture;state.textColor=Ink;}
            fade=new Texture2D(256,1,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            for(int i=0;i<256;i++)fade.SetPixel(i,0,A(Ink,.98f*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.11f,.71f,i/255f)))));
            fade.Apply();
        }
        void Box(float x,float y,float w,float h,Color c,Texture2D tex=null)
        {
            if(batching){HudPanel(x,y,w,h,c,tex!=null);return;}
            if(Event.current.type!=EventType.Repaint||w<=0||h<=0)return;
            GUI.color=c;GUI.DrawTexture(new Rect(x,y,w,h),tex??Texture2D.whiteTexture);GUI.color=Color.white;
        }
        void Line(Vector2 a,Vector2 b,float width,Color color)
        {
            if(batching){HudLine(a,b,width,color);return;}
            if(Event.current.type!=EventType.Repaint)return;
            var old=GUI.matrix;var v=b-a;
            GUI.matrix=old*Matrix4x4.TRS(new Vector3(a.x,a.y,0),Quaternion.Euler(0,0,Mathf.Atan2(v.y,v.x)*Mathf.Rad2Deg),Vector3.one);
            Box(0,-width*.5f,v.magnitude,width,color);GUI.matrix=old;
        }
        void Txt(string text,float x,float y,float width,float height,int size,Color color,int align=0,int style=0,bool shadow=false)
        {
            if(track!=null && track.noText)return;
            size=HudSizing.FontSize(size,scale);
            if(batching){HudText(text,x,y,width,height,size,color,align,shadow);return;}
            if(Event.current.type!=EventType.Repaint)return;
            label.alignment=align==0?TextAnchor.MiddleLeft:align==1?TextAnchor.MiddleCenter:TextAnchor.MiddleRight;
            label.font=Cjk(text)?body:style>=2?display:digits;
            label.fontStyle=style==3?FontStyle.BoldAndItalic:style==1?FontStyle.Bold:FontStyle.Normal;
            label.fontSize=size;
            if(shadow){label.normal.textColor=A(Ink,.87f);GUI.Label(new Rect(x+1,y+2,width,height),text,label);}
            label.normal.textColor=color;GUI.Label(new Rect(x,y,width,height),text,label);
        }
        bool Button(string title,string hint,float x,float y,float w,float h,bool main=false,bool interactive=true)
        {
            var r=new Rect(x,y,w,h);
            bool over=interactive && r.Contains(ActivePointerGuiPos());
            var baseCol=main?(over?Paper:Acid):(over?A(Paper,.22f):A(Paper,.078f));
            Box(x,y,w,h,baseCol);if(!main)Box(x,y+h-1,w,1,A(Paper,.17f));
            if(over&&!main)Box(x,y,4,h,Acid);
            float pad=over?26:20;
            var c=main?Ink:Paper;
            Txt(title,x+pad,y-1,w-60,h,main?25:21,c,0,1);
            if(!string.IsNullOrEmpty(hint))Txt(hint,x,y,w-58,h,15,main?A(Ink,.74f):Muted,2,1);
            Line(new Vector2(x+w-32,y+h*.5f-6),new Vector2(x+w-25,y+h*.5f),2.3f,c);
            Line(new Vector2(x+w-32,y+h*.5f+6),new Vector2(x+w-25,y+h*.5f),2.3f,c);
            if(!interactive||!MenuRectClicked(r))return false;
            GUI.FocusControl(null);sound.Cue("click");notice="";return true;
        }
        void Logo(float x,float y,float s)
        {
            for(int i=0;i<3;i++){
                float dx=i*15*s,dy=i*6*s;
                Line(new Vector2(x+dx,y+36*s-dy),new Vector2(x+dx+20*s,y-dy),10*s,i==2?Paper:Acid);
            }
        }
        string Entry(string title,string content,int limit,float x,float y,float width)
        {
            Txt(title,x,y,width,30,16,Muted,0,1);
            GUI.backgroundColor=Paper;
            var value=GUI.TextField(new Rect(x,y+36,width,54),content,limit,field);
            GUI.backgroundColor=Color.white;return value;
        }
        bool Stepper(string name,string result,ref int value,int min,int max,float x,float y,float w,float h=52,bool wrap=false)
        {
            int before=value;
            Box(x,y,w,h,A(Paper,.08f));
            Txt(name,x+18,y,w-226,h,18,Paper,0,1);
            Txt(result,x+w-164,y,118,h,18,Acid,1,1);
            for(int sign=-1;sign<=1;sign+=2){
                var area=new Rect(x+w+(sign<0?-206:-44),y,40,h);
                bool over=area.Contains(ActivePointerGuiPos());
                Txt(sign<0?"-":"+",area.x,y-1,40,h,24,over?Acid:Paper,1,1);
                if(MenuRectClicked(area)){
                    if(wrap){
                        int span=max-min+1;
                        value=min+((value-min+sign)%span+span)%span;
                    }else{
                        value=Mathf.Clamp(value+sign,min,max);
                    }
                    sound.Cue("click");
                }
            }
            return value!=before;
        }
        void Slider(string name,float x,float y,float w,ref float value,float min,float max,string number)
        {
            Txt(name,x,y,w,24,18,Paper,0,1);Txt(number,x,y,w,24,19,Acid,2,1);
            var rect=new Rect(x,y+24,w,28);
            int id=GUIUtility.GetControlID(FocusType.Passive);
            var ev=Event.current;
            if(rect.Contains(ev.mousePosition)&&ev.type==EventType.MouseDown){GUIUtility.hotControl=id;
#if UNITY_ANDROID || UNITY_IOS
                menuTouchDown=false;menuTouchConsumed=true;
#endif
            }
            if(GUIUtility.hotControl==id){
                if(ev.type==EventType.MouseDrag || ev.type==EventType.MouseDown){
                    value=Mathf.Lerp(min,max,Mathf.Clamp01((ev.mousePosition.x-x)/w));ev.Use();
                } else if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();Save();}
            }
#if UNITY_ANDROID || UNITY_IOS
            if(ev.type==EventType.Repaint){
                if(menuTouchDown && !menuTouchConsumed && rect.Contains(menuTouchGuiPos)){
                    menuSliderTouchId=id;menuTouchDown=false;menuTouchConsumed=true;
                }
                if(menuSliderTouchId==id){
                    if(menuTouchHeld){
                        value=Mathf.Lerp(min,max,Mathf.Clamp01((menuTouchGuiPos.x-x)/w));
                    }else{
                        menuSliderTouchId=0;Save();
                    }
                }
            }
#endif
            float t=Mathf.InverseLerp(min,max,value);
            Box(x,y+38,w,4,A(Paper,.25f));Box(x,y+38,w*t,4,Acid);Box(x+t*w-4,y+30,8,18,Paper);
        }
        void FirstRunIntro(float menuLeft,float menuW,float heroY,float heroH,float rowStart,float btnH,float rowStep)
        {
            int s=Mathf.Clamp(firstRunStep,0,5);
            Rect spot=s==0?new Rect(menuLeft,heroY,menuW,heroH)
                :s==1?new Rect(menuLeft,rowStart,menuW,btnH)
                :s==2?new Rect(menuLeft,rowStart+rowStep,menuW,btnH)
                :s==3?new Rect(menuLeft,rowStart+rowStep*2f,menuW,btnH)
                :s==4?new Rect(menuLeft,rowStart+rowStep*3f,menuW,btnH)
                :new Rect(menuLeft,heroY,menuW,heroH);
            float pad=8f;
            float sx=Mathf.Max(0,spot.x-pad),sy=Mathf.Max(0,spot.y-pad);
            float sw=Mathf.Min(W-sx,spot.width+pad*2f),sh=Mathf.Min(H-sy,spot.height+pad*2f);
            // Four-quadrant dim around the highlighted menu entry so the target glows clearly.
            Color dim=A(Ink,.76f);
            Box(0,0,W,sy,dim);
            Box(0,sy+sh,W,Mathf.Max(0,H-(sy+sh)),dim);
            Box(0,sy,sx,sh,dim);
            Box(sx+sw,sy,Mathf.Max(0,W-(sx+sw)),sh,dim);
            // Pulsing high-contrast spotlight frame.
            float pulse=.72f+.28f*Mathf.Sin(Time.unscaledTime*5.2f);
            Color glow=A(Acid,.34f*pulse);
            Color rim=A(Acid,.95f);
            Box(sx-6,sy-6,sw+12,6,glow);Box(sx-6,sy+sh,sw+12,6,glow);
            Box(sx-6,sy,6,sh,glow);Box(sx+sw,sy,6,sh,glow);
            Box(sx,sy,sw,3.5f,rim);Box(sx,sy+sh-3.5f,sw,3.5f,rim);
            Box(sx,sy,3.5f,sh,rim);Box(sx+sw-3.5f,sy,3.5f,sh,rim);
            Box(sx-2,sy-2,18,4,Paper);Box(sx-2,sy-2,4,18,Paper);
            Box(sx+sw-16,sy+sh-2,18,4,Paper);Box(sx+sw-2,sy+sh-16,4,18,Paper);

            string[] titles={
                "快速开战 · 一键进局",
                "出击配置 · 模式 / 地图 / 选枪",
                "闯关模式 · 5 关公平突围",
                "联机对战 · 局域网 / 房间码",
                "游戏设置 · 画面 / 武器库 / 涂装与倍镜",
                "准备就绪 · 局内键位速览"
            };
            string[][] notes={
                new[]{"点这里按当前配置直接开始练习（默认 3 个机器人，12 杀获胜）。","阵亡重生与组队开局倒计时里，可用滚轮或 1-5 随时更换主武器。"},
                new[]{"在这里切换 5 张战场地图、自由大乱斗或团队对抗、机器人人数与难度。","底部可直接挑选首发主枪，设置会自动保存并在下次开战生效。"},
                new[]{"5 张地图按序挑战并记录星级评价，适合熟悉每张图的点位与掩体。","所有 AI 与人类 100% 同伤害、同弹道、同移速、同视野。"},
                new[]{"支持局域网直连（TCP 27941），也内置 6 位跨网房间码自动穿透。","和朋友联机无需安装额外软件，发房间码即可加入同一战场。"},
                new[]{"灵敏度、帧率、准星颜色与色觉辅助都在这里微调，支持实时预览。","武器库支持 8 款涂装与 1×/2×/4×/8× 实体倍镜自定义，并可 360° 检视。"},
                new[]{"WASD 移动 · Shift 冲刺 · Ctrl 下蹲 · 空格跳跃 · Tab 战绩 · Esc 暂停。","左键开火 · 右键开镜 · R 换弹 · F 检视甩刀 · 1-4 切装。"}
            };

            float cardW=Mathf.Min(540f,W-(menuLeft+menuW+72f));
            float cardH=s==5?306f:234f;
            float cardX=menuLeft+menuW+42f;
            if(cardW<360f){cardW=Mathf.Min(520f,W-48f);cardX=(W-cardW)*.5f;}
            float cardY=Mathf.Clamp(sy+sh*.5f-cardH*.5f,48f,H-cardH-48f);
            if(cardX>sx+sw+12f){
                float midY=Mathf.Clamp(sy+sh*.5f,cardY+32f,cardY+cardH-32f);
                Line(new Vector2(sx+sw+3f,sy+sh*.5f),new Vector2(cardX,midY),2.6f,rim);
                Box(cardX-5,midY-5,10,10,Acid);
            }
            Box(cardX,cardY,cardW,cardH,A(Ink,.96f));
            Box(cardX,cardY,cardW,4,Acid);
            Box(cardX,cardY+cardH-1,cardW,1,A(Acid,.4f));
            Box(cardX,cardY,1,cardH,A(Acid,.4f));
            Box(cardX+cardW-1,cardY,1,cardH,A(Acid,.4f));

            Txt("第一次起飞   ·   引导 "+(s+1)+" / 6",cardX+24,cardY+14,cardW-156,28,15,Acid,0,1);
            // Progress bar
            Box(cardX+24,cardY+48,cardW-48,4,A(Paper,.14f));
            Box(cardX+24,cardY+48,(cardW-48)*((s+1)/6f),4,Acid);
            // Skip button (always available)
            var skipRect=new Rect(cardX+cardW-126,cardY+12,104,30);
            bool skipOver=skipRect.Contains(ActivePointerGuiPos());
            Box(skipRect.x,skipRect.y,skipRect.width,skipRect.height,skipOver?A(Paper,.22f):A(Paper,.09f));
            Txt("跳过引导",skipRect.x,skipRect.y,skipRect.width,skipRect.height,13,skipOver?Acid:Muted,1,1);
            if(MenuRectClicked(skipRect)){
                sound.Cue("click");CompleteFirstRun(false);return;
            }

            Txt(titles[s],cardX+24,cardY+64,cardW-48,36,23,Paper,0,1);
            Txt(notes[s][0],cardX+24,cardY+108,cardW-48,28,15,Paper);
            Txt(notes[s][1],cardX+24,cardY+138,cardW-48,28,15,Muted);

            if(s==5){
                float by=cardY+184;
                float bw=(cardW-60f)*.5f;
                if(Button("开始练习","默认 3 个机器人",cardX+24,by,bw,54,true)){CompleteFirstRun(true);return;}
                if(Button("完整操作指南","查看全部按键",cardX+36+bw,by,bw,54)){CompleteFirstRun(false);panel=Panel.Controls;return;}
                Txt("点击屏幕任意位置进入大厅   ·   Enter 开始练习   ·   Esc 跳过",cardX+24,cardY+cardH-36,cardW-48,24,13,Ice,0,1);
            }else{
                Txt("点击屏幕任意位置进入下一步   ·   空格 / Enter 下一步   ·   Esc 跳过",cardX+24,cardY+cardH-40,cardW-48,26,14,A(Acid,.85f+.15f*pulse),0,1);
            }

            // Click anywhere on screen advances to the next step (no need to click the highlighted button).
            if(MenuAnyClicked()){
                sound.Cue("click");
                if(firstRunStep<5)firstRunStep++;
                else CompleteFirstRun(false);
            }
        }
        static readonly string[] Pages={"操作","画面","瞄准","辅助","武器库","音频"};
        bool CompactMenu => MenuLayout.IsCompact(Screen.width,Screen.height);
        void DrawArmoryViewport(float x,float y,float w,float h)
        {
            if(w<220 || h<200)return;
            int pw=page==4?armoryWeapon:(me!=null?me.gun:armoryWeapon);
            var rect=new Rect(x,y,w,h);
            var resetRect=new Rect(x+w-128,y+12,114,38);
            var ev=Event.current;
            if(rect.Contains(ev.mousePosition) && !resetRect.Contains(ev.mousePosition)){
                if(ev.type==EventType.MouseDown && ev.button==0){
                    if(ev.clickCount>=2){previewYaw=-32f;previewPitch=6f;previewZoom=0f;}
                    else{previewDragging=true;previewDragPos=ev.mousePosition;}
                    ev.Use();
#if UNITY_ANDROID || UNITY_IOS
                    menuTouchDown=false;menuTouchConsumed=true;
#endif
                }else if(ev.type==EventType.ScrollWheel){
                    previewZoom=Mathf.Clamp(previewZoom-ev.delta.y*.035f,-.20f,.26f);
                    ev.Use();
                }
            }
            if(previewDragging){
                if(ev.type==EventType.MouseDrag){
                    var d=ev.mousePosition-previewDragPos;
                    previewDragPos=ev.mousePosition;
                    previewYaw=Mathf.Repeat(previewYaw-d.x*.48f,360f);
                    previewPitch=Mathf.Clamp(previewPitch+d.y*.38f,-42f,42f);
                    ev.Use();
                }else if(ev.type==EventType.MouseUp || ev.type==EventType.Ignore){
                    previewDragging=false;
                }
            }
#if UNITY_ANDROID || UNITY_IOS
            if(ev.type==EventType.Repaint){
                if(menuTouchDown && !menuTouchConsumed && rect.Contains(menuTouchGuiPos) && !resetRect.Contains(menuTouchGuiPos)){
                    previewDragging=true;previewDragPos=menuTouchGuiPos;menuTouchDown=false;menuTouchConsumed=true;
                }else if(previewDragging){
                    if(menuTouchHeld){
                        var d=menuTouchGuiPos-previewDragPos;
                        previewDragPos=menuTouchGuiPos;
                        previewYaw=Mathf.Repeat(previewYaw-d.x*.48f,360f);
                        previewPitch=Mathf.Clamp(previewPitch+d.y*.38f,-42f,42f);
                    }else{
                        previewDragging=false;
                    }
                }
            }
#endif
            // Subtle frame border so the live 3D weapon camera shines unobstructed in the center.
            Box(x,y,w,3,Acid);
            Box(x,y,w,64,A(Ink,.72f));
            Box(x,y+h-114,w,114,A(Ink,.80f));
            Box(x,y,2,h,A(Paper,.14f));
            Box(x+w-2,y,2,h,A(Paper,.14f));
            string primaryTag=IsPrimary(pw)&&pw==preferredPrimary?"   [当前主枪]":"";
            Txt(Models[pw]+"   ·   "+Classes[pw]+primaryTag,x+18,y+8,w-150,28,22,Paper,0,2);
            Txt("涂装："+WeaponSkinLabelOf(pw)+"   |   倍镜："+WeaponOpticLabelOf(pw),x+18,y+36,w-140,22,14,Ice,0,1);
            if(Button("重置视角","",x+w-128,y+12,114,38)){previewYaw=-32f;previewPitch=6f;previewZoom=0f;}
            DrawArmoryStatBars(pw,x+18,y+h-106,w-36);
            string stats=IsMelee(pw)
                ?"伤害：轻击 50  ·  重击 75  ·  背刺 120   |   持刀移速 +10%"
                :IsGrenade(pw)
                ?"破片伤害：中心 105 · 半径 6.5m · 2.0s 引信   |   0 友伤 · 击杀 +1 颗"
                :pw==WeaponSniper
                ?"穿甲穿透：一枪贯通直线全部敌人  |  头 "+ZoneDamage(pw,HitZone.Head)+" · 胸 "+ZoneDamage(pw,HitZone.Chest)+" · 四肢 "+ZoneDamage(pw,HitZone.Limbs)
                :"部位伤害：头 "+ZoneDamage(pw,HitZone.Head)+"  ·  胸 "+ZoneDamage(pw,HitZone.Chest)+"  ·  腹 "+ZoneDamage(pw,HitZone.Abdomen)+"  ·  大腿 "+ZoneDamage(pw,HitZone.Thigh)+"  ·  四肢 "+ZoneDamage(pw,HitZone.Limbs);
            Txt(stats,x+18,y+h-60,w-36,24,14,Acid,0,1);
            Txt("按住左键 360° 旋转预览  ·  滚轮缩放  ·  双击复位",x+18,y+h-32,w-36,24,13,Muted,0,1);
        }
        static readonly float[,] ArmoryStats={
            {.66f,.72f,.74f,.72f}, // 0 AX-30
            {.86f,.28f,.28f,.78f}, // 1 SG-7
            {.54f,.94f,.46f,.90f}, // 2 VX-45
            {.82f,.42f,.88f,.66f}, // 3 MR-12
            {1.0f,.18f,1.0f,.54f}, // 4 SR-9
            {.60f,.58f,.54f,.94f}, // 5 P-19
            {.74f,.52f,.12f,1.0f}, // 6 BF-1
            {.90f,.22f,.36f,.92f}  // 7 HE-1
        };
        static readonly string[] ArmoryStatNames={"伤害","射速","有效射程","机动"};
        void DrawArmoryStatBars(int weapon,float x,float y,float w)
        {
            int idx=Mathf.Clamp(weapon,0,Weapons-1);
            float gap=12f, colW=(w-gap*3f)*.25f;
            for(int i=0;i<4;i++){
                float cx=x+i*(colW+gap);
                float v=ArmoryStats[idx,i];
                Txt(ArmoryStatNames[i],cx,y,colW-34f,18,12,Muted,0,1);
                Txt(Mathf.RoundToInt(v*100).ToString(),cx+colW-34f,y,34f,18,12,Paper,2,1);
                Box(cx,y+21f,colW,6f,A(Paper,.14f));
                Box(cx,y+21f,colW*v,6f,i==0?Acid:i==2?Ice:Paper);
            }
        }
        float Options(float x,float y,float w,bool compact)
        {
            int tabCount=Pages.Length;
            float cell=(w-(tabCount-1)*5f)/tabCount;
            for(int i=0;i<tabCount;i++){
                var area=new Rect(x+(cell+5f)*i,y,cell,MenuLayout.TabBarHeight);
                bool over=area.Contains(ActivePointerGuiPos());
                bool chosen=page==i;
                Box(area.x,y,cell,MenuLayout.TabBarHeight,chosen?Acid:A(Paper,over?.21f:.095f));
                Txt(Pages[i],area.x,y,cell,MenuLayout.TabBarHeight,15,chosen?Ink:Paper,1,1);
                if(MenuRectClicked(area)){
                    page=i;sound.Cue("click");Save();
                }
            }
            float cy=y+MenuLayout.TabContentOffset;
            float rowH=MenuLayout.RowHeight(compact);
            if(page==0){
                float step=MenuLayout.SliderStep(compact,0);
                Slider("鼠标灵敏度",x,cy,w,ref sensitivity,.025f,.30f,(sensitivity*100).ToString("0.0"));
                Slider("主音量",x,cy+step,w,ref volume,0,1,audioMuted==1?"已静音":Percent(volume));
                ApplyAudioSettings();
                float rH=compact?40f:44f;
                float modeY=cy+step*2f+4f;
                if(Stepper("对战模式",ModeNames[Mathf.Clamp(preferredMode,0,1)],ref preferredMode,0,1,x,modeY,w,rH,true))Save();
                float botsY=modeY+rH+5f;
                Stepper("练习对手",practiceBots+" 人",ref practiceBots,1,7,x,botsY,w,rH);
                float diffY=botsY+rH+5f;
                Stepper("对手强度",DifficultyNames[Mathf.Clamp(difficulty,0,MaxDifficulty)],ref difficulty,0,MaxDifficulty,x,diffY,w,rH);
                float nextY=diffY+rH+5f;
                if(preferredMode==1){
                    if(Stepper("默认阵营",TeamChoiceNames[Mathf.Clamp(teamChoice,0,2)],ref teamChoice,0,2,x,nextY,w,rH,true))Save();
                    nextY+=rH+5f;
                    if(Stepper("团队目标",tdmGoal+" 击杀",ref tdmGoal,15,50,x,nextY,w,rH))Save();
                    nextY+=rH+5f;
                }else{
                    if(Stepper("大乱斗装备",FfaEquipNames[Mathf.Clamp(ffaPrimaryOnly,0,1)],ref ffaPrimaryOnly,0,1,x,nextY,w,rH,true))Save();
                    nextY+=rH+5f;
                    if(Stepper("大乱斗换枪",FfaSwitchNames[Mathf.Clamp(ffaFreeSwitch,0,1)],ref ffaFreeSwitch,0,1,x,nextY,w,rH,true))Save();
                    nextY+=rH+5f;
                }
                float noteY=nextY+2f;
                Txt("对手、模式与规则设置在下一次开战时生效",x,noteY,w,22,14,Muted);
                float rebindY=noteY+24f;
                float halfBtn=(w-8f)*.5f;
                if(Button("自定义键位","键鼠重设",x,rebindY,halfBtn,42)){panel=Panel.Controls;rebindMode=true;}
                if(Button("重播新手引导","高亮导览",x+halfBtn+8f,rebindY,halfBtn,42)){ReplayFirstRun();return MenuLayout.SettingsContentEnd(y,page,compact,true,true);}
            }else if(page==1){
                int prev=preset, old=limit, hud=monitor;
                Stepper("渲染质量",Presets[preset],ref preset,0,2,x,cy,w,rowH);
                string info=preset==0?"85% 预设     ·     2× MSAA     ·     近景阴影":
                    preset==1?"原生预设     ·     4× MSAA     ·     标准阴影":
                    "原生预设     ·     4× MSAA     ·     精细阴影";
                float infoY=cy+rowH+4f;
                Txt(info,x,infoY,w,22,15,Muted);
                float limitY=infoY+26f;
                Stepper("帧率模式",Limits[limit],ref limit,0,Limits.Length-1,x,limitY,w,rowH);
                float resY=limitY+rowH+4f;
                Txt($"{Screen.width} × {Screen.height}      /      {Screen.currentResolution.refreshRateRatio.value:0} Hz      /      ALT + ENTER  全屏",x,resY,w,22,15,Muted);
                float statsY=resY+26f;
                Stepper("性能统计    F3",monitor==0?"关闭":"开启",ref monitor,0,1,x,statsY,w,rowH);
                if(prev!=preset)ApplyPreset();
                if(old!=limit)SetPacing();
                if(prev!=preset || old!=limit || hud!=monitor){ClearStats();Save();}
                float scaleY=statsY+rowH+8f;
                Slider("分辨率缩放",x,scaleY,w,ref renderScalePercent,70,100,RenderScaleLabel);
                ApplyAccessibilityVideo();
                float fullY=scaleY+60f;
                float fullH=compact?42f:46f;
                if(Button(Screen.fullScreen?"切回窗口":"无边框全屏","F11",x,fullY,w,fullH))SetScreenMode(!Screen.fullScreen);
                Txt("缩放只影响渲染内部像素，窗口大小保持不变。",x,fullY+fullH+4f,w,22,15,Muted);
            }else if(page==2){
                float step=MenuLayout.SliderStep(compact,2);
                Slider("开镜灵敏度",x,cy,w,ref adsMultiplier,.25f,1.2f,Percent(adsMultiplier));
                Slider("垂直视野",x,cy+step,w,ref baseFov,58,85,Mathf.RoundToInt(baseFov)+"°");
                Slider("开镜视野缩小",x,cy+step*2f,w,ref zoomAmount,0,22,Mathf.RoundToInt(zoomAmount)+"°");
                Slider("枪身晃动",x,cy+step*3f,w,ref weaponMotion,0,1,Percent(weaponMotion));
                Slider("枪焰与受击亮度",x,cy+step*4f,w,ref flashLevel,0,1,Percent(flashLevel));
                float sniperY=cy+step*5f;
                float sniperH=compact?30f:30f;
                if(Stepper("狙击开火模式",SniperModeNames[Mathf.Clamp(sniperFireMode,0,1)],ref sniperFireMode,0,1,x,sniperY,w,sniperH,true))Save();
                float crouchY=sniperY+sniperH+3f;
                if(Stepper("下蹲操作模式",CrouchModeNames[Mathf.Clamp(crouchMode,0,1)],ref crouchMode,0,1,x,crouchY,w,sniperH,true))Save();
                float vmY=crouchY+sniperH+3f;
                if(Stepper("持枪视野",ViewmodelStyleLabel,ref viewmodelStyle,0,ViewmodelStyleNames.Length-1,x,vmY,w,sniperH,true))Save();
                float actionY=vmY+sniperH+4f;
                float actionH=compact?30f:30f;
                if(Button("极简动态","关闭缩放/晃动/枪焰 · 枪镜见武器库",x,actionY,w,actionH)){
                    zoomAmount=weaponMotion=flashLevel=0;
                    Save();
                }
                ApplyComfort();
            }else if(page==3){
                Slider("准星大小",x,cy,w,ref crosshairSize,.65f,1.8f,Percent(crosshairSize));
                float colorY=cy+56f;
                Stepper("准星颜色",CrosshairColorLabel,ref crosshairColor,0,CrosshairColors.Length-1,x,colorY,w,rowH);
                float visionY=colorY+rowH+6f;
                if(Stepper("色觉辅助",VisionModeLabel,ref visionMode,0,VisionModes.Length-1,x,visionY,w,rowH)){
                    RefreshTeamVisuals();
                    Save();
                }
                float skinY=visionY+rowH+6f;
                if(Stepper("全局涂装",WeaponSkinLabel,ref weaponSkinIndex,0,WeaponSkinKeys.Length-1,x,skinY,w,rowH,true)){
                    SetAllWeaponSkins(weaponSkinIndex);
                    Save();
                }
                float boxY=skinY+rowH+8f;
                float boxH=compact?76f:86f;
                DrawCrosshairPreview(x,boxY,w,boxH);
                float resetY=boxY+boxH+8f;
                float resetH=compact?42f:44f;
                if(Button("恢复辅助默认","重置准星与色觉",x,resetY,w,resetH)){
                    crosshairSize=1;crosshairColor=0;visionMode=0;RefreshTeamVisuals();Save();
                }
            }else if(page==4){
                float rH=compact?40f:44f;
                if(Stepper("当前枪械",Models[armoryWeapon],ref armoryWeapon,0,Weapons-1,x,cy,w,rH,true)){
                    ApplyWeaponSkin();
                }
                float stripY=cy+rH+6f;
                float stripH=compact?28f:32f;
                float sw=(w-(Weapons-1)*4f)/Weapons;
                for(int i=0;i<Weapons;i++){
                    var sr=new Rect(x+(sw+4f)*i,stripY,sw,stripH);
                    bool sOver=sr.Contains(ActivePointerGuiPos());
                    bool sSel=armoryWeapon==i;
                    Box(sr.x,sr.y,sw,stripH,sSel?Acid:A(Paper,sOver?.22f:.09f));
                    if(IsPrimary(i)&&i==preferredPrimary)Box(sr.x,sr.y+stripH-3f,sw,3f,sSel?Ink:Ice);
                    Txt(Models[i],sr.x,sr.y,sw,stripH,11,sSel?Ink:Paper,1,1);
                    if(MenuRectClicked(sr)){
                        armoryWeapon=i;ApplyWeaponSkin();sound.Cue("click");
                    }
                }
                float skinY=stripY+stripH+8f;
                int sIdx=WeaponSkinOf(armoryWeapon);
                if(Stepper("该装备涂装",WeaponSkinLabelOf(armoryWeapon),ref sIdx,0,WeaponSkinKeys.Length-1,x,skinY,w,rH,true)){
                    weaponSkins[armoryWeapon]=sIdx;
                    ApplyWeaponSkin();
                    Save();
                }
                float opticY=skinY+rH+6f;
                if(IsMelee(armoryWeapon)||IsGrenade(armoryWeapon)||armoryWeapon==WeaponPistol){
                    Box(x,opticY,w,rH,A(Paper,.06f));
                    Txt("倍镜选择",x+18,opticY,w-180,rH,18,Muted,0,1);
                    Txt(WeaponOpticLabelOf(armoryWeapon),x+w-164,opticY,146,rH,16,Muted,1,1);
                }else{
                    int oIdx=WeaponOpticOf(armoryWeapon);
                    if(Stepper("倍镜选择",WeaponOpticLabelOf(armoryWeapon),ref oIdx,0,FeelSpring.OpticNames.Length-1,x,opticY,w,rH,true)){
                        weaponOptics[armoryWeapon]=oIdx;
                        Save();
                    }
                }
                float applyY=opticY+rH+8f;
                float btnH=compact?36f:40f;
                if(IsPrimary(armoryWeapon)){
                    bool isMain=preferredPrimary==armoryWeapon;
                    if(Button(isMain?"已设为出战主枪":"设为出战主枪",isMain?"下次重生生效":"1号槽锁定",x,applyY,w,btnH,isMain)){
                        preferredPrimary=armoryWeapon;
                        Save();
                    }
                }else{
                    if(Button("涂装应用到全部装备","同步 8 件装备",x,applyY,w,btnH)){
                        SetAllWeaponSkins(WeaponSkinOf(armoryWeapon));
                        Save();
                    }
                }
                float resetY=applyY+btnH+6f;
                if(Button("恢复该武器默认","默认涂装与默认倍镜",x,resetY,w,btnH)){
                    weaponSkins[armoryWeapon]=0;
                    weaponOptics[armoryWeapon]=0;
                    ApplyWeaponSkin();
                    Save();
                }
                float noteY=resetY+btnH+6f;
                Txt("默认沿用上次主枪（当前："+Models[preferredPrimary]+"），阵亡 2.5s 可按 1-5 更换。",x,noteY,w,24,14,Ice);
            }else{
                float step=compact?47f:49f;
                Slider("主音量",x,cy,w,ref volume,0,1,audioMuted==1?"已静音":Percent(volume));
                Slider("背景音乐",x,cy+step,w,ref musicVolume,0,1,Percent(musicVolume));
                Slider("枪械与战斗音效",x,cy+step*2f,w,ref sfxVolume,0,1,Percent(sfxVolume));
                Slider("环境风声与脚步",x,cy+step*3f,w,ref ambientVolume,0,1,Percent(ambientVolume));
                Slider("命中与提示音",x,cy+step*4f,w,ref cueVolume,0,1,Percent(cueVolume));
                float modeY=cy+step*5f;
                float rH=compact?36f:40f;
                if(Stepper("局内背景音乐",CombatMusicNames[Mathf.Clamp(combatMusic,0,1)],ref combatMusic,0,1,x,modeY,w,rH,true))Save();
                float profY=modeY+rH+4f;
                if(Stepper("音效混音风格",AudioProfileNames[Mathf.Clamp(audioProfile,0,AudioProfileNames.Length-1)],ref audioProfile,0,AudioProfileNames.Length-1,x,profY,w,rH,true))Save();
                ApplyAudioSettings();
                float actY=profY+rH+6f;
                float actH=compact?36f:40f;
                float thirdW=(w-12f)/3f;
                if(Button(audioMuted==1?"恢复声音":"一键静音","",x,actY,thirdW,actH,audioMuted==1)){
                    audioMuted=audioMuted==1?0:1;ApplyAudioSettings();Save();
                }
                if(Button("试听音效","",x+thirdW+6f,actY,thirdW,actH)){
                    if(audioMuted==1){audioMuted=0;ApplyAudioSettings();}
                    sound?.PreviewAudio();
                }
                if(Button("恢复默认","",x+(thirdW+6f)*2f,actY,thirdW,actH)){
                    volume=.85f;musicVolume=.85f;sfxVolume=1f;ambientVolume=.85f;cueVolume=1f;combatMusic=0;audioProfile=0;audioMuted=0;
                    ApplyAudioSettings();Save();
                }
                Txt("支持分轨实时调节；“竞技脚步优先”会增强脚步并压低环境风声。",x,actY+actH+4f,w,20,13,Ice,0,1);
            }
            return MenuLayout.SettingsContentEnd(y,page,compact,true,true);
        }
        void DrawCrosshairPreview(float x,float y,float w,float h)
        {
            float half=w*.5f;
            Box(x,y,half,h,new Color32(16,26,36,242));
            Box(x+half,y,w-half,h,new Color32(148,164,176,232));
            Box(x,y,w,2,A(Acid,.75f));
            Box(x+half-1,y,2,h,A(Ink,.55f));
            Color tint=CrosshairTint;
            // 左半：暗部背景腰射准星（与局内 Visor.cs 一致）
            float lx=x+half*.5f, cy=y+h*.54f;
            float gap=HudSizing.MinimumPixels(6f*crosshairSize,scale,4f);
            float len=HudSizing.MinimumPixels(8f*crosshairSize,scale,6f);
            float outW=HudSizing.MinimumPixels(4f*crosshairSize,scale,2f);
            float inW=HudSizing.MinimumPixels(2f*crosshairSize,scale,1f);
            for(int k=0;k<4;k++){
                Vector2 dir=k==0?Vector2.left:k==1?Vector2.right:k==2?Vector2.up:Vector2.down;
                var a=new Vector2(lx,cy)+dir*gap;var b=a+dir*len;
                Line(a,b,outW,A(Ink,.82f));Line(a,b,inW,tint);
            }
            float dot=HudSizing.MinimumPixels(5f*crosshairSize,scale,2f);
            float innerDot=HudSizing.MinimumPixels(3f*crosshairSize,scale,1f);
            Box(lx-dot*.5f,cy-dot*.5f,dot,dot,A(Ink,.82f));
            Box(lx-innerDot*.5f,cy-innerDot*.5f,innerDot,innerDot,tint);
            // 右半：亮部背景开镜准星（与局内 ADS 收束状态一致）
            float rx=x+half+(w-half)*.5f;
            float aGap=HudSizing.MinimumPixels(3.5f*crosshairSize,scale,3f);
            float aLen=HudSizing.MinimumPixels(5f*crosshairSize,scale,4f);
            float aW=HudSizing.MinimumPixels(2.2f*crosshairSize,scale,1.5f);
            float aDot=HudSizing.MinimumPixels(4f*crosshairSize,scale,2f);
            Color adsTint=A(tint,.96f);
            Line(new Vector2(rx-aGap-aLen,cy),new Vector2(rx-aGap,cy),aW,adsTint);
            Line(new Vector2(rx+aGap,cy),new Vector2(rx+aGap+aLen,cy),aW,adsTint);
            Line(new Vector2(rx,cy-aGap-aLen),new Vector2(rx,cy-aGap),aW,adsTint);
            Line(new Vector2(rx,cy+aGap),new Vector2(rx,cy+aGap+aLen),aW,adsTint);
            Box(rx-aDot*.5f,cy-aDot*.5f,aDot,aDot,adsTint);
            Txt("腰射 · 暗部",x+10,y+4,half-14,18,12,Muted,0,1);
            Txt("开镜 · 亮部",x+half+10,y+4,w-half-14,18,12,Ink,0,1);
        }
        void DrawPrimaryPickerStrip(float x,float y,float w,float h)
        {
            float sw=(w-(PrimaryCount-1)*4f)/PrimaryCount;
            for(int i=0;i<PrimaryCount;i++){
                var sr=new Rect(x+(sw+4f)*i,y,sw,h);
                bool over=sr.Contains(ActivePointerGuiPos());
                bool sel=preferredPrimary==i;
                Box(sr.x,sr.y,sw,h,sel?Acid:A(Paper,over?.22f:.10f));
                if(sel)Box(sr.x,sr.y,sw,3f,Ink);
                Txt(Models[i],sr.x,sr.y,sw,h,13,sel?Ink:Paper,1,1);
                if(MenuRectClicked(sr)){
                    preferredPrimary=i;armoryWeapon=i;Save();sound.Cue("click");
                }
            }
        }
        static string Percent(float value)=>Mathf.RoundToInt(value*100)+"%";
        void Menu(bool overlay)
        {
            bool onboarding=firstRunIntro && !testing && !overlay && panel==Panel.Main;
            bool compact=CompactMenu;
            bool armorySide=panel==Panel.Settings && (page==3 || page==4);
            float margin=Mathf.Max(58,W*.067f);
            float w=414;
            float left=margin;
            float y=H*.5f-308;
            if(!armorySide)Box(0,0,W,H,Color.white,fade);
            else Box(0,0,left+w+34,H,A(Ink,.86f));
            if(overlay && !armorySide)Box(0,0,W,H,A(Ink,.47f));
            float top=H*.5f-385;
            Logo(margin+4,top+7,.69f);
            Txt("SKYBREAK    /    "+Sectors[stage].Substring(Sectors[stage].Length-2),margin+57,top-4,290,42,18,Paper,0,2);
            if(armorySide)DrawArmoryViewport(left+w+54,top+52,W-(left+w+54)-margin,H-(top+52)-88);
            if(!overlay){
                Box(W-256,top-3,181,41,A(Ink,.76f));
                Box(W-238,top+13,8,8,preferredMode==1?TeamColor(0):Acid);
                Txt(ModeNames[Mathf.Clamp(preferredMode,0,1)],W-222,top-3,139,41,14,Paper,1,1);
            }
            float obHeroY=0,obHeroH=0,obRowStart=0,obBtnH=0,obStep=0;
            if(panel==Panel.Main&&!overlay){
                Txt("SKYBREAK",left-8,y-10,744,116,88,Paper,0,3);
                Box(left+4,y+112,53,5,Acid);
                Txt("断   空",left+74,y+92,160,44,24,Paper,0,1);
                Txt(Maps[stage]+"   /   "+ModeNames[Mathf.Clamp(preferredMode,0,1)],left+186,y+97,320,36,15,Muted);
                float m=y+(compact?168:178);
                string playHint=Maps[stage]+" · "+Models[preferredPrimary];
                float heroH=compact?56:66;
                bool allow=!onboarding;
                if(Button("快速开战",playHint,left,m,w,heroH,true,allow)){Begin(false);return;}
                float row=m+heroH+(compact?10:14);
                float btnH=compact?44:52, step=compact?52:62;
                obHeroY=m;obHeroH=heroH;obRowStart=row;obBtnH=btnH;obStep=step;
                if(Button("出击配置","模式 · 地图 · 选枪",left,row,w,btnH,false,allow))panel=Panel.Maps; row+=step;
                if(Button("闯关模式","5 关突围 · "+Campaign.UnlockedCount+"/5",left,row,w,btnH,false,allow))panel=Panel.Campaign; row+=step;
                if(Button("联机对战","创建 / 加入房间",left,row,w,btnH,false,allow))panel=Panel.Room; row+=step;
                if(Button("游戏设置","画面 · 武器库 · 键位",left,row,w,btnH,false,allow))panel=Panel.Settings; row+=step;
                if(Button("退出游戏","返回桌面",left,row,w,btnH,false,allow)){Save();Application.Quit();}
            }else if(panel==Panel.Main){
                Txt("暂停菜单",left,y+31,w,86,52,Paper,0,1);
                Txt(hosting||client?"联机对局仍在进行":"已暂停单人对局",left,y+129,w,36,19,Muted);
                if(compact){
                    float row=y+170;
                    if(Button("继续战斗","ESC",left,row,w,58,true))Pause(false); row+=66;
                    if(Button("游戏设置","画面与辅助",left,row,w,48))panel=Panel.Settings; row+=56;
                    if(Button("操作指南","键鼠与胜负",left,row,w,48))panel=Panel.Controls; row+=56;
                    if(Button(hosting?"关闭房间":"返回大厅",hosting?"结束联机":"离开本局",left,row,w,48))Home();
                }else{
                    if(Button("继续战斗","ESC",left,y+215,w,72,true))Pause(false);
                    if(Button("游戏设置","画面与辅助",left,y+302,w,60))panel=Panel.Settings;
                    if(Button("操作指南","键鼠与胜负",left,y+373,w,60))panel=Panel.Controls;
                    if(Button(hosting?"关闭房间":"返回大厅",hosting?"结束联机":"离开本局",left,y+473,w,60))Home();
                }
            }else {
                string title=panel==Panel.Campaign?"断空突围":panel==Panel.Maps?"出击配置":(panel==Panel.Room||panel==Panel.Join)?"联机对战":panel==Panel.Controls?"操作指南":"游戏设置";
                Txt(title,left,y+5,w+100,82,48,Paper,0,1);Box(left,y+99,52,4,Acid);
                y+=MenuLayout.PanelTopOffset(compact);
                float contentEnd=y;
                if(panel==Panel.Campaign){
                    float step=compact?44f:62f;
                    float cardH=compact?40f:54f;
                    int unlocked=Campaign.UnlockedCount;
                    for(int i=0;i<Campaign.Stages.Length;i++){
                        var st=Campaign.Stages[i];
                        bool open=i<unlocked;
                        int stars=Campaign.StarsOf(i);
                        string badge=open?(new string('★',stars)+new string('☆',3-stars)):"未解锁";
                        if(Button(st.title,badge,left,y+i*step,w+140,cardH,open&&i==unlocked-1)){
                            if(open){BeginCampaign(i);return;}
                            notice="请先通关第 "+i+" 关以解锁本关卡。";
                        }
                    }
                    float noteY=y+(Campaign.Stages.Length-1)*step+cardH+6f;
                    Txt("100% 公平规则：与人类同伤害、同弹道、同移速、同视野。",left,noteY,w+200,22,14,Muted);
                    contentEnd=MenuLayout.CampaignContentEnd(y,Campaign.Stages.Length,compact);
                }
                if(panel==Panel.Maps){
                    float rH=compact?34f:40f;
                    float gap=compact?4f:5f;
                    float curY=y;
                    int prevMap=choice;
                    if(Stepper("战场地图",Maps[choice],ref choice,0,StageCount-1,left,curY,w,rH,true) || prevMap!=choice)Save();
                    curY+=rH+gap;
                    if(Stepper("对战模式",ModeNames[Mathf.Clamp(preferredMode,0,1)],ref preferredMode,0,1,left,curY,w,rH,true))Save();
                    curY+=rH+gap;
                    if(preferredMode==1){
                        if(Stepper("默认阵营",TeamChoiceNames[Mathf.Clamp(teamChoice,0,2)],ref teamChoice,0,2,left,curY,w,rH,true))Save();
                        curY+=rH+gap;
                        if(Stepper("团队目标",tdmGoal+" 击杀",ref tdmGoal,15,50,left,curY,w,rH))Save();
                        curY+=rH+gap;
                    }else{
                        if(Stepper("大乱斗装备",FfaEquipNames[Mathf.Clamp(ffaPrimaryOnly,0,1)],ref ffaPrimaryOnly,0,1,left,curY,w,rH,true))Save();
                        curY+=rH+gap;
                        if(Stepper("大乱斗换枪",FfaSwitchNames[Mathf.Clamp(ffaFreeSwitch,0,1)],ref ffaFreeSwitch,0,1,left,curY,w,rH,true))Save();
                        curY+=rH+gap;
                    }
                    if(Stepper("练习对手",practiceBots+" 人",ref practiceBots,1,7,left,curY,w,rH))Save();
                    curY+=rH+gap;
                    if(Stepper("对手强度",DifficultyNames[Mathf.Clamp(difficulty,0,MaxDifficulty)],ref difficulty,0,MaxDifficulty,left,curY,w,rH))Save();
                    curY+=rH+gap+4f;
                    Txt("首发主武器（默认沿用上把："+Models[preferredPrimary]+"）",left,curY,w,20,13,Ice,0,1);
                    DrawPrimaryPickerStrip(left,curY+22f,w,compact?28f:32f);
                    float playY=curY+(compact?56f:62f);
                    float playH=compact?46f:54f;
                    if(Button("开始对局","ENTER",left,playY,w,playH,true)){Begin(false);return;}
                    contentEnd=playY+playH;
                }
                if(panel==Panel.Room || panel==Panel.Join){
                    EasyTierBridge.EnsureProbedInBackground();
                    float tabH=compact?34f:38f;
                    float halfTab=(w-6f)*.5f;
                    for(int t=0;t<2;t++){
                        var tr=new Rect(left+(halfTab+6f)*t,y,halfTab,tabH);
                        bool tOver=tr.Contains(ActivePointerGuiPos());
                        bool tSel=(t==0 && panel==Panel.Room) || (t==1 && panel==Panel.Join);
                        Box(tr.x,tr.y,halfTab,tabH,tSel?Acid:A(Paper,tOver?.21f:.095f));
                        Txt(t==0?"创建房间":"加入房间",tr.x,tr.y,halfTab,tabH,16,tSel?Ink:Paper,1,1);
                        if(MenuRectClicked(tr)){
                            panel=t==0?Panel.Room:Panel.Join;sound.Cue("click");
                        }
                    }
                    float ry=y+tabH+(compact?6f:8f);
                    if(panel==Panel.Room){
                        if(string.IsNullOrEmpty(easyTierRoomCode))easyTierRoomCode=EasyTierBridge.GenerateRoomCode();
                        float rowH=compact?30f:34f;
                        float rGap=compact?2f:3f;
                        playerName=Entry("你的代号（最多 12 个字符）",playerName,12,left,ry,w);
                        float modeY=ry+MenuLayout.EntryHeight+4f;
                        if(Stepper("对战模式",ModeNames[Mathf.Clamp(preferredMode,0,1)],ref preferredMode,0,1,left,modeY,w,rowH,true))Save();
                        float nextY=modeY+rowH+rGap;
                        if(preferredMode==1){
                            if(Stepper("房主阵营",TeamChoiceNames[Mathf.Clamp(teamChoice,0,2)],ref teamChoice,0,2,left,nextY,w,rowH,true))Save();
                            nextY+=rowH+rGap;
                            if(Stepper("团队目标",tdmGoal+" 击杀",ref tdmGoal,15,50,left,nextY,w,rowH))Save();
                            nextY+=rowH+rGap;
                        }else{
                            if(Stepper("大乱斗装备",FfaEquipNames[Mathf.Clamp(ffaPrimaryOnly,0,1)],ref ffaPrimaryOnly,0,1,left,nextY,w,rowH,true))Save();
                            nextY+=rowH+rGap;
                            if(Stepper("大乱斗换枪",FfaSwitchNames[Mathf.Clamp(ffaFreeSwitch,0,1)],ref ffaFreeSwitch,0,1,left,nextY,w,rowH,true))Save();
                            nextY+=rowH+rGap;
                        }
                        float botsY=nextY;
                        Stepper("机器人",botCount+" 人",ref botCount,0,7,left,botsY,w,rowH);
                        float diffY=botsY+rowH+rGap;
                        Stepper("对手强度",DifficultyNames[Mathf.Clamp(difficulty,0,MaxDifficulty)],ref difficulty,0,MaxDifficulty,left,diffY,w,rowH);
                        float stageY=diffY+rowH+rGap;
                        int previous=choice;
                        Stepper("战场",Maps[choice],ref choice,0,StageCount-1,left,stageY,w,rowH);
                        if(previous!=choice)Save();
                        float relayY=stageY+rowH+3f;
                        Txt("私有中继（选填，如 tcp://ip:11010，留空自动优选）",left,relayY,w+140,20,12,Muted,0,1);
                        GUI.backgroundColor=Paper;
                        string nextRelay=GUI.TextField(new Rect(left,relayY+20f,w,compact?28f:32f),customRelay,96,field);
                        GUI.backgroundColor=Color.white;
                        if(nextRelay!=customRelay){customRelay=nextRelay;EasyTierBridge.CustomRelay=customRelay;}
                        float ipY=relayY+(compact?50f:54f);
                        Txt("局域网 "+localAddress+"  |  "+EasyTierBridge.SelectedRelayLabel,left,ipY,w+320,22,13,Ice,0,1);
                        float startY=ipY+23f;
                        float startH=compact?42f:48f;
                        float halfW=w*0.485f;
                        if(Button("局域网开启","TCP 27941",left,startY,halfW,startH,false)) {Begin(true);return;}
                        if(Button("跨网房间码开启","内置 EasyTier · "+easyTierRoomCode,left+w-halfW,startY,halfW,startH,true)) {BeginEasyTierHost();return;}
                        contentEnd=startY+startH;
                    }else{
                        playerName=Entry("你的代号（最多 12 个字符）",playerName,12,left,ry,w);
                        float addrY=ry+MenuLayout.EntryHeight+(compact?8f:10f);
                        address=Entry("房主 IPv4 / 端口 / 6位跨网房间码",address,21,left,addrY,w);
                        float relayY=addrY+MenuLayout.EntryHeight+(compact?8f:10f);
                        Txt("私有中继（选填，如 tcp://ip:11010，留空自动优选）",left,relayY,w+140,20,12,Muted,0,1);
                        GUI.backgroundColor=Paper;
                        string nextRelay=GUI.TextField(new Rect(left,relayY+20f,w,compact?32f:36f),customRelay,96,field);
                        GUI.backgroundColor=Color.white;
                        if(nextRelay!=customRelay){customRelay=nextRelay;EasyTierBridge.CustomRelay=customRelay;}
                        Txt(EasyTierBridge.SelectedRelayLabel,left,relayY+(compact?54f:58f),w+220,20,13,Ice,0,1);
                        float pickY=relayY+(compact?76f:82f);
                        Txt("首发主武器（默认沿用上把）",left,pickY,w,20,13,Ice,0,1);
                        DrawPrimaryPickerStrip(left,pickY+22f,w,compact?28f:32f);
                        float joinY=pickY+(compact?54f:60f);
                        float joinH=compact?48f:56f;
                        if(Button("连接房间","局域网直连  ·  房间码自动内置穿透",left,joinY,w,joinH,true)){Join();return;}
                        contentEnd=joinY+joinH;
                    }
                }
                if(panel==Panel.Settings)contentEnd=Options(left,y,w,compact);
                if(panel==Panel.Controls){
                    float rowStep=compact?31f:35f;
                    if(rebindMode){
                        float btnH=compact?28f:32f;
                        for(int i=0;i<RebindCount;i++){
                            float row=y+rowStep*i;
                            Txt(RebindName(i),left,row,w*.48f,rowStep,16,Paper,0,1);
                            if(Button(RebindLabel(i),"",left+w*.49f,row,w*.51f,btnH,IsRebinding&&RebindLabel(i)=="按下新键位..."))BeginRebind(i);
                        }
                        float resetY=y+rowStep*RebindCount+8f;
                        if(Button("恢复默认键位","重置键鼠",left,resetY,w,40))ResetRebinds();
                        Txt("键盘和鼠标可重设，手柄保留标准布局。ESC 取消监听。",left,resetY+48f,w+120,24,15,Muted);
                        contentEnd=MenuLayout.ControlsContentEnd(y,RebindCount,true,compact);
                    }else{
                        string[] names={"移动     /     冲刺","跳跃     /     下蹲","开火     /     瞄准","换弹","战术配装","检视蝴蝶刀","查看战绩","暂停菜单","切换全屏","性能统计"};
                        string[] binds={"W A S D    /    SHIFT","SPACE    /    LEFT CTRL","鼠标左键   /   右键","R","1主枪 2手枪 3刀 4雷 / Q","F","TAB","ESC / 手柄 START","F11   /   ALT + ENTER","F3"};
                        for(int i=0;i<names.Length;i++){
                            float row=y+rowStep*i;
                            Txt(names[i],left,row,w,rowStep,16,Paper);
                            Txt(binds[i],left,row,w,rowStep,16,Acid,2,1);Box(left,row+rowStep-2,w,1,A(Paper,.14f));
                        }
                        if(Button("自定义键位","键鼠重设",left,y+rowStep*names.Length+10f,w,42))rebindMode=true;
                        contentEnd=MenuLayout.ControlsContentEnd(y,names.Length,false,compact);
                    }
                }
                float backH=MenuLayout.BackButtonHeight(compact);
                float backY=MenuLayout.ClampBackButtonY(contentEnd,H,compact,!string.IsNullOrEmpty(notice));
                if(Button("返回","ESC",left,backY,w,backH)){
                    Save();
                    CancelRebind();
                    rebindMode=false;
                    panel=Panel.Main;
                }
            }
            if(!string.IsNullOrEmpty(notice)){
                float noticeWidth=Mathf.Min(720,W-left-24);
                Box(left-4,H-110,noticeWidth+12,44,A(Ink,.94f));Txt(notice,left+10,H-110,noticeWidth,44,17,Rust,0,1);
            }
            Txt("SKYBREAK     /     "+Application.version,left,H-61,330,32,14,A(Paper,.7f),0,1);
            if(!overlay && !(panel==Panel.Settings && (page==3 || page==4))){
                float x=W-373;
                Box(x,H-153,300,97,A(Ink,.83f));Box(x,H-153,5,97,preferredMode==1?TeamColor(0):Acid);
                Txt(Sectors[stage],x+23,H-145,180,42,21,Paper,0,2);
                Txt(Maps[stage],x+180,H-142,96,40,17,Ice,2,1);
                Txt(preferredMode==1?("5 分钟      /      团队率先 "+tdmGoal+" 杀获胜"):"5 分钟      /      率先击杀 12 人获胜",x+24,H-105,267,35,16,Paper);
            }
            if(onboarding)FirstRunIntro(left,w,obHeroY,obHeroH,obRowStart,obBtnH,obStep);
        }
        void OnGUI()
        {
            if(view==null || actions==null || scenario=="detail" || track!=null && track.noUI)return;
            if(playing && !pause){
                EnsureUI();
#if UNITY_ANDROID || UNITY_IOS
                TouchControls.DrawHud(body);
#endif
                return;
            }
            EnsureUI();
            float safeX = 0f, safeY = 0f, safeW = Screen.width, safeH = Screen.height;
            if (Application.isMobilePlatform)
            {
                Rect safe = Screen.safeArea;
                if (safe.width > 1f && safe.height > 1f)
                {
                    safeX = safe.x;
                    safeY = Screen.height - safe.yMax;
                    safeW = safe.width;
                    safeH = safe.height;
                }
            }
            scale=Mathf.Max(.01f,Mathf.Min(safeW/1440f,safeH/900f));
            W=safeW/scale;H=safeH/scale;
#if UNITY_ANDROID || UNITY_IOS
            menuTouchGuiPos=new Vector2((menuTouchScreenPos.x-safeX)/scale,((Screen.height-menuTouchScreenPos.y)-safeY)/scale);
#endif
            var old=GUI.matrix;
            GUI.matrix=Matrix4x4.TRS(new Vector3(safeX,safeY,0f),Quaternion.identity,new Vector3(scale,scale,1));
            if(phase==Phase.Home || pause)Menu(pause);
            else if(phase==Phase.Connect){
                Box(0,0,W,H,A(Ink,.78f));Txt("正在连接  "+address,0,H*.5f-110,W,64,32,Paper,1,1);
                Txt("请确认房主已开启对局，超过 10 秒会自动返回大厅。",0,H*.5f-48,W,30,17,Muted,1);
                if(Button("取消连接","ESC",W*.5f-143,H*.5f+20,286,62,true))Home();
            }
            GUI.matrix=old;
#if UNITY_ANDROID || UNITY_IOS
            if(Event.current.type==EventType.Repaint){
                menuTouchDown=false;
                menuTouchUp=false;
                menuTouchConsumed=false;
            }
#endif
        }
    }
}
