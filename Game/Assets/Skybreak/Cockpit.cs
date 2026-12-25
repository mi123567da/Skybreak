using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    // The match layer shares one persistent mesh and one OS font atlas. Menu / text entry
    // stays on IMGUI. No font lookup, text layout or GUI style changes for individual hits.
    public sealed partial class Relay
    {
        const int GlyphSize=50;
        const string GlyphSet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 /-_.:,!?%+()[]（）›·×★☆∞"
            +"房主联机单人练习战绩菜单目标击杀爆头被倒重新部署生命值生保护自动步枪霰弹冲锋精确半换中开火即解除自由混切狙手发装填"
            +"中继站锻造厂临港码头穹顶花园深层仓库平局胜者本无第秒后开始下一局排名玩家阵亡你返回大厅松继续"
            +"默认涂炉警戒盐线陶瓷夜幕守卫武器辅助准星色觉"
            +"双三四宰场连免疫"
            +"蓝橙队团队竞技获栓动蝴蝶刀近战背刺头部胸部腹部大腿四肢使用距离关重玩剩余额度友军检视右键重击启航校准炉心清剿龙门制空围猎金库终通失下蹲高抛低战术破片雷左命选换按危蓄力乱斗分仅随属于倒计择局武器或滚轮酸黑曜石冰绯红碳纤滑铲地图势不可挡穿甲超神五弹匣药助攻结评";
        readonly Dictionary<char,CharacterInfo> glyphs=new Dictionary<char,CharacterInfo>(256);
        readonly List<Vector3> panelPoints=new List<Vector3>(2048);
        readonly List<Color32> panelTints=new List<Color32>(2048);
        readonly List<Vector2> panelUV=new List<Vector2>(2048);
        readonly List<int> panelTris=new List<int>(3072);
        CanvasRenderer hud;
        Mesh cockpit;
        Font atlasFont;
        Material hudMat;
        GameObject canvasRoot;
        int pilotStamp=-1;
        bool batching,dirtyText,boardCached;
        int boardStamp;

        void PrepareCockpit()
        {
            canvasRoot=new GameObject("Match overlay",typeof(RectTransform),typeof(Canvas));
            var canvas=canvasRoot.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=10;
            var item=new GameObject("Visor",typeof(RectTransform),typeof(CanvasRenderer));
            var r=(RectTransform)item.transform;
            r.SetParent(canvasRoot.transform,false);
            r.anchorMin=r.pivot=r.anchoredPosition=Vector2.zero;
            r.anchorMax=Vector2.one;r.sizeDelta=Vector2.zero;
            hud=item.GetComponent<CanvasRenderer>();
            cockpit=new Mesh{name="Visor / one pass"};
            cockpit.MarkDynamic();
            hudMat=new Material(RuntimeAssetCache.Required<Shader>("Cockpit", "cockpit HUD"));
            atlasFont=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","DengXian","SimHei","Noto Sans CJK SC","Source Han Sans CN","Droid Sans Fallback","Roboto","Arial"},GlyphSize);
            Font.textureRebuilt+=OnAtlasChanged;
            BuildAlphabet();
        }
        void OnAtlasChanged(Font font){if(font==atlasFont)dirtyText=true;}
        readonly HashSet<char> uniqueGlyphs=new HashSet<char>();
        readonly System.Text.StringBuilder glyphBuilder=new System.Text.StringBuilder(512);
        void AppendUnique(string text){if(string.IsNullOrEmpty(text))return;for(int i=0;i<text.Length;i++)if(uniqueGlyphs.Add(text[i]))glyphBuilder.Append(text[i]);}
        void BuildAlphabet()
        {
            uniqueGlyphs.Clear();glyphBuilder.Clear();
            AppendUnique(GlyphSet);AppendUnique(winner);
            foreach(var pilot in roster)AppendUnique(pilot.name);
            foreach(var row in feed){AppendUnique(row.a);AppendUnique(row.b);AppendUnique(row.tag);}
            string alphabet=glyphBuilder.ToString();
            atlasFont.RequestCharactersInTexture(alphabet,GlyphSize,FontStyle.Bold);
            glyphs.Clear();
            foreach(char c in alphabet)
                if(atlasFont.GetCharacterInfo(c,out var info,GlyphSize,FontStyle.Bold))glyphs[c]=info;
            hud.materialCount=1;
            hud.SetMaterial(hudMat,0);
            hud.SetTexture(atlasFont.material.mainTexture);
            dirtyText=false;
        }
        partial void ReleaseHud()
        {
            Font.textureRebuilt-=OnAtlasChanged;
            if(canvasRoot)Destroy(canvasRoot);
            if(cockpit)Destroy(cockpit);
            if(atlasFont)Destroy(atlasFont);
            if(hudMat)Destroy(hudMat);
        }
        void UpdateCockpit()
        {
            bool active=playing && me!=null && !pause && !(track!=null&&track.noUI);
            if(!active){boardCached=false;if(hud && !hud.cull)hud.cull=true;return;}
            if(!hud)PrepareCockpit();
            int stamp=winner.GetHashCode();
            foreach(var pilot in roster)stamp=unchecked(31*stamp+pilot.name.GetHashCode());
            foreach(var row in feed){if(row.a!=null)stamp=unchecked(31*stamp+row.a.GetHashCode());if(row.b!=null)stamp=unchecked(31*stamp+row.b.GetHashCode());if(row.tag!=null)stamp=unchecked(31*stamp+row.tag.GetHashCode());}
            if(dirtyText || stamp!=pilotStamp){BuildAlphabet();pilotStamp=stamp;boardCached=false;}
            hud.cull=false;
            scale=Mathf.Max(.01f,Mathf.Min(Screen.width/1440f,Screen.height/900f));
            W=Screen.width/scale;H=Screen.height/scale;
            // The scoreboard is static between name, score, timer or hover changes.
            // Leave the mesh on CanvasRenderer until a visible value changes.
            bool end=phase==Phase.Podium;
            if(end || scores.IsPressed()){
                int key=System.HashCode.Combine(Screen.width,Screen.height,stage,round,me.id,
                    end, end ? Mathf.CeilToInt(remaining) : 0, end ? PodiumHoverBits() : 0);
                key=System.HashCode.Combine(key,matchMode,teamScore[0],teamScore[1],campaignIndex);
                foreach(var p in roster)key=System.HashCode.Combine(key,p.id,p.kills,p.deaths,p.bot,p.faction);
                if(boardCached && boardStamp==key)return;
                boardCached=true;boardStamp=key;
            }else boardCached=false;
            panelPoints.Clear();panelUV.Clear();panelTints.Clear();panelTris.Clear();
            batching=true;
            DrawBattle();
            batching=false;
            cockpit.Clear();
            cockpit.SetVertices(panelPoints);cockpit.SetUVs(0,panelUV);cockpit.SetColors(panelTints);
            cockpit.SetTriangles(panelTris,0);
            hud.SetMesh(cockpit);
        }
        void HudVertex(Vector2 p,Vector2 uv,Color32 tint)
        {
            panelPoints.Add(new Vector3(p.x*scale,(H-p.y)*scale,0));
            panelTints.Add(tint);panelUV.Add(uv);
        }
        void HudFace(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 tint,Vector2 u,Vector2 v,Vector2 w,Vector2 z)
        {
            int i=panelPoints.Count;
            HudVertex(a,u,tint);HudVertex(b,v,tint);HudVertex(c,w,tint);HudVertex(d,z,tint);
            panelTris.Add(i);panelTris.Add(i+1);panelTris.Add(i+2);
            panelTris.Add(i);panelTris.Add(i+2);panelTris.Add(i+3);
        }
        static readonly Vector2 SolidUV=new Vector2(-1,0);
        void HudPanel(float x,float y,float w,float h,Color c,bool edgeOnly)
        {
            if(w<=0||h<=0)return;
            var a=new Vector2(x,y);var b=new Vector2(x+w,y);var e=new Vector2(x+w,y+h);var d=new Vector2(x,y+h);
            if(edgeOnly)HudFace(a,b,e,d,c,new Vector2(-4,0),new Vector2(-3,0),new Vector2(-3,1),new Vector2(-4,1));
            else HudFace(a,b,e,d,c,SolidUV,SolidUV,SolidUV,SolidUV);
        }
        void HudLine(Vector2 a,Vector2 b,float width,Color tint)
        {
            var v=b-a;
            var normal=new Vector2(-v.y,v.x).normalized*(width*.5f);
            HudFace(a+normal,b+normal,b-normal,a-normal,tint,SolidUV,SolidUV,SolidUV,SolidUV);
        }
        void HudText(string text,float x,float y,float w,float h,int size,Color tint,int align,bool shadow)
        {
            float k=(float)size/GlyphSize;
            float length=0;
            foreach(char c in text)length+=glyphs.TryGetValue(c,out var ch)?ch.advance:GlyphSize*.5f;
            k=Mathf.Min(k,w/Mathf.Max(length,1));
            float start=x+(w-length*k)*(.5f*align);
            float baseline=y+h*.5f+size*.366f;
            for(int pass=shadow?0:1;pass<=1;pass++){
                float pen=start+(pass==0?1:0), top=baseline+(pass==0?1.5f:0);
                Color32 color=pass==0?A(Ink,.9f):tint;
                foreach(char c in text){
                    if(!glyphs.TryGetValue(c,out var ch)){
                        if(!glyphs.TryGetValue('?',out ch)){pen+=size*.5f;continue;}
                    }
                    if(ch.glyphWidth>0){
                        float l=pen+k*ch.minX,r=pen+k*ch.maxX,t=top-k*ch.maxY,b=top-k*ch.minY;
                        HudFace(new Vector2(l,t),new Vector2(r,t),new Vector2(r,b),new Vector2(l,b),color,
                            ch.uvTopLeft,ch.uvTopRight,ch.uvBottomRight,ch.uvBottomLeft);
                    }
                    pen+=k*ch.advance;
                }
            }
        }
    }
}
