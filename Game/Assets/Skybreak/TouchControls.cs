using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Skybreak
{
    /// <summary>
    /// 手机 + 平板自适应多点触控控制器（基于 Unity New Input System 与 Screen.safeArea）。
    /// 仅在移动端或检测到触摸屏时激活；PC 与托管测试环境下零开销、零警告。
    /// </summary>
    public static class TouchControls
    {
        public static Vector2 Axis { get; private set; }
        public static Vector2 LookDelta { get; private set; }
        public static bool Fire { get; private set; }
        public static bool Scope { get; private set; }
        public static bool Crouch { get; private set; }
        public static bool Sprint { get; private set; }
        public static bool JumpPressed { get; private set; }
        public static bool ReloadPressed { get; private set; }
        public static bool SwapPressed { get; private set; }
        public static bool GrenadePressed { get; private set; }
        public static bool TabHeld { get; private set; }
        public static bool PausePressed { get; private set; }

        public static bool IsActive =>
#if UNITY_ANDROID || UNITY_IOS
            true;
#else
            Application.isMobilePlatform || Touchscreen.current != null;
#endif

        static readonly Color InkCol = new Color32(9, 23, 35, 168);
        static readonly Color InkStrong = new Color32(9, 23, 35, 210);
        static readonly Color AcidCol = new Color32(203, 255, 71, 225);
        static readonly Color AcidSoft = new Color32(203, 255, 71, 76);
        static readonly Color PaperCol = new Color32(243, 248, 239, 238);
        static readonly Color BorderSoft = new Color32(243, 248, 239, 96);

        // 独立触点 ID 跟踪（避免多指互相抢占）
        static int moveTouchId = -1;
        static Vector2 moveOrigin;
        static Vector2 moveCurrent;
        static float moveRadius = 110f;

        static int lookTouchId = -1;
        static Vector2 lookPrev;

        static int fireRightTouchId = -1;
        static int fireLeftTouchId = -1;
        static int tabTouchId = -1;

        static bool jumpQueued;
        static bool reloadQueued;
        static bool swapQueued;
        static bool grenadeQueued;
        static bool pauseQueued;

        // 屏幕像素坐标系（左下角为原点）下的按键矩形缓存，与 InputSystem 坐标一致
        static Rect btnFireRight;
        static Rect btnFireLeft;
        static Rect btnScope;
        static Rect btnJump;
        static Rect btnCrouch;
        static Rect btnReload;
        static Rect btnSwap;
        static Rect btnGrenade;
        static Rect btnTab;
        static Rect btnPause;

        static float lastLayoutW = -1f;
        static float lastLayoutH = -1f;
        static Rect lastSafe;
        static bool isTablet;

        static Texture2D circleTex;
        static Texture2D ringTex;
        static GUIStyle labelStyle;

        public static void Reset()
        {
            moveTouchId = -1;
            lookTouchId = -1;
            fireRightTouchId = -1;
            fireLeftTouchId = -1;
            tabTouchId = -1;
            Axis = Vector2.zero;
            LookDelta = Vector2.zero;
            Fire = false;
            Scope = false;
            Crouch = false;
            Sprint = false;
            JumpPressed = false;
            ReloadPressed = false;
            SwapPressed = false;
            GrenadePressed = false;
            TabHeld = false;
            PausePressed = false;
            jumpQueued = reloadQueued = swapQueued = grenadeQueued = pauseQueued = false;
        }

        public static void ClearOneShots()
        {
            JumpPressed = false;
            ReloadPressed = false;
            SwapPressed = false;
            GrenadePressed = false;
            PausePressed = false;
        }

        static void EnsureLayout()
        {
            float sw = Screen.width;
            float sh = Screen.height;
            Rect safe = Screen.safeArea;
            if (safe.width <= 1f || safe.height <= 1f) safe = new Rect(0, 0, sw, sh);

            if (Mathf.Approximately(sw, lastLayoutW) && Mathf.Approximately(sh, lastLayoutH) && safe == lastSafe)
                return;

            lastLayoutW = sw;
            lastLayoutH = sh;
            lastSafe = safe;

            float aspect = sh > 0f ? sw / sh : 1.77f;
            isTablet = aspect < 1.85f;

            float minDim = Mathf.Min(safe.width, safe.height);
            float pad = Mathf.Clamp(minDim * (isTablet ? 0.045f : 0.028f), 14f, 44f);
            float liftY = isTablet ? minDim * 0.055f : 0f;

            moveRadius = Mathf.Clamp(minDim * (isTablet ? 0.145f : 0.165f), 78f, 155f);

            float fireSize = Mathf.Clamp(minDim * (isTablet ? 0.17f : 0.195f), 92f, 168f);
            float subSize = Mathf.Clamp(minDim * (isTablet ? 0.11f : 0.125f), 62f, 108f);
            float topSize = Mathf.Clamp(minDim * (isTablet ? 0.088f : 0.098f), 50f, 84f);
            float gap = Mathf.Clamp(minDim * 0.022f, 10f, 22f);

            // 右下角：主开火大键
            btnFireRight = new Rect(
                safe.xMax - pad - fireSize,
                safe.yMin + pad + liftY + subSize * 0.18f,
                fireSize, fireSize);

            // 开镜（主开火左上方）
            btnScope = new Rect(
                btnFireRight.x - gap - subSize,
                btnFireRight.y + fireSize * 0.42f,
                subSize, subSize);

            // 跳跃（主开火正上方）
            btnJump = new Rect(
                btnFireRight.x + (fireSize - subSize) * 0.55f,
                btnFireRight.yMax + gap,
                subSize, subSize);

            // 下蹲（开镜正下方）
            btnCrouch = new Rect(
                btnScope.x - subSize * 0.15f,
                safe.yMin + pad + liftY,
                subSize * 0.92f, subSize * 0.92f);

            // 换弹（开镜左上侧）
            btnReload = new Rect(
                btnScope.x - gap - subSize * 0.88f,
                btnScope.y + subSize * 0.55f,
                subSize * 0.88f, subSize * 0.88f);

            // 左侧中上部：左手开火键（三指/四指）
            btnFireLeft = new Rect(
                safe.xMin + pad + minDim * 0.02f,
                safe.yMax - pad - topSize - subSize * 1.15f - gap,
                subSize * 0.95f, subSize * 0.95f);

            // 右侧中上部：切枪循环按钮
            btnSwap = new Rect(
                safe.xMax - pad - subSize * 0.95f,
                safe.yMax - pad - subSize * 0.95f - topSize * 0.25f,
                subSize * 0.95f, subSize * 0.72f);

            // 切枪左侧：手雷快捷按钮
            btnGrenade = new Rect(
                btnSwap.x - gap - subSize * 0.85f,
                btnSwap.y,
                subSize * 0.85f, btnSwap.height);

            // 左上角安全区：暂停菜单按钮
            btnPause = new Rect(
                safe.xMin + pad,
                safe.yMax - pad - topSize,
                topSize * 1.32f, topSize);

            // 菜单右侧：战绩/地图（TAB）按住按钮
            btnTab = new Rect(
                btnPause.xMax + gap,
                btnPause.y,
                topSize * 1.32f, topSize);
        }

        static bool HitAnyButton(Vector2 p, out int buttonId)
        {
            if (btnPause.Contains(p)) { buttonId = 7; return true; }
            if (btnTab.Contains(p)) { buttonId = 9; return true; }
            if (btnSwap.Contains(p)) { buttonId = 6; return true; }
            if (btnGrenade.Contains(p)) { buttonId = 8; return true; }
            if (btnFireRight.Contains(p)) { buttonId = 0; return true; }
            if (btnFireLeft.Contains(p)) { buttonId = 1; return true; }
            if (btnScope.Contains(p)) { buttonId = 2; return true; }
            if (btnJump.Contains(p)) { buttonId = 3; return true; }
            if (btnCrouch.Contains(p)) { buttonId = 4; return true; }
            if (btnReload.Contains(p)) { buttonId = 5; return true; }
            buttonId = -1;
            return false;
        }

        public static void Sample(bool active)
        {
            if (!active || !IsActive)
            {
                Reset();
                return;
            }

            EnsureLayout();
            var ts = Touchscreen.current;
            if (ts == null)
            {
                Axis = Vector2.zero;
                LookDelta = Vector2.zero;
                Fire = false;
                Sprint = false;
                JumpPressed = jumpQueued; jumpQueued = false;
                ReloadPressed = reloadQueued; reloadQueued = false;
                SwapPressed = swapQueued; swapQueued = false;
                GrenadePressed = grenadeQueued; grenadeQueued = false;
                TabHeld = false;
                PausePressed = pauseQueued; pauseQueued = false;
                return;
            }

            bool moveSeen = false;
            bool lookSeen = false;
            bool fireRightSeen = false;
            bool fireLeftSeen = false;
            bool tabSeen = false;
            Vector2 deltaSum = Vector2.zero;

            var touches = ts.touches;
            float halfW = Screen.width * 0.5f;

            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl t = touches[i];
                var phase = t.phase.ReadValue();
                if (phase == UnityEngine.InputSystem.TouchPhase.None) continue;

                int id = t.touchId.ReadValue();
                Vector2 pos = t.position.ReadValue();

                if (phase == UnityEngine.InputSystem.TouchPhase.Began)
                {
                    if (HitAnyButton(pos, out int btn))
                    {
                        switch (btn)
                        {
                            case 0: fireRightTouchId = id; fireRightSeen = true; break;
                            case 1: fireLeftTouchId = id; fireLeftSeen = true; break;
                            case 2: Scope = !Scope; break;
                            case 3: jumpQueued = true; break;
                            case 4: Crouch = !Crouch; break;
                            case 5: reloadQueued = true; break;
                            case 6: swapQueued = true; break;
                            case 7: pauseQueued = true; break;
                            case 8: grenadeQueued = true; break;
                            case 9: tabTouchId = id; tabSeen = true; break;
                        }
                        continue;
                    }

                    // 左半屏生成浮动摇杆
                    if (pos.x < halfW && moveTouchId < 0)
                    {
                        moveTouchId = id;
                        moveOrigin = pos;
                        moveCurrent = pos;
                        moveSeen = true;
                        continue;
                    }

                    // 右半屏划屏瞄准
                    if (pos.x >= halfW && lookTouchId < 0)
                    {
                        lookTouchId = id;
                        lookPrev = pos;
                        lookSeen = true;
                        continue;
                    }
                }
                else if (phase == UnityEngine.InputSystem.TouchPhase.Moved || phase == UnityEngine.InputSystem.TouchPhase.Stationary)
                {
                    if (id == fireRightTouchId) fireRightSeen = true;
                    else if (id == fireLeftTouchId) fireLeftSeen = true;
                    else if (id == tabTouchId) tabSeen = true;
                    else if (id == moveTouchId)
                    {
                        moveCurrent = pos;
                        moveSeen = true;
                    }
                    else if (id == lookTouchId)
                    {
                        deltaSum += pos - lookPrev;
                        lookPrev = pos;
                        lookSeen = true;
                    }
                }
                else if (phase == UnityEngine.InputSystem.TouchPhase.Ended || phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                {
                    if (id == fireRightTouchId) fireRightTouchId = -1;
                    if (id == fireLeftTouchId) fireLeftTouchId = -1;
                    if (id == tabTouchId) tabTouchId = -1;
                    if (id == moveTouchId) moveTouchId = -1;
                    if (id == lookTouchId) lookTouchId = -1;
                }
            }

            if (!fireRightSeen) fireRightTouchId = -1;
            if (!fireLeftSeen) fireLeftTouchId = -1;
            if (!tabSeen) tabTouchId = -1;
            Fire = fireRightSeen || fireLeftSeen;
            TabHeld = tabSeen;

            if (moveSeen && moveTouchId >= 0)
            {
                Vector2 raw = (moveCurrent - moveOrigin) / moveRadius;
                Axis = Vector2.ClampMagnitude(raw, 1f);
                Sprint = !Crouch && Axis.y > 0.82f;
            }
            else
            {
                moveTouchId = -1;
                Axis = Vector2.zero;
                Sprint = false;
            }

            if (lookSeen && lookTouchId >= 0)
            {
                float norm = Screen.dpi > 40f ? (160f / Screen.dpi) : (720f / Mathf.Max(480f, Mathf.Min(Screen.width, Screen.height)));
                // 转换为与鼠标像素 delta 相当的灵敏度区间
                LookDelta = deltaSum * (norm * 1.45f);
            }
            else
            {
                lookTouchId = -1;
                LookDelta = Vector2.zero;
            }

            JumpPressed = jumpQueued; jumpQueued = false;
            ReloadPressed = reloadQueued; reloadQueued = false;
            SwapPressed = swapQueued; swapQueued = false;
            GrenadePressed = grenadeQueued; grenadeQueued = false;
            PausePressed = pauseQueued; pauseQueued = false;
        }

        static void EnsureVisuals()
        {
            if (circleTex == null)
            {
                const int s = 128;
                circleTex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                ringTex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                float r = s * 0.5f;
                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                        float aFill = Mathf.Clamp01(r - d - 1f);
                        circleTex.SetPixel(x, y, new Color(1f, 1f, 1f, aFill));

                        float outer = Mathf.Clamp01(r - d);
                        float inner = Mathf.Clamp01(d - (r - 5f));
                        ringTex.SetPixel(x, y, new Color(1f, 1f, 1f, outer * inner));
                    }
                }
                circleTex.Apply();
                ringTex.Apply();
            }

            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    clipping = TextClipping.Overflow
                };
            }
        }

        static Rect ToGui(Rect screenRect)
        {
            return new Rect(screenRect.x, Screen.height - screenRect.yMax, screenRect.width, screenRect.height);
        }

        static void DrawCircleBtn(Rect screenRect, string text, bool active, bool primary = false)
        {
            Rect r = ToGui(screenRect);
            GUI.color = active ? AcidSoft : (primary ? InkStrong : InkCol);
            GUI.DrawTexture(r, circleTex);
            GUI.color = (active || primary) ? AcidCol : BorderSoft;
            GUI.DrawTexture(r, ringTex);
            GUI.color = Color.white;

            labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(r.height * (text.Length > 2 ? 0.24f : 0.34f)), 13, 30);
            labelStyle.normal.textColor = active ? AcidCol : PaperCol;
            GUI.Label(r, text, labelStyle);
        }

        static void DrawRectBtn(Rect screenRect, string text, bool active)
        {
            Rect r = ToGui(screenRect);
            GUI.color = active ? AcidSoft : InkCol;
            GUI.DrawTexture(r, Texture2D.whiteTexture);

            Color border = active ? AcidCol : BorderSoft;
            GUI.color = border;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, r.width, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, 2f, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - 2f, r.y, 2f, r.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(r.height * 0.34f), 13, 26);
            labelStyle.normal.textColor = active ? AcidCol : PaperCol;
            GUI.Label(r, text, labelStyle);
        }

        public static void DrawHud(Font cjkFont = null)
        {
            if (!IsActive || Event.current.type != EventType.Repaint) return;
            EnsureLayout();
            EnsureVisuals();
            if (cjkFont != null && labelStyle.font != cjkFont) labelStyle.font = cjkFont;

            // 浮动摇杆（仅触摸左半屏时显示；未触摸时显示微弱提示圆环）
            if (moveTouchId >= 0)
            {
                Rect baseR = ToGui(new Rect(moveOrigin.x - moveRadius, moveOrigin.y - moveRadius, moveRadius * 2f, moveRadius * 2f));
                GUI.color = InkCol;
                GUI.DrawTexture(baseR, circleTex);
                GUI.color = Sprint ? AcidCol : BorderSoft;
                GUI.DrawTexture(baseR, ringTex);

                Vector2 clamped = moveOrigin + Axis * moveRadius;
                float knob = moveRadius * 0.42f;
                Rect knobR = ToGui(new Rect(clamped.x - knob, clamped.y - knob, knob * 2f, knob * 2f));
                GUI.color = Sprint ? AcidCol : PaperCol;
                GUI.DrawTexture(knobR, circleTex);
                GUI.color = Color.white;
            }
            else
            {
                Rect safe = Screen.safeArea;
                if (safe.width <= 1f || safe.height <= 1f) safe = new Rect(0, 0, Screen.width, Screen.height);
                float hintR = moveRadius * 0.72f;
                float pad = isTablet ? 70f : 48f;
                Vector2 center = new Vector2(safe.xMin + pad + hintR, safe.yMin + pad + hintR);
                Rect baseR = ToGui(new Rect(center.x - hintR, center.y - hintR, hintR * 2f, hintR * 2f));
                GUI.color = new Color(BorderSoft.r, BorderSoft.g, BorderSoft.b, 0.22f);
                GUI.DrawTexture(baseR, ringTex);
                GUI.color = Color.white;
            }

            DrawCircleBtn(btnFireRight, "FIRE", Fire, true);
            DrawCircleBtn(btnFireLeft, "开火", fireLeftTouchId >= 0);
            DrawCircleBtn(btnScope, "ADS", Scope);
            DrawCircleBtn(btnJump, "跳", false);
            DrawCircleBtn(btnCrouch, "蹲", Crouch);
            DrawCircleBtn(btnReload, "R", false);
            DrawRectBtn(btnSwap, "换枪", false);
            DrawRectBtn(btnGrenade, "雷", false);
            DrawRectBtn(btnPause, "菜单", false);
            DrawRectBtn(btnTab, "战绩", TabHeld);
        }
    }
}
