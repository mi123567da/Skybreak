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
        static readonly string[] Pages={"操作","画面","舒适","辅助"};
        void Options(float x,float y,float w)
        {
            float cell=(w-18)/4;
            for(int i=0;i<4;i++){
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
                Slider("开镜灵敏度",x,y+68,w,ref adsMultiplier,.25f,1.2f,Percent(adsMultiplier));
                Slider("主音量",x,y+136,w,ref volume,0,1,Percent(volume));
                if(!testing)AudioListener.volume=volume;
                Stepper("练习对手",practiceBots+" 人",ref practiceBots,1,7,x,y+218,w);
                Stepper("对手强度",new[]{"新兵","常规","精锐"}[difficulty],ref difficulty,0,2,x,y+280,w);
                Txt("对手设置在下一次开战时生效",x,y+342,w,24,15,Muted);
                if(Button("自定义键位","REBIND",x,y+369,w,45)){panel=Panel.Controls;rebindMode=true;}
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
                Slider("分辨率缩放",x,y+270,w,ref renderScalePercent,70,100,RenderScaleLabel);
                ApplyAccessibilityVideo();
                if(Button(Screen.fullScreen?"切回窗口":"无边框全屏","F11",x,y+344,w,48))SetScreenMode(!Screen.fullScreen);
                Txt("缩放只影响渲染内部像素，窗口大小保持不变。",x,y+406,w,29,15,Muted);
            }else if(page==2){
                Slider("垂直视野",x,y,w,ref baseFov,58,85,Mathf.RoundToInt(baseFov)+"°");
                Slider("开镜视野缩小",x,y+69,w,ref zoomAmount,0,22,Mathf.RoundToInt(zoomAmount)+"°");
                Slider("枪身晃动",x,y+138,w,ref weaponMotion,0,1,Percent(weaponMotion));
                Slider("枪焰与受击亮度",x,y+207,w,ref flashLevel,0,1,Percent(flashLevel));
                if(Button("极简动态","关闭缩放、晃动与枪焰",x,y+282,w,48)){
                    zoomAmount=weaponMotion=flashLevel=0;
                    Save();
                }
                ApplyComfort();
                Txt("始终保持地平线稳定，冲刺时视野不变。",x,y+342,w,24,15,Muted);
            }else{
                Slider("准星大小",x,y,w,ref crosshairSize,.65f,1.8f,Percent(crosshairSize));
                Stepper("准星颜色",CrosshairColorLabel,ref crosshairColor,0,CrosshairColors.Length-1,x,y+72,w);
                Stepper("色觉辅助",VisionModeLabel,ref visionMode,0,VisionModes.Length-1,x,y+134,w);
                Box(x,y+214,w,76,A(Ink,.75f));
                Txt("准星会使用高对比颜色，受击、击杀和生命提示也会同步调整。",x+18,y+221,w-36,58,16,Paper);
                Txt("仅改变 HUD 颜色，不改变场景材质。",x+18,y+275,w-36,24,14,Muted);
                if(Button("恢复辅助默认","RESET",x,y+318,w,48)){
                    crosshairSize=1;crosshairColor=0;visionMode=0;Save();
                }
            }
        }
        static string Percent(float value)=>Mathf.RoundToInt(value*100)+"%";
        void Menu(bool overlay)
        {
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
                Txt("FREE FOR ALL",W-222,top-3,139,41,14,Paper,1,1);
            }
            if(panel==Panel.Main&&!overlay){
                Txt("SKYBREAK",left-8,y+3,744,134,98,Paper,0,3);
                Box(left+4,y+140,53,5,Acid);
                Txt("断   空",left+74,y+117,180,48,26,Paper,0,1);
                Txt(Maps[stage]+"     /     自由混战",left+192,y+122,337,42,16,Muted);
                float m=y+201;
                if(Button("快速开战","VS  AI",left,m,w,70,true)){Begin(false);return;}
                if(Button("切换地图",Sectors[choice]+"    /    M",left,m+80,w,57))panel=Panel.Maps;
                if(Button("创建房间","HOST",left,m+144,w,54))panel=Panel.Room;
                if(Button("加入房间","JOIN",left,m+205,w,54))panel=Panel.Join;
                if(Button("操作指南","KEYS",left,m+266,w,50))panel=Panel.Controls;
                if(Button("游戏设置","SETTINGS",left,m+323,w,50))panel=Panel.Settings;
                if(Button("退出游戏","EXIT",left,m+380,w,50)){Save();Application.Quit();}
            }else if(panel==Panel.Main){
                Txt("暂停菜单",left,y+31,w,86,52,Paper,0,1);
                Txt(hosting||client?"联机对局仍在进行":"已暂停单人对局",left,y+129,w,36,19,Muted);
                if(Button("继续战斗","ESC",left,y+215,w,72,true))Pause(false);
                if(Button("游戏设置","SETTINGS",left,y+302,w,60))panel=Panel.Settings;
                if(Button("操作指南","KEYS",left,y+373,w,60))panel=Panel.Controls;
                if(Button(hosting?"关闭房间":"返回大厅","LEAVE",left,y+473,w,60))Home();
            }else {
                string title=panel==Panel.Maps?"选择地图":panel==Panel.Room?"创建房间":panel==Panel.Join?"加入房间":panel==Panel.Controls?"操作指南":"游戏设置";
                Txt(title,left,y+5,w+100,82,48,Paper,0,1);Box(left,y+99,52,4,Acid);y+=133;
                if(panel==Panel.Maps){
                    for(int i=0;i<StageCount;i++){
                        if(Button(Maps[i],Sectors[i],left,y+i*63,w,55,choice==i)){choice=i;Save();}
                    }
                    Txt("左右方向键预览    /    ESC 返回大厅",left,y+313,w,30,15,Muted);
                    if(Button("快速开战","ENTER",left,y+354,w,66,true)){Begin(false);return;}
                }
                if(panel==Panel.Room){
                    playerName=Entry("你的代号",playerName,12,left,y,w);
                    Stepper("机器人",botCount+" 人",ref botCount,0,7,left,y+111,w);
                    Stepper("对手强度",new[]{"新兵","常规","精锐"}[difficulty],ref difficulty,0,2,left,y+174,w);
                    int previous=choice;
                    Stepper("战场",Maps[choice],ref choice,0,StageCount-1,left,y+237,w);
                    if(previous!=choice)Save();
                    Txt("房主 IP    "+localAddress,left,y+297,w+300,35,17,Ice,0,1);
                    if(Button("开启对局","TCP   27941",left,y+348,w,70,true)) {Begin(true);return;}
                }
                if(panel==Panel.Join){
                    playerName=Entry("你的代号",playerName,12,left,y,w);
                    address=Entry("房主的 IPv4 地址",address,15,left,y+115,w);
                    Txt("连接到同一局域网，输入房主显示的地址。",left,y+232,w+120,34,17,Muted);
                    Txt("房间可容纳 8 人，满员时优先替换机器人。",left,y+269,w+120,34,17,Muted);
                    if(Button("连接房间","CONNECT",left,y+348,w,70,true)){Join();return;}
                }
                if(panel==Panel.Settings)Options(left,y,w);
                if(panel==Panel.Controls){
                    if(rebindMode){
                        for(int i=0;i<RebindCount;i++){
                            float row=y+39*i;
                            Txt(RebindName(i),left,row,w*.48f,39,17,Paper,0,1);
                            if(Button(RebindLabel(i),"",left+w*.49f,row,w*.51f,36,IsRebinding&&RebindLabel(i)=="按下新键位..."))BeginRebind(i);
                        }
                        if(Button("恢复默认键位","RESET",left,y+39*RebindCount+10,w,45))ResetRebinds();
                        Txt("键盘和鼠标可重设，手柄保留标准布局。ESC 取消监听。",left,y+39*RebindCount+65,w+100,30,15,Muted);
                    }else{
                        string[] names={"移动     /     冲刺","跳跃","开火     /     瞄准","换弹","切换武器","查看战绩","暂停菜单","切换全屏","性能统计"};
                        string[] binds={"W A S D    /    SHIFT","SPACE","鼠标左键   /   右键","R","1   2   3   4    /    滚轮","TAB","ESC / 手柄 START","F11   /   ALT + ENTER","F3"};
                        for(int i=0;i<names.Length;i++){
                            Txt(names[i],left,y+39*i,w,39,17,Paper);
                            Txt(binds[i],left,y+39*i,w,39,17,Acid,2,1);Box(left,y+39*i+37,w,1,A(Paper,.14f));
                        }
                        if(Button("自定义键位","REBIND",left,y+39*names.Length+8,w,45))rebindMode=true;
                    }
                }
                float backY=panel==Panel.Settings&&page==1?y+470:y+433;
                if(Button("返回","BACK",left,backY,w,56)){Save();rebindMode=false;panel=Panel.Main;}
            }
            if(!string.IsNullOrEmpty(notice)){
                Box(left-4,H-110,545,44,A(Ink,.94f));Txt(notice,left+10,H-110,540,44,17,Rust,0,1);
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
                Box(0,0,W,H,A(Ink,.78f));Txt("正在连接  "+address,0,H*.5f-98,W,64,32,Paper,1,1);
                if(Button("取消","ESC",W*.5f-143,H*.5f+20,286,62,true))Home();
            }
            GUI.matrix=old;
        }
    }
}
