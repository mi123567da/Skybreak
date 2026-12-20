using System;

namespace Skybreak
{
    // Keep the information hierarchy readable when the reference canvas is scaled down.
    internal static class HudSizing
    {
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
}
