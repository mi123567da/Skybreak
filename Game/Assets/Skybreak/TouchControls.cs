using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.EnhancedTouch;
using EnhancedTouchApi = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Skybreak
{
    /// <summary>
    /// 手机 + 平板自适应多点触控控制器（三层输入保险：EnhancedTouch -> Touchscreen -> Pointer）。
    /// 支持未跟踪手指自动接管（防漏 Began 帧）、按住开火跟瞄/压枪、固定+浮动摇杆与安全区自适应。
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
        public static bool HasActiveTouch => curActiveCount > 0;

        public static bool IsActive =>
#if UNITY_ANDROID || UNITY_IOS
            true;
#else
            Application.isMobilePlatform || Touchscreen.current != null;
#endif

        static readonly Color InkCol = new Color32(9, 23, 35, 172);
        static readonly Color InkStrong = new Color32(9, 23, 35, 214);
        static readonly Color AcidCol = new Color32(203, 255, 71, 232);
        static readonly Color AcidSoft = new Color32(203, 255, 71, 88);
        static readonly Color PaperCol = new Color32(243, 248, 239, 242);
        static readonly Color BorderSoft = new Color32(243, 248, 239, 112);

        const int MaxTrackedFingers = 16;
        const int PointerFallbackId = 9001;
        const float ButtonHitPad = 8f;
        const float MoveDeadzone = 0.08f;
        const float SprintThreshold = 0.84f;
        const float FireDragDeadzone = 2f;

        // 零 GC 预分配上一帧/当前帧活跃手指集合（防漏 Began 帧）
        static readonly int[] prevActiveIds = new int[MaxTrackedFingers];
        static readonly int[] curActiveIds = new int[MaxTrackedFingers];
        static int prevActiveCount;
        static int curActiveCount;

        // 独立触点 ID 跟踪（避免多指互相抢占）
        static int moveTouchId = -1;
        static Vector2 moveOrigin;
        static Vector2 moveCurrent;
        static Vector2 idleStickCenter;
        static float moveRadius = 110f;

        static int lookTouchId = -1;
        static Vector2 lookPrev;

        static int fireRightTouchId = -1;
        static Vector2 fireRightPrev;
        static int fireLeftTouchId = -1;
        static int tabTouchId = -1;

        static bool jumpQueued;
        static bool reloadQueued;
        static bool swapQueued;
        static bool grenadeQueued;
        static bool pauseQueued;

        // 瞬时视觉高亮计数（用于单次点击按键实时亮绿反馈）
        static float jumpFlash;
        static float reloadFlash;
        static float swapFlash;
        static float grenadeFlash;
        static float pauseFlash;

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
        static ScreenOrientation lastOrientation;
        static bool isTablet;
        static bool menuPointerWasDown;
        static Vector2 menuLastScreenPos;

        static Texture2D circleTex;
        static Texture2D ringTex;
        static GUIStyle labelStyle;

        public static void EnsureEnabled()
        {
#if UNITY_ANDROID || UNITY_IOS
            if (!EnhancedTouchSupport.enabled)
                EnhancedTouchSupport.Enable();
#if ENABLE_LEGACY_INPUT_MANAGER
            UnityEngine.Input.simulateMouseWithTouches = true;
#endif
#else
            if (IsActive && !EnhancedTouchSupport.enabled)
                EnhancedTouchSupport.Enable();
#endif
        }

        public static void ResetMenuPointer()
        {
            menuPointerWasDown = false;
        }

        /// <summary>
        /// 菜单 / 新手引导 / 结算界面专用原生触控采样（四层兜底：EnhancedTouch -> Touchscreen -> Legacy Input.GetTouch -> Pointer）。
        /// 坐标为屏幕像素坐标（左下角为原点）。
        /// </summary>
        public static bool SampleMenuPointer(out Vector2 screenPos, out bool down, out bool held, out bool up)
        {
            EnsureEnabled();
            bool activeNow = false;
            bool rawBegan = false;
            Vector2 pos = menuLastScreenPos;

            if (EnhancedTouchSupport.enabled)
            {
                var activeTouches = EnhancedTouchApi.activeTouches;
                for (int i = 0; i < activeTouches.Count; i++)
                {
                    var t = activeTouches[i];
                    var phase = t.phase;
                    if (phase == UnityEngine.InputSystem.TouchPhase.Ended ||
                        phase == UnityEngine.InputSystem.TouchPhase.Canceled ||
                        phase == UnityEngine.InputSystem.TouchPhase.None)
                        continue;
                    bool isBegan = t.began || phase == UnityEngine.InputSystem.TouchPhase.Began;
                    if (!activeNow || isBegan)
                    {
                        activeNow = true;
                        rawBegan = isBegan;
                        pos = t.screenPosition;
                        if (isBegan) break;
                    }
                }
            }

            if (!activeNow)
            {
                var ts = Touchscreen.current;
                if (ts != null)
                {
                    var touches = ts.touches;
                    for (int i = 0; i < touches.Count; i++)
                    {
                        TouchControl t = touches[i];
                        var phase = t.phase.ReadValue();
                        bool pressed = t.press.isPressed || t.isInProgress;
                        if (!pressed || phase == UnityEngine.InputSystem.TouchPhase.Ended ||
                            phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                            continue;
                        bool isBegan = phase == UnityEngine.InputSystem.TouchPhase.Began;
                        if (!activeNow || isBegan)
                        {
                            activeNow = true;
                            rawBegan = isBegan;
                            pos = t.position.ReadValue();
                            if (isBegan) break;
                        }
                    }
                }
            }

#if ENABLE_LEGACY_INPUT_MANAGER
            if (!activeNow && UnityEngine.Input.touchCount > 0)
            {
                for (int i = 0; i < UnityEngine.Input.touchCount; i++)
                {
                    var lt = UnityEngine.Input.GetTouch(i);
                    if (lt.phase == UnityEngine.TouchPhase.Ended || lt.phase == UnityEngine.TouchPhase.Canceled)
                        continue;
                    bool isBegan = lt.phase == UnityEngine.TouchPhase.Began;
                    if (!activeNow || isBegan)
                    {
                        activeNow = true;
                        rawBegan = isBegan;
                        pos = lt.position;
                        if (isBegan) break;
                    }
                }
            }
#endif

            if (!activeNow)
            {
                var ptr = Pointer.current;
                if (ptr != null && ptr.press.isPressed)
                {
                    activeNow = true;
                    rawBegan = ptr.press.wasPressedThisFrame;
                    pos = ptr.position.ReadValue();
                }
            }

            if (activeNow) menuLastScreenPos = pos;
            down = activeNow && (!menuPointerWasDown || rawBegan);
            held = activeNow;
            up = !activeNow && menuPointerWasDown;
            menuPointerWasDown = activeNow;
            screenPos = pos;
            return down || held || up;
        }

        public static void Reset()
        {
            moveTouchId = -1;
            lookTouchId = -1;
            fireRightTouchId = -1;
            fireLeftTouchId = -1;
            tabTouchId = -1;
            prevActiveCount = 0;
            curActiveCount = 0;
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
            jumpFlash = reloadFlash = swapFlash = grenadeFlash = pauseFlash = 0f;
        }

        public static void ClearOneShots()
        {
            JumpPressed = false;
            ReloadPressed = false;
            SwapPressed = false;
            GrenadePressed = false;
            PausePressed = false;
        }

        static bool WasTrackedLastFrame(int id)
        {
            for (int i = 0; i < prevActiveCount; i++)
            {
                if (prevActiveIds[i] == id) return true;
            }
            return false;
        }

        static void RecordActiveId(int id)
        {
            for (int i = 0; i < curActiveCount; i++)
            {
                if (curActiveIds[i] == id) return;
            }
            if (curActiveCount < MaxTrackedFingers)
                curActiveIds[curActiveCount++] = id;
        }

        static void EnsureLayout()
        {
            float sw = Screen.width;
            float sh = Screen.height;
            Rect safe = Screen.safeArea;
            if (safe.width <= 1f || safe.height <= 1f) safe = new Rect(0, 0, sw, sh);
            var orient = Screen.orientation;

            if (Mathf.Approximately(sw, lastLayoutW) && Mathf.Approximately(sh, lastLayoutH) &&
                safe == lastSafe && orient == lastOrientation)
                return;

            lastLayoutW = sw;
            lastLayoutH = sh;
            lastSafe = safe;
            lastOrientation = orient;

            float aspect = sh > 0f ? sw / sh : 1.77f;
            isTablet = aspect < 1.85f;

            float minDim = Mathf.Min(safe.width, safe.height);
            float pad = Mathf.Clamp(minDim * (isTablet ? 0.045f : 0.028f), 14f, 44f);
            float liftY = isTablet ? minDim * 0.055f : 0f;

            moveRadius = Mathf.Clamp(minDim * (isTablet ? 0.145f : 0.165f), 78f, 155f);
            idleStickCenter = new Vector2(
                safe.xMin + pad + moveRadius * 1.08f,
                safe.yMin + pad + liftY + moveRadius * 1.02f);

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
                safe.xMax - pad - subSize * 1.05f,
                safe.yMax - pad - subSize * 0.95f - topSize * 0.25f,
                subSize * 1.05f, subSize * 0.72f);

            // 切枪左侧：手雷快捷按钮
            btnGrenade = new Rect(
                btnSwap.x - gap - subSize * 0.92f,
                btnSwap.y,
                subSize * 0.92f, btnSwap.height);

            // 左上角安全区：暂停菜单按钮
            btnPause = new Rect(
                safe.xMin + pad,
                safe.yMax - pad - topSize,
                topSize * 1.32f, topSize);

            // 菜单右侧：地图/战绩（TAB）按住按钮
            btnTab = new Rect(
                btnPause.xMax + gap,
                btnPause.y,
                topSize * 1.32f, topSize);
        }

        static bool ContainsExpanded(Rect r, Vector2 p, float pad)
        {
            return p.x >= r.xMin - pad && p.x <= r.xMax + pad &&
                   p.y >= r.yMin - pad && p.y <= r.yMax + pad;
        }

        static bool HitAnyButton(Vector2 p, out int buttonId)
        {
            if (ContainsExpanded(btnPause, p, ButtonHitPad)) { buttonId = 7; return true; }
            if (ContainsExpanded(btnTab, p, ButtonHitPad)) { buttonId = 9; return true; }
            if (ContainsExpanded(btnSwap, p, ButtonHitPad)) { buttonId = 6; return true; }
            if (ContainsExpanded(btnGrenade, p, ButtonHitPad)) { buttonId = 8; return true; }
            if (ContainsExpanded(btnFireRight, p, ButtonHitPad)) { buttonId = 0; return true; }
            if (ContainsExpanded(btnFireLeft, p, ButtonHitPad)) { buttonId = 1; return true; }
            if (ContainsExpanded(btnScope, p, ButtonHitPad)) { buttonId = 2; return true; }
            if (ContainsExpanded(btnJump, p, ButtonHitPad)) { buttonId = 3; return true; }
            if (ContainsExpanded(btnCrouch, p, ButtonHitPad)) { buttonId = 4; return true; }
            if (ContainsExpanded(btnReload, p, ButtonHitPad)) { buttonId = 5; return true; }
            buttonId = -1;
            return false;
        }

        static void ProcessActiveFinger(
            int id, Vector2 pos, Vector2 delta, bool isNewDown, float halfW,
            ref bool moveSeen, ref bool lookSeen, ref bool fireRightSeen,
            ref bool fireLeftSeen, ref bool tabSeen, ref Vector2 deltaSum)
        {
            RecordActiveId(id);

            if (isNewDown)
            {
                if (HitAnyButton(pos, out int btn))
                {
                    switch (btn)
                    {
                        case 0:
                            fireRightTouchId = id;
                            fireRightPrev = pos;
                            fireRightSeen = true;
                            break;
                        case 1:
                            fireLeftTouchId = id;
                            fireLeftSeen = true;
                            break;
                        case 2:
                            Scope = !Scope;
                            break;
                        case 3:
                            jumpQueued = true;
                            jumpFlash = 0.14f;
                            break;
                        case 4:
                            Crouch = !Crouch;
                            break;
                        case 5:
                            reloadQueued = true;
                            reloadFlash = 0.14f;
                            break;
                        case 6:
                            swapQueued = true;
                            swapFlash = 0.14f;
                            break;
                        case 7:
                            pauseQueued = true;
                            pauseFlash = 0.14f;
                            break;
                        case 8:
                            grenadeQueued = true;
                            grenadeFlash = 0.14f;
                            break;
                        case 9:
                            tabTouchId = id;
                            tabSeen = true;
                            break;
                    }
                    return;
                }

                // 左半屏空白处生成浮动摇杆
                if (pos.x < halfW && moveTouchId < 0)
                {
                    moveTouchId = id;
                    moveOrigin = pos;
                    moveCurrent = pos;
                    moveSeen = true;
                    return;
                }

                // 右半屏空白处划屏瞄准
                if (pos.x >= halfW && lookTouchId < 0)
                {
                    lookTouchId = id;
                    lookPrev = pos;
                    lookSeen = true;
                    return;
                }
            }

            if (id == fireRightTouchId)
            {
                fireRightSeen = true;
                Vector2 move = pos - fireRightPrev;
                if (move.sqrMagnitude > FireDragDeadzone * FireDragDeadzone)
                {
                    deltaSum += move;
                    fireRightPrev = pos;
                }
                else if (delta.sqrMagnitude > FireDragDeadzone * FireDragDeadzone)
                {
                    deltaSum += delta;
                    fireRightPrev = pos;
                }
            }
            else if (id == fireLeftTouchId)
            {
                fireLeftSeen = true;
            }
            else if (id == tabTouchId)
            {
                tabSeen = true;
            }
            else if (id == moveTouchId)
            {
                moveCurrent = pos;
                moveSeen = true;
            }
            else if (id == lookTouchId)
            {
                Vector2 move = pos - lookPrev;
                if (move.sqrMagnitude < 0.0001f && delta.sqrMagnitude > 0.0001f)
                    move = delta;
                deltaSum += move;
                lookPrev = pos;
                lookSeen = true;
            }
        }

        static void ReleaseFinger(int id)
        {
            if (id == fireRightTouchId) fireRightTouchId = -1;
            if (id == fireLeftTouchId) fireLeftTouchId = -1;
            if (id == tabTouchId) tabTouchId = -1;
            if (id == moveTouchId) moveTouchId = -1;
            if (id == lookTouchId) lookTouchId = -1;
        }

        public static void Sample(bool active)
        {
            if (!active || !IsActive)
            {
                Reset();
                return;
            }

            EnsureEnabled();
            EnsureLayout();

            float dt = Time.unscaledDeltaTime;
            if (jumpFlash > 0f) jumpFlash = Mathf.Max(0f, jumpFlash - dt);
            if (reloadFlash > 0f) reloadFlash = Mathf.Max(0f, reloadFlash - dt);
            if (swapFlash > 0f) swapFlash = Mathf.Max(0f, swapFlash - dt);
            if (grenadeFlash > 0f) grenadeFlash = Mathf.Max(0f, grenadeFlash - dt);
            if (pauseFlash > 0f) pauseFlash = Mathf.Max(0f, pauseFlash - dt);

            bool moveSeen = false;
            bool lookSeen = false;
            bool fireRightSeen = false;
            bool fireLeftSeen = false;
            bool tabSeen = false;
            Vector2 deltaSum = Vector2.zero;
            float halfW = Screen.width * 0.5f;

            curActiveCount = 0;
            bool anyTouchSampled = false;

            // 第一通道：Unity EnhancedTouch（主通道）
            if (EnhancedTouchSupport.enabled)
            {
                var activeTouches = EnhancedTouchApi.activeTouches;
                int count = activeTouches.Count;
                if (count > 0)
                {
                    anyTouchSampled = true;
                    for (int i = 0; i < count; i++)
                    {
                        var t = activeTouches[i];
                        var phase = t.phase;
                        int id = t.finger != null ? t.finger.index : i;
                        if (phase == UnityEngine.InputSystem.TouchPhase.Ended ||
                            phase == UnityEngine.InputSystem.TouchPhase.Canceled ||
                            phase == UnityEngine.InputSystem.TouchPhase.None)
                        {
                            ReleaseFinger(id);
                            continue;
                        }

                        bool isNewDown = t.began || phase == UnityEngine.InputSystem.TouchPhase.Began || !WasTrackedLastFrame(id);
                        ProcessActiveFinger(
                            id, t.screenPosition, t.delta, isNewDown, halfW,
                            ref moveSeen, ref lookSeen, ref fireRightSeen,
                            ref fireLeftSeen, ref tabSeen, ref deltaSum);
                    }
                }
            }

            // 第二通道兜底：Touchscreen.current 原始触点
            if (!anyTouchSampled)
            {
                var ts = Touchscreen.current;
                if (ts != null)
                {
                    var touches = ts.touches;
                    for (int i = 0; i < touches.Count; i++)
                    {
                        TouchControl t = touches[i];
                        var phase = t.phase.ReadValue();
                        bool pressed = t.press.isPressed || t.isInProgress;
                        int rawId = t.touchId.ReadValue();
                        int id = rawId > 0 ? (1000 + rawId) : (1000 + i);

                        if (!pressed || phase == UnityEngine.InputSystem.TouchPhase.Ended ||
                            phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                        {
                            ReleaseFinger(id);
                            continue;
                        }

                        anyTouchSampled = true;
                        Vector2 pos = t.position.ReadValue();
                        Vector2 delta = t.delta.ReadValue();
                        bool isNewDown = phase == UnityEngine.InputSystem.TouchPhase.Began || !WasTrackedLastFrame(id);
                        ProcessActiveFinger(
                            id, pos, delta, isNewDown, halfW,
                            ref moveSeen, ref lookSeen, ref fireRightSeen,
                            ref fireLeftSeen, ref tabSeen, ref deltaSum);
                    }
                }
            }

#if ENABLE_LEGACY_INPUT_MANAGER
            // 第三通道兜底：Android 原生 Legacy Input.GetTouch 多点触控直通
            if (!anyTouchSampled && UnityEngine.Input.touchCount > 0)
            {
                int legacyCount = UnityEngine.Input.touchCount;
                for (int i = 0; i < legacyCount; i++)
                {
                    var lt = UnityEngine.Input.GetTouch(i);
                    int id = 2000 + lt.fingerId;
                    if (lt.phase == UnityEngine.TouchPhase.Ended || lt.phase == UnityEngine.TouchPhase.Canceled)
                    {
                        ReleaseFinger(id);
                        continue;
                    }
                    anyTouchSampled = true;
                    bool isNewDown = lt.phase == UnityEngine.TouchPhase.Began || !WasTrackedLastFrame(id);
                    ProcessActiveFinger(
                        id, lt.position, lt.deltaPosition, isNewDown, halfW,
                        ref moveSeen, ref lookSeen, ref fireRightSeen,
                        ref fireLeftSeen, ref tabSeen, ref deltaSum);
                }
            }
#endif

            // 第四通道兜底：Pointer.current 非鼠标主指针（兼容触控笔等，严禁拦截外接物理鼠标）
            if (!anyTouchSampled)
            {
                var ptr = Pointer.current;
                if (ptr != null && !(ptr is Mouse) && ptr.press.isPressed)
                {
                    Vector2 pos = ptr.position.ReadValue();
                    Vector2 delta = ptr.delta.ReadValue();
                    bool isNewDown = ptr.press.wasPressedThisFrame || !WasTrackedLastFrame(PointerFallbackId);
                    ProcessActiveFinger(
                        PointerFallbackId, pos, delta, isNewDown, halfW,
                        ref moveSeen, ref lookSeen, ref fireRightSeen,
                        ref fireLeftSeen, ref tabSeen, ref deltaSum);
                }
            }

            // 交换帧间活跃手指集合
            prevActiveCount = curActiveCount;
            for (int i = 0; i < curActiveCount; i++)
                prevActiveIds[i] = curActiveIds[i];

            if (!fireRightSeen) fireRightTouchId = -1;
            if (!fireLeftSeen) fireLeftTouchId = -1;
            if (!tabSeen) tabTouchId = -1;
            Fire = fireRightSeen || fireLeftSeen;
            TabHeld = tabSeen;

            if (moveSeen && moveTouchId >= 0)
            {
                Vector2 raw = (moveCurrent - moveOrigin) / moveRadius;
                float mag = raw.magnitude;
                if (mag < MoveDeadzone)
                {
                    Axis = Vector2.zero;
                    Sprint = false;
                }
                else
                {
                    float scaled = Mathf.Clamp01((mag - MoveDeadzone) / (1f - MoveDeadzone));
                    Axis = (raw / mag) * scaled;
                    Sprint = !Crouch && Axis.y > SprintThreshold;
                }
            }
            else
            {
                moveTouchId = -1;
                Axis = Vector2.zero;
                Sprint = false;
            }

            if ((lookSeen && lookTouchId >= 0) || (fireRightSeen && fireRightTouchId >= 0))
            {
                // DPI 与屏幕短边归一化：划过 1/3 屏约转 90°–120°
                float screenRef = Mathf.Max(480f, Screen.width * 0.333f);
                float dpiScale = Screen.dpi > 40f ? (160f / Screen.dpi) : (320f / screenRef);
                float targetGain = Mathf.Clamp((105f / 0.105f) / screenRef, 0.9f, 3.8f);
                LookDelta = deltaSum * Mathf.Lerp(dpiScale * 1.65f, targetGain, 0.35f);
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

            labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(r.height * (text.Length >= 2 ? 0.27f : 0.34f)), 13, 28);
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

            labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(r.height * 0.33f), 13, 26);
            labelStyle.normal.textColor = active ? AcidCol : PaperCol;
            GUI.Label(r, text, labelStyle);
        }

        public static void DrawHud(Font cjkFont = null)
        {
            if (!IsActive || Event.current.type != EventType.Repaint) return;
            EnsureLayout();
            EnsureVisuals();
            if (cjkFont != null && labelStyle.font != cjkFont) labelStyle.font = cjkFont;

            // 固定 + 浮动左摇杆：未触摸时显示清晰半透明底盘与摇杆头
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
                float r = moveRadius * 0.88f;
                Rect baseR = ToGui(new Rect(idleStickCenter.x - r, idleStickCenter.y - r, r * 2f, r * 2f));
                GUI.color = new Color(InkCol.r, InkCol.g, InkCol.b, 0.42f);
                GUI.DrawTexture(baseR, circleTex);
                GUI.color = new Color(BorderSoft.r, BorderSoft.g, BorderSoft.b, 0.48f);
                GUI.DrawTexture(baseR, ringTex);

                float knob = r * 0.36f;
                Rect knobR = ToGui(new Rect(idleStickCenter.x - knob, idleStickCenter.y - knob, knob * 2f, knob * 2f));
                GUI.color = new Color(PaperCol.r, PaperCol.g, PaperCol.b, 0.52f);
                GUI.DrawTexture(knobR, circleTex);
                GUI.color = Color.white;
            }

            DrawCircleBtn(btnFireRight, "开火", fireRightTouchId >= 0 || Fire, true);
            DrawCircleBtn(btnFireLeft, "左火", fireLeftTouchId >= 0);
            DrawCircleBtn(btnScope, "开镜", Scope);
            DrawCircleBtn(btnJump, "跳", jumpFlash > 0f);
            bool slideCue = Sprint && !Crouch;
            DrawCircleBtn(btnCrouch, slideCue ? "滑铲" : "蹲", Crouch || slideCue);
            DrawCircleBtn(btnReload, "换弹", reloadFlash > 0f);
            DrawRectBtn(btnSwap, "换枪", swapFlash > 0f);
            DrawRectBtn(btnGrenade, "手雷", grenadeFlash > 0f);
            DrawRectBtn(btnPause, "菜单", pauseFlash > 0f);
            DrawRectBtn(btnTab, "地图", TabHeld);
        }
    }
}
