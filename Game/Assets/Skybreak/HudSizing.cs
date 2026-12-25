using System;

namespace Skybreak
{
    // Keep the information hierarchy readable when the reference canvas is scaled down.
    internal static class HudSizing
    {
        internal const float AdsReticleThreshold = .80f;

        internal static bool UseHipReticle(float ads) => ads < AdsReticleThreshold;

        internal static int FontSize(int baseSize,float scale)
        {
            float minimumPixels=baseSize<=16?8f:baseSize<=25?10f:0f;
            if(minimumPixels<=0)return baseSize;
            return Math.Max(baseSize,(int)Math.Ceiling(minimumPixels/Math.Max(scale,.01f)));
        }

        internal static float MinimumPixels(float baseSize,float scale,float minimumPixels)
        {
            return Math.Max(baseSize,minimumPixels/Math.Max(scale,.01f));
        }
    }

    // Shared menu layout geometry so ConsoleUI and managed tests check the exact same coordinates.
    internal static class MenuLayout
    {
        internal const float MinBackGap = 16f;
        internal const float BackBottomMarginWithNotice = 118f;
        internal const float BackBottomMargin = 68f;
        internal const float TabBarHeight = 43f;
        internal const float TabContentOffset = 58f;
        internal const float SliderHeight = 48f;
        internal const float EntryHeight = 90f;

        internal static bool IsCompact(int screenWidth,int screenHeight) =>
            screenWidth<=960 || screenHeight<=540;

        internal static float BackButtonHeight(bool compact) => compact?48f:52f;

        internal static float PanelTopOffset(bool compact) => compact?100f:133f;

        internal static float RowHeight(bool compact) => compact?46f:52f;

        internal static float SliderStep(bool compact,int page) =>
            page==2?(compact?49f:49f):(compact?50f:54f);

        internal static float SettingsContentEnd(float y,int page,bool compact,bool hasWeaponSkin=true,bool showTdmRows=false)
        {
            float cy=y+TabContentOffset;
            float rowH=RowHeight(compact);
            if(page==0){
                float step=SliderStep(compact,0);
                float modeY=cy+step*2f+4f;
                float rH=compact?40f:44f;
                float botsY=modeY+rH+5f;
                float diffY=botsY+rH+5f;
                float nextY=diffY+rH+5f;
                if(showTdmRows)nextY+=(rH+5f)*2f;
                float noteY=nextY+2f;
                float rebindY=noteY+24f;
                return rebindY+42f;
            }
            if(page==1){
                float qualityInfoY=cy+rowH+4f;
                float limitY=qualityInfoY+26f;
                float resInfoY=limitY+rowH+4f;
                float statsY=resInfoY+26f;
                float scaleY=statsY+rowH+8f;
                float fullY=scaleY+60f;
                float fullH=compact?42f:46f;
                float noteY=fullY+fullH+4f;
                return noteY+22f;
            }
            if(page==2){
                float step=SliderStep(compact,2);
                float sniperY=cy+step*5f;
                float sniperH=compact?30f:30f;
                float crouchY=sniperY+sniperH+3f;
                float vmY=crouchY+sniperH+3f;
                float actionY=vmY+sniperH+4f;
                float actionH=compact?30f:30f;
                return actionY+actionH;
            }
            if(page==4){
                float rH=compact?40f:44f;
                float stripY=cy+rH+6f;
                float stripH=compact?28f:32f;
                float skinY=stripY+stripH+8f;
                float opticY=skinY+rH+6f;
                float applyY=opticY+rH+8f;
                float btnH=compact?38f:42f;
                float resetY=applyY+btnH+6f;
                float noteY=resetY+btnH+6f;
                return noteY+24f;
            }
            if(page==5){
                float step=compact?47f:49f;
                float modeY=cy+step*5f;
                float rH=compact?36f:40f;
                float profY=modeY+rH+4f;
                float actY=profY+rH+6f;
                float actH=compact?36f:40f;
                return actY+actH+24f;
            }
            float colorY=cy+56f;
            float visionY=colorY+rowH+6f;
            float nextY3=visionY+rowH+6f;
            if(hasWeaponSkin)nextY3+=rowH+6f;
            float boxY=nextY3+2f;
            float boxH=compact?76f:86f;
            float resetY3=boxY+boxH+8f;
            float resetH=compact?42f:44f;
            return resetY3+resetH;
        }

        internal static float MapsContentEnd(float y,int stageCount,bool compact)
        {
            float step=compact?46f:60f;
            float btnH=compact?42f:52f;
            float listEnd=y+(stageCount-1)*step+btnH;
            float noteY=listEnd+6f;
            float playY=noteY+30f;
            float playH=compact?52f:62f;
            return playY+playH;
        }

        internal static float CampaignContentEnd(float y,int stageCount,bool compact)
        {
            float step=compact?44f:62f;
            float cardH=compact?40f:54f;
            float listEnd=y+(stageCount-1)*step+cardH;
            return listEnd+(compact?22f:28f);
        }

        internal static float RoomContentEnd(float y,bool compact,bool showTdmRows=false)
        {
            float rowH=compact?38f:44f;
            float modeY=y+EntryHeight+6f;
            float nextY=modeY+rowH+5f;
            if(showTdmRows)nextY+=(rowH+5f)*2f;
            float botsY=nextY;
            float diffY=botsY+rowH+5f;
            float stageY=diffY+rowH+5f;
            float ipY=stageY+rowH+5f;
            float startY=ipY+30f;
            float startH=compact?50f:58f;
            return startY+startH;
        }

        internal static float JoinContentEnd(float y,bool compact)
        {
            float addrY=y+EntryHeight+(compact?12f:18f);
            float note1Y=addrY+EntryHeight+10f;
            float note2Y=note1Y+28f;
            float joinY=note2Y+36f;
            float joinH=compact?56f:64f;
            return joinY+joinH;
        }

        internal static float ControlsContentEnd(float y,int rowCount,bool rebindMode,bool compact)
        {
            float rowStep=compact?31f:35f;
            float rowsEnd=y+rowCount*rowStep;
            if(rebindMode){
                float resetY=rowsEnd+8f;
                float noteY=resetY+48f;
                return noteY+24f;
            }
            float btnY=rowsEnd+10f;
            return btnY+42f;
        }

        // Clamp strictly against the canvas bottom edge when a custom resolution is extremely short,
        // otherwise keep at least MinBackGap below contentEnd while staying above the footer.
        internal static float ClampBackButtonY(float contentEnd,float canvasHeight,bool compact,bool hasNotice)
        {
            float backH=BackButtonHeight(compact);
            float desired=contentEnd+MinBackGap;
            float softMax=canvasHeight-backH-(hasNotice?BackBottomMarginWithNotice:BackBottomMargin);
            float hardMax=canvasHeight-backH-MinBackGap;
            if(desired<=softMax)return desired;
            return Math.Min(desired,hardMax);
        }
    }
}
