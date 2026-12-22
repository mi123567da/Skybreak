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
        static bool Cjk(string v)
        {
            for(int i=0;i<v.Length;i++)if(v[i]>255)return true;
            return false;
        }
        void EnsureUI()
        {
            if(label!=null)return;
            display=Font.CreateDynamicFontFromOSFont(new[]{"Arial Black","Arial"},64);
            body=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","DengXian","SimHei","Arial"},32);
            digits=Font.CreateDynamicFontFromOSFont(new[]{"Bahnschrift","Arial"},40);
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
        bool Button(string title,string hint,float x,float y,float w,float h,bool main=false)
        {
            var r=new Rect(x,y,w,h);
            bool over=r.Contains(Event.current.mousePosition);
            var baseCol=main?(over?Paper:Acid):(over?A(Paper,.22f):A(Paper,.078f));
            Box(x,y,w,h,baseCol);if(!main)Box(x,y+h-1,w,1,A(Paper,.17f));
            if(over&&!main)Box(x,y,4,h,Acid);
            float pad=over?26:20;
            var c=main?Ink:Paper;
            Txt(title,x+pad,y-1,w-60,h,main?25:21,c,0,1);
            if(!string.IsNullOrEmpty(hint))Txt(hint,x,y,w-58,h,15,main?A(Ink,.74f):Muted,2,1);
            Line(new Vector2(x+w-32,y+h*.5f-6),new Vector2(x+w-25,y+h*.5f),2.3f,c);
            Line(new Vector2(x+w-32,y+h*.5f+6),new Vector2(x+w-25,y+h*.5f),2.3f,c);
            if(!over||Event.current.type!=EventType.MouseDown||Event.current.button!=0)return false;
            GUI.FocusControl(null);Event.current.Use();sound.Cue("click");notice="";return true;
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
                bool over=area.Contains(Event.current.mousePosition);
                Txt(sign<0?"-":"+",area.x,y-1,40,h,24,over?Acid:Paper,1,1);
                if(over && Event.current.type==EventType.MouseDown && Event.current.button==0){
                    if(wrap){
                        int span=max-min+1;
                        value=min+((value-min+sign)%span+span)%span;
                    }else{
                        value=Mathf.Clamp(value+sign,min,max);
                    }
                    Event.current.Use();sound.Cue("click");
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
            if(rect.Contains(ev.mousePosition)&&ev.type==EventType.MouseDown)GUIUtility.hotControl=id;
            if(GUIUtility.hotControl==id){
                if(ev.type==EventType.MouseDrag || ev.type==EventType.MouseDown){
                    value=Mathf.Lerp(min,max,Mathf.Clamp01((ev.mousePosition.x-x)/w));ev.Use();
                } else if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();Save();}
            }
            float t=Mathf.InverseLerp(min,max,value);
            Box(x,y+38,w,4,A(Paper,.25f));Box(x,y+38,w*t,4,Acid);Box(x+t*w-4,y+30,8,18,Paper);
        }
        void FirstRunIntro()
        {
            Box(0,0,W,H,A(Ink,.72f));
            float w=760,h=520,left=(W-w)*.5f,top=(H-h)*.5f;
            Box(left,top,w,h,A(Ink,.97f));Box(left,top,w,5,Acid);
            Txt("第一次起飞",left+42,top+27,w-84,58,42,Paper,0,1);
            Txt("先看半分钟，进局就知道该做什么",left+44,top+86,w-88,30,18,Muted);
            float cell=(w-84-24)/3;
            string[] heads={"1  移动与瞄准","2  开火与换枪","3  赢下这一局"};
            string[][] lines={
                new[]{"W A S D  移动","鼠标  转向","左 Shift  冲刺 · 空格  跳跃"},
                new[]{"左键  开火 · 右键  瞄准","R  换弹","1–4 / 滚轮  切换武器"},
                new[]{"先拿 12 次击杀","时间结束时，击杀领先","Tab  战绩  ·  Esc  菜单"}
            };
            for(int i=0;i<3;i++){
                float x=left+42+(cell+12)*i;
                Box(x,top+145,cell,151,A(Paper,.075f));
                Txt(heads[i],x+16,top+158,cell-32,28,18,Acid,0,1);
                for(int n=0;n<3;n++)Txt(lines[i][n],x+16,top+199+n*26,cell-32,23,15,Paper);
            }
            Txt("阵亡后约 2.5 秒重生，出生保护会在开火时解除。",left+42,top+326,w-84,26,16,Ice,0,1);
            Txt("完整按键和联机说明可在大厅随时打开“操作指南”。",left+42,top+359,w-84,24,15,Muted);
            float by=top+h-86;
            if(Button("开始练习","默认 3 个机器人",left+42,by,300,58,true)){CompleteFirstRun(true);return;}
            if(Button("完整操作指南","查看全部按键",left+366,by,300,58)){CompleteFirstRun(false);panel=Panel.Controls;return;}
            Txt("Enter 开始练习    /    Esc 跳过引导",left+42,top+h-25,w-84,20,14,Muted);
        }
        static readonly string[] Pages={"操作","画面","瞄准","辅助"};
        bool CompactMenu => MenuLayout.IsCompact(Screen.width,Screen.height);
        float Options(float x,float y,float w,bool compact)
        {
            float cell=(w-18)/4;
            for(int i=0;i<4;i++){
                var area=new Rect(x+(cell+6)*i,y,cell,MenuLayout.TabBarHeight);
                bool over=area.Contains(Event.current.mousePosition);
                bool chosen=page==i;
                Box(area.x,y,cell,MenuLayout.TabBarHeight,chosen?Acid:A(Paper,over?.21f:.095f));
                Txt(Pages[i],area.x,y,cell,MenuLayout.TabBarHeight,18,chosen?Ink:Paper,1,1);
                if(over && Event.current.type==EventType.MouseDown && Event.current.button==0){
                    page=i;Event.current.Use();sound.Cue("click");Save();
                }
            }
            float cy=y+MenuLayout.TabContentOffset;
            float rowH=MenuLayout.RowHeight(compact);
            if(page==0){
                float step=MenuLayout.SliderStep(compact,0);
                Slider("鼠标灵敏度",x,cy,w,ref sensitivity,.025f,.30f,(sensitivity*100).ToString("0.0"));
                Slider("主音量",x,cy+step,w,ref volume,0,1,Percent(volume));
                if(!testing)AudioListener.volume=volume;
                float botsY=cy+step*2f+6f;
                Stepper("练习对手",practiceBots+" 人",ref practiceBots,1,7,x,botsY,w,rowH);
                float diffY=botsY+rowH+6f;
                Stepper("对手强度",new[]{"新兵","常规","精锐"}[difficulty],ref difficulty,0,2,x,diffY,w,rowH);
                float noteY=diffY+rowH+4f;
                Txt("对手设置在下一次开战时生效",x,noteY,w,24,15,Muted);
                float rebindY=noteY+28f;
                if(Button("自定义键位","键鼠重设",x,rebindY,w,44)){panel=Panel.Controls;rebindMode=true;}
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
                float actionY=cy+step*5f+4f;
                float actionH=compact?40f:42f;
                if(Button("极简动态","关闭缩放、晃动与枪焰",x,actionY,w,actionH)){
                    zoomAmount=weaponMotion=flashLevel=0;
                    Save();
                }
                ApplyComfort();
                Txt("右键按住开镜，松开恢复腰射。",x,actionY+actionH+4f,w,20,15,Acid,0,1);
                Txt("始终保持地平线稳定，冲刺时视野不变。",x,actionY+actionH+24f,w,20,15,Muted);
            }else{
                Slider("准星大小",x,cy,w,ref crosshairSize,.65f,1.8f,Percent(crosshairSize));
                float colorY=cy+56f;
                Stepper("准星颜色",CrosshairColorLabel,ref crosshairColor,0,CrosshairColors.Length-1,x,colorY,w,rowH);
                float visionY=colorY+rowH+6f;
                Stepper("色觉辅助",VisionModeLabel,ref visionMode,0,VisionModes.Length-1,x,visionY,w,rowH);
                float skinY=visionY+rowH+6f;
                if(Stepper("武器涂装",WeaponSkinLabel,ref weaponSkinIndex,0,WeaponSkinKeys.Length-1,x,skinY,w,rowH,true)){
                    ApplyWeaponSkin();
                    Save();
                }
                float boxY=skinY+rowH+8f;
                float boxH=compact?64f:70f;
                Box(x,boxY,w,boxH,A(Ink,.75f));
                Txt("准星与受击、击杀、生命提示同步调整。",x+18,boxY+8f,w-36,24,15,Paper);
                Txt("辅助色仅改 HUD；武器涂装即时生效。",x+18,boxY+34f,w-36,22,14,Muted);
                float resetY=boxY+boxH+8f;
                float resetH=compact?42f:44f;
                if(Button("恢复辅助默认","重置准星与色觉",x,resetY,w,resetH)){
                    crosshairSize=1;crosshairColor=0;visionMode=0;Save();
                }
            }
            return MenuLayout.SettingsContentEnd(y,page,compact,true);
        }
        static string Percent(float value)=>Mathf.RoundToInt(value*100)+"%";
        void Menu(bool overlay)
        {
            if(firstRunIntro&&!testing){FirstRunIntro();return;}
            bool compact=CompactMenu;
            float left=Mathf.Max(58,W*.067f), y=H*.5f-308;
            float w=414;
            Box(0,0,W,H,Color.white,fade);
            if(overlay)Box(0,0,W,H,A(Ink,.47f));
            float top=H*.5f-385;
            Logo(left+4,top+7,.69f);
            Txt("SKYBREAK    /    "+Sectors[stage].Substring(Sectors[stage].Length-2),left+57,top-4,290,42,18,Paper,0,2);
            if(!overlay){
                Box(W-256,top-3,181,41,A(Ink,.76f));
                Box(W-238,top+13,8,8,Acid);
                Txt("自由混战",W-222,top-3,139,41,14,Paper,1,1);
            }
            if(panel==Panel.Main&&!overlay){
                Txt("SKYBREAK",left-8,y+3,744,134,98,Paper,0,3);
                Box(left+4,y+140,53,5,Acid);
                Txt("断   空",left+74,y+117,180,48,26,Paper,0,1);
                Txt(Maps[stage]+"     /     自由混战",left+192,y+122,337,42,16,Muted);
                float m=y+(compact?150:201);
                if(Button("快速开战","默认 3 个机器人",left,m,w,compact?58:70,true)){Begin(false);return;}
                if(compact){
                    float row=m+62;
                    if(Button("切换地图","左右预览  ·  M",left,row,w,44))panel=Panel.Maps; row+=48;
                    if(Button("创建房间","局域网房主",left,row,w,44))panel=Panel.Room; row+=48;
                    if(Button("加入房间","输入房主地址",left,row,w,44))panel=Panel.Join; row+=48;
                    if(Button("操作指南","键鼠与胜负",left,row,w,44))panel=Panel.Controls; row+=48;
                    if(Button("游戏设置","画面与辅助",left,row,w,44))panel=Panel.Settings; row+=48;
                    if(Button("退出游戏","返回桌面",left,row,w,44)){Save();Application.Quit();}
                }else{
                    if(Button("切换地图","左右预览  ·  M",left,m+80,w,57))panel=Panel.Maps;
                    if(Button("创建房间","局域网房主",left,m+144,w,54))panel=Panel.Room;
                    if(Button("加入房间","输入房主地址",left,m+205,w,54))panel=Panel.Join;
                    if(Button("操作指南","键鼠与胜负",left,m+266,w,50))panel=Panel.Controls;
                    if(Button("游戏设置","画面与辅助",left,m+323,w,50))panel=Panel.Settings;
                    if(Button("退出游戏","返回桌面",left,m+380,w,50)){Save();Application.Quit();}
                }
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
                string title=panel==Panel.Maps?"选择地图":panel==Panel.Room?"创建房间":panel==Panel.Join?"加入房间":panel==Panel.Controls?"操作指南":"游戏设置";
                Txt(title,left,y+5,w+100,82,48,Paper,0,1);Box(left,y+99,52,4,Acid);
                y+=MenuLayout.PanelTopOffset(compact);
                float contentEnd=y;
                if(panel==Panel.Maps){
                    float mapStep=compact?46f:60f;
                    float btnH=compact?42f:52f;
                    for(int i=0;i<StageCount;i++){
                        if(Button(Maps[i],Sectors[i],left,y+i*mapStep,w,btnH,choice==i)){choice=i;Save();}
                    }
                    float noteY=y+(StageCount-1)*mapStep+btnH+6f;
                    Txt("左右方向键预览    /    ESC 返回大厅",left,noteY,w,26,15,Muted);
                    float playY=noteY+30f;
                    float playH=compact?52f:62f;
                    if(Button("快速开战","ENTER",left,playY,w,playH,true)){Begin(false);return;}
                    contentEnd=MenuLayout.MapsContentEnd(y,StageCount,compact);
                }
                if(panel==Panel.Room){
                    if(string.IsNullOrEmpty(easyTierRoomCode))easyTierRoomCode=EasyTierBridge.GenerateRoomCode();
                    float rowH=MenuLayout.RowHeight(compact);
                    playerName=Entry("你的代号（最多 12 个字符）",playerName,12,left,y,w);
                    float botsY=y+MenuLayout.EntryHeight+8f;
                    Stepper("机器人",botCount+" 人",ref botCount,0,7,left,botsY,w,rowH);
                    float diffY=botsY+rowH+6f;
                    Stepper("对手强度",new[]{"新兵","常规","精锐"}[difficulty],ref difficulty,0,2,left,diffY,w,rowH);
                    float stageY=diffY+rowH+6f;
                    int previous=choice;
                    Stepper("战场",Maps[choice],ref choice,0,StageCount-1,left,stageY,w,rowH);
                    if(previous!=choice)Save();
                    float ipY=stageY+rowH+6f;
                    Txt("局域网 "+localAddress+"   |   跨网码 "+easyTierRoomCode,left,ipY,w+320,28,17,Ice,0,1);
                    float startY=ipY+34f;
                    float startH=compact?56f:64f;
                    float halfW=w*0.485f;
                    if(Button("局域网开启","TCP 27941",left,startY,halfW,startH,false)) {Begin(true);return;}
                    if(Button("跨网房间码开启","内置 EasyTier · "+easyTierRoomCode,left+w-halfW,startY,halfW,startH,true)) {BeginEasyTierHost();return;}
                    contentEnd=MenuLayout.RoomContentEnd(y,compact);
                }
                if(panel==Panel.Join){
                    playerName=Entry("你的代号（最多 12 个字符）",playerName,12,left,y,w);
                    float addrY=y+MenuLayout.EntryHeight+(compact?12f:18f);
                    address=Entry("房主 IPv4 / 端口 / 6位跨网房间码",address,21,left,addrY,w);
                    float note1Y=addrY+MenuLayout.EntryHeight+10f;
                    Txt("支持局域网 IPv4、IPv4:端口，或 6 位跨网房间码（内置 EasyTier）。",left,note1Y,w+220,26,17,Muted);
                    Txt("例如 192.168.1.20、1.2.3.4:37941 或 K7M9P2。",left,note1Y+28f,w+200,26,17,Muted);
                    float joinY=note1Y+64f;
                    float joinH=compact?56f:64f;
                    if(Button("连接房间","局域网直连  ·  房间码自动内置穿透",left,joinY,w,joinH,true)){Join();return;}
                    contentEnd=MenuLayout.JoinContentEnd(y,compact);
                }
                if(panel==Panel.Settings)contentEnd=Options(left,y,w,compact);
                if(panel==Panel.Controls){
                    float rowStep=compact?34f:38f;
                    if(rebindMode){
                        float btnH=compact?31f:35f;
                        for(int i=0;i<RebindCount;i++){
                            float row=y+rowStep*i;
                            Txt(RebindName(i),left,row,w*.48f,rowStep,17,Paper,0,1);
                            if(Button(RebindLabel(i),"",left+w*.49f,row,w*.51f,btnH,IsRebinding&&RebindLabel(i)=="按下新键位..."))BeginRebind(i);
                        }
                        float resetY=y+rowStep*RebindCount+8f;
                        if(Button("恢复默认键位","重置键鼠",left,resetY,w,40))ResetRebinds();
                        Txt("键盘和鼠标可重设，手柄保留标准布局。ESC 取消监听。",left,resetY+48f,w+120,24,15,Muted);
                        contentEnd=MenuLayout.ControlsContentEnd(y,RebindCount,true,compact);
                    }else{
                        string[] names={"移动     /     冲刺","跳跃","开火     /     瞄准","换弹","切换武器","查看战绩","暂停菜单","切换全屏","性能统计"};
                        string[] binds={"W A S D    /    SHIFT","SPACE","鼠标左键   /   右键","R","1   2   3   4    /    滚轮","TAB","ESC / 手柄 START","F11   /   ALT + ENTER","F3"};
                        for(int i=0;i<names.Length;i++){
                            float row=y+rowStep*i;
                            Txt(names[i],left,row,w,rowStep,17,Paper);
                            Txt(binds[i],left,row,w,rowStep,17,Acid,2,1);Box(left,row+rowStep-2,w,1,A(Paper,.14f));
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
            if(!overlay){
                float x=W-373;
                Box(x,H-153,300,97,A(Ink,.83f));Box(x,H-153,5,97,Acid);
                Txt(Sectors[stage],x+23,H-145,180,42,21,Paper,0,2);
                Txt(Maps[stage],x+180,H-142,96,40,17,Ice,2,1);
                Txt("5 分钟      /      率先击杀 12 人获胜",x+24,H-105,267,35,16,Paper);
            }
        }
        void OnGUI()
        {
            if(view==null || actions==null || scenario=="detail" || track!=null && track.noUI)return;
            if(playing && !pause)return;
            EnsureUI();
            scale=Mathf.Min(Screen.width/1440f,Screen.height/900f);
            W=Screen.width/scale;H=Screen.height/scale;
            var old=GUI.matrix;
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
            if(phase==Phase.Home || pause)Menu(pause);
            else if(phase==Phase.Connect){
                Box(0,0,W,H,A(Ink,.78f));Txt("正在连接  "+address,0,H*.5f-110,W,64,32,Paper,1,1);
                Txt("请确认房主已开启对局，超过 10 秒会自动返回大厅。",0,H*.5f-48,W,30,17,Muted,1);
                if(Button("取消连接","ESC",W*.5f-143,H*.5f+20,286,62,true))Home();
            }
            GUI.matrix=old;
        }
    }
}
