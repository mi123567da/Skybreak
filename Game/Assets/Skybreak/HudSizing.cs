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
            page==2?(compact?53f:55f):(compact?54f:60f);

        internal static float SettingsContentEnd(float y,int page,bool compact,bool hasWeaponSkin=true)
        {
            float cy=y+TabContentOffset;
            float rowH=RowHeight(compact);
            if(page==0){
                float step=SliderStep(compact,0);
                float botsY=cy+step*2f+6f;
                float diffY=botsY+rowH+6f;
                float noteY=diffY+rowH+4f;
                float rebindY=noteY+28f;
                return rebindY+44f;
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
                float actionY=cy+step*5f+4f;
                float actionH=compact?40f:42f;
                float note1Y=actionY+actionH+4f;
                float note2Y=note1Y+20f;
                return note2Y+20f;
            }
            float colorY=cy+56f;
            float visionY=colorY+rowH+6f;
            float nextY=visionY+rowH+6f;
            if(hasWeaponSkin)nextY+=rowH+6f;
            float boxY=nextY+2f;
            float boxH=compact?64f:70f;
            float resetY=boxY+boxH+8f;
            float resetH=compact?42f:44f;
            return resetY+resetH;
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

        internal static float RoomContentEnd(float y,bool compact)
        {
            float rowH=RowHeight(compact);
            float botsY=y+EntryHeight+8f;
            float diffY=botsY+rowH+6f;
            float stageY=diffY+rowH+6f;
            float ipY=stageY+rowH+6f;
            float startY=ipY+34f;
            float startH=compact?56f:64f;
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
            float rowStep=compact?34f:38f;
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
