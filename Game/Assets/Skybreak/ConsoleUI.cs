using System;
using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static readonly Color Paper=new Color32(243,248,239,255), Ink=new Color32(9,23,35,255),
            Acid=new Color32(208,248,76,255), Ice=new Color32(119,233,225,255), Rust=new Color32(255,101,58,255),
            Muted=new Color32(183,202,210,255);
        static Color A(Color c,float alpha){c.a=alpha;return c;}
        GUIStyle label,field;
        Font display,body,digits;
        Texture2D fade;
        float W,H,scale;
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
            Txt(hint,x,y,w-58,h,15,main?A(Ink,.74f):Muted,2,1);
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
        void Stepper(string name,string result,ref int value,int min,int max,float x,float y,float w)
        {
            Box(x,y,w,54,A(Paper,.08f));Txt(name,x+18,y,w*.54f,54,19,Paper,0,1);
            Txt(result,x+w-172,y,116,54,19,Acid,1,1);
            for(int sign=-1;sign<=1;sign+=2){
                var area=new Rect(x+w-138+(sign<0?-55:95),y,44,54);
                bool over=area.Contains(Event.current.mousePosition);
                Txt(sign<0?"-":"+",area.x,y-1,44,54,26,over?Acid:Paper,1,1);
                if(over && Event.current.type==EventType.MouseDown){value=Mathf.Clamp(value+sign,min,max);Event.current.Use();sound.Cue("click");}
            }
        }
        void Slider(string name,float x,float y,float w,ref float value,float min,float max,string number)
        {
            Txt(name,x,y,w,30,18,Paper,0,1);Txt(number,x,y,w,30,19,Acid,2,1);
            var rect=new Rect(x,y+30,w,39);
            int id=GUIUtility.GetControlID(FocusType.Passive);
            var ev=Event.current;
            if(rect.Contains(ev.mousePosition)&&ev.type==EventType.MouseDown)GUIUtility.hotControl=id;
            if(GUIUtility.hotControl==id){
                if(ev.type==EventType.MouseDrag || ev.type==EventType.MouseDown){
                    value=Mathf.Lerp(min,max,Mathf.Clamp01((ev.mousePosition.x-x)/w));ev.Use();
                } else if(ev.type==EventType.MouseUp){GUIUtility.hotControl=0;ev.Use();Save();}
            }
            float t=Mathf.InverseLerp(min,max,value);
            Box(x,y+47,w,4,A(Paper,.25f));Box(x,y+47,w*t,4,Acid);Box(x+t*w-4,y+39,8,20,Paper);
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
        static readonly string[] Pages={"操作","画面","瞄准"};
        bool CompactMenu => Screen.width<=960 || Screen.height<=540;
        void Options(float x,float y,float w)
        {
            float cell=(w-12)/3;
            for(int i=0;i<3;i++){
                var area=new Rect(x+(cell+6)*i,y,cell,43);
                bool over=area.Contains(Event.current.mousePosition);
                bool chosen=page==i;
                Box(area.x,y,cell,43,chosen?Acid:A(Paper,over?.21f:.095f));
                Txt(Pages[i],area.x,y,cell,43,18,chosen?Ink:Paper,1,1);
                if(over && Event.current.type==EventType.MouseDown && Event.current.button==0){
                    page=i;Event.current.Use();sound.Cue("click");Save();
                }
            }
            y+=58;
            if(page==0){
                Slider("鼠标灵敏度",x,y,w,ref sensitivity,.025f,.30f,(sensitivity*100).ToString("0.0"));
                float step=CompactMenu?56:68;
                Slider("主音量",x,y+step,w,ref volume,0,1,Percent(volume));
                if(!testing)AudioListener.volume=volume;
                Stepper("练习对手",practiceBots+" 人",ref practiceBots,1,7,x,y+step*2+10,w);
                Stepper("对手强度",new[]{"新兵","常规","精锐"}[difficulty],ref difficulty,0,2,x,y+step*3+10,w);
                Txt("对手设置在下一次开战时生效",x,y+step*4+10,w,24,15,Muted);
            }else if(page==1){
                int prev=preset, old=limit, hud=monitor;
                Stepper("渲染质量",Presets[preset],ref preset,0,2,x,y+4,w);
                string info=preset==0?"85% 分辨率     ·     2× MSAA     ·     近景阴影":
                    preset==1?"原生分辨率     ·     4× MSAA     ·     标准阴影":
                    "原生分辨率     ·     4× MSAA     ·     精细阴影";
                Txt(info,x,y+65,w,26,15,Muted);
                Stepper("帧率模式",Limits[limit],ref limit,0,Limits.Length-1,x,y+106,w);
                Txt($"{Screen.width} × {Screen.height}      /      {Screen.currentResolution.refreshRateRatio.value:0} Hz      /      ALT + ENTER  全屏",x,y+169,w,23,15,Muted);
                Stepper("性能统计    F3",monitor==0?"关闭":"开启",ref monitor,0,1,x,y+208,w);
                if(prev!=preset)ApplyPreset();
                if(old!=limit)SetPacing();
                if(prev!=preset || old!=limit || hud!=monitor){ClearStats();Save();}
                if(Button(Screen.fullScreen?"切回窗口":"无边框全屏","F11",x,y+270,w,48))SetScreenMode(!Screen.fullScreen);
                Txt("性能统计显示帧率、帧时间和最近两秒的波动。",x,y+332,w,29,15,Muted);
            }else{
                float step=CompactMenu?56:69;
                Slider("开镜灵敏度",x,y,w,ref adsMultiplier,.25f,1.2f,Percent(adsMultiplier));
                Slider("垂直视野",x,y+step,w,ref baseFov,58,85,Mathf.RoundToInt(baseFov)+"°");
                Slider("开镜视野缩小",x,y+step*2,w,ref zoomAmount,0,22,Mathf.RoundToInt(zoomAmount)+"°");
                Slider("枪身晃动",x,y+step*3,w,ref weaponMotion,0,1,Percent(weaponMotion));
                Slider("枪焰与受击亮度",x,y+step*4,w,ref flashLevel,0,1,Percent(flashLevel));
                float actionY=y+step*5+10;
                if(Button("极简动态","关闭缩放、晃动与枪焰",x,actionY,w,48)){
                    zoomAmount=weaponMotion=flashLevel=0;
                    Save();
                }
                ApplyComfort();
                Txt("右键按住开镜，松开恢复腰射。",x,actionY+58,w,24,15,Acid,0,1);
                Txt("始终保持地平线稳定，冲刺时视野不变。",x,actionY+87,w,24,15,Muted);
            }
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
                    if(Button("游戏设置","画面与瞄准",left,row,w,44))panel=Panel.Settings; row+=48;
                    if(Button("退出游戏","返回桌面",left,row,w,44)){Save();Application.Quit();}
                }else{
                    if(Button("切换地图","左右预览  ·  M",left,m+80,w,57))panel=Panel.Maps;
                    if(Button("创建房间","局域网房主",left,m+144,w,54))panel=Panel.Room;
                    if(Button("加入房间","输入房主地址",left,m+205,w,54))panel=Panel.Join;
                    if(Button("操作指南","键鼠与胜负",left,m+266,w,50))panel=Panel.Controls;
                    if(Button("游戏设置","画面与瞄准",left,m+323,w,50))panel=Panel.Settings;
                    if(Button("退出游戏","返回桌面",left,m+380,w,50)){Save();Application.Quit();}
                }
            }else if(panel==Panel.Main){
                Txt("暂停菜单",left,y+31,w,86,52,Paper,0,1);
                Txt(hosting||client?"联机对局仍在进行":"已暂停单人对局",left,y+129,w,36,19,Muted);
                if(compact){
                    float row=y+170;
                    if(Button("继续战斗","ESC",left,row,w,58,true))Pause(false); row+=66;
                    if(Button("游戏设置","画面与瞄准",left,row,w,48))panel=Panel.Settings; row+=56;
                    if(Button("操作指南","键鼠与胜负",left,row,w,48))panel=Panel.Controls; row+=56;
                    if(Button(hosting?"关闭房间":"返回大厅",hosting?"结束联机":"离开本局",left,row,w,48))Home();
                }else{
                    if(Button("继续战斗","ESC",left,y+215,w,72,true))Pause(false);
                    if(Button("游戏设置","画面与瞄准",left,y+302,w,60))panel=Panel.Settings;
                    if(Button("操作指南","键鼠与胜负",left,y+373,w,60))panel=Panel.Controls;
                    if(Button(hosting?"关闭房间":"返回大厅",hosting?"结束联机":"离开本局",left,y+473,w,60))Home();
                }
            }else {
                string title=panel==Panel.Maps?"选择地图":panel==Panel.Room?"创建房间":panel==Panel.Join?"加入房间":panel==Panel.Controls?"操作指南":"游戏设置";
                Txt(title,left,y+5,w+100,82,48,Paper,0,1);Box(left,y+99,52,4,Acid);y+=compact?100:133;
                if(panel==Panel.Maps){
                    float mapStep=compact?45:63;
                    for(int i=0;i<StageCount;i++){
                        if(Button(Maps[i],Sectors[i],left,y+i*mapStep,w,compact?42:55,choice==i)){choice=i;Save();}
                    }
                    Txt("左右方向键预览    /    ESC 返回大厅",left,y+(compact?232:313),w,30,15,Muted);
                    if(Button("快速开战","ENTER",left,y+(compact?265:354),w,compact?54:66,true)){Begin(false);return;}
                }
                if(panel==Panel.Room){
                    playerName=Entry("你的代号（最多 12 个字符）",playerName,12,left,y,w);
                    Stepper("机器人",botCount+" 人",ref botCount,0,7,left,y+111,w);
                    Stepper("对手强度",new[]{"新兵","常规","精锐"}[difficulty],ref difficulty,0,2,left,y+174,w);
                    int previous=choice;
                    Stepper("战场",Maps[choice],ref choice,0,StageCount-1,left,y+237,w);
                    if(previous!=choice)Save();
                    Txt("房主 IPv4    "+localAddress,left,y+297,w+300,35,17,Ice,0,1);
                    if(Button("开启对局","TCP 27941  ·  告诉队友上方地址",left,y+(compact?300:348),w,compact?58:70,true)) {Begin(true);return;}
                }
                if(panel==Panel.Join){
                    playerName=Entry("你的代号（最多 12 个字符）",playerName,12,left,y,w);
                    address=Entry("房主的 IPv4 地址",address,15,left,y+115,w);
                    Txt("请和房主使用同一版本，并连接同一局域网。",left,y+232,w+120,34,17,Muted);
                    Txt("输入房主显示的 IPv4 地址，例如 192.168.1.20。",left,y+269,w+180,34,17,Muted);
                    if(Button("连接房间","TCP 27941  ·  连接房主",left,y+(compact?300:348),w,compact?58:70,true)){Join();return;}
                }
                if(panel==Panel.Settings)Options(left,y,w);
                if(panel==Panel.Controls){
                    string[] names={"移动     /     冲刺","跳跃","开火     /     瞄准","换弹","切换武器","查看战绩","暂停菜单","切换全屏","性能统计"};
                    string[] binds={"W A S D    /    SHIFT","SPACE","鼠标左键   /   右键","R","1   2   3   4    /    滚轮","TAB","ESC","F11   /   ALT + ENTER","F3"};
                    float rowStep=compact?35:45;
                    for(int i=0;i<names.Length;i++){
                        Txt(names[i],left,y+rowStep*i,w,rowStep,18,Paper);
                        Txt(binds[i],left,y+rowStep*i,w,rowStep,18,Acid,2,1);Box(left,y+rowStep*i+rowStep-2,w,1,A(Paper,.14f));
                    }
                }
                float backY=compact?(panel==Panel.Settings?y+430:y+330):y+433;
                if(Button("返回","ESC",left,backY,w,compact?48:56)){Save();panel=Panel.Main;}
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
