using System;

namespace Skybreak
{
    // 跳跃缓冲（110ms）与土狼时间（100ms）轻量状态机，纯值类型无 GC 分配，客户端与主机保持一致。
    public struct JumpAssist
    {
        public const float BufferWindow = 0.11f;
        public const float CoyoteWindow = 0.10f;

        float bufferTimer;
        float coyoteTimer;

        public float BufferTimer => bufferTimer;
        public float CoyoteTimer => coyoteTimer;

        public void Reset()
        {
            bufferTimer = 0f;
            coyoteTimer = 0f;
        }

        // 每帧在垂直运动前调用；触发起跳时立刻清零两个计时器，彻底杜绝二段跳。
        public bool Step(bool grounded, bool jumpPressed, float dt)
        {
            float step = FeelSpring.SafeDt(dt);

            if (jumpPressed)
                bufferTimer = BufferWindow;
            else if (bufferTimer > 0f)
                bufferTimer = Math.Max(0f, bufferTimer - step);

            if (grounded)
                coyoteTimer = CoyoteWindow;
            else if (coyoteTimer > 0f)
                coyoteTimer = Math.Max(0f, coyoteTimer - step);

            if (bufferTimer > 0f && coyoteTimer > 0f)
            {
                bufferTimer = 0f;
                coyoteTimer = 0f;
                return true;
            }
            return false;
        }
    }

    // 战术滑铲 2.0 轻量状态机（纯值类型零 GC）：0.48s 高速滑铲 + 1.15s 冷却 + 80ms 斜坡微离地宽容 + 1.14× 滑跳动量继承。
    public struct SlideAssist
    {
        public const float Duration = 0.48f;
        public const float CooldownDuration = 1.15f;
        public const float MinTriggerSpeed = 6.2f;
        public const float StartSpeed = 11.2f;
        public const float EndSpeed = 3.85f;
        public const float JumpBoostFactor = 1.14f;
        public const float MaxJumpBoostSpeed = 12.2f;
        public const float GraceAirWindow = 0.08f;

        float remaining;
        float cooldown;
        float airGrace;
        float jumpBoostSpeed;
        float dirX;
        float dirZ;
        bool wasCrouch;
        bool justSlideJumped;

        public bool Active => remaining > 0f;
        public float Remaining => remaining;
        public float Cooldown => cooldown;
        public float DirX => dirX;
        public float DirZ => dirZ;
        public float JumpBoostSpeed => jumpBoostSpeed;
        public bool JustSlideJumped => justSlideJumped;
        public float Progress => remaining > 0f ? FeelSpring.Clamp01(1f - remaining / Duration) : 0f;

        public void Reset()
        {
            remaining = 0f;
            cooldown = 0f;
            airGrace = 0f;
            jumpBoostSpeed = 0f;
            dirX = 0f;
            dirZ = 0f;
            wasCrouch = false;
            justSlideJumped = false;
        }

        public void Cancel()
        {
            remaining = 0f;
            airGrace = 0f;
            jumpBoostSpeed = 0f;
            justSlideJumped = false;
        }

        public bool Step(bool grounded, bool crouchPressed, bool jumpTriggered, float moveX, float moveZ, float dt, out float speed)
        {
            float step = FeelSpring.SafeDt(dt);
            if (!FeelSpring.Finite(moveX)) moveX = 0f;
            if (!FeelSpring.Finite(moveZ)) moveZ = 0f;
            justSlideJumped = false;
            jumpBoostSpeed = 0f;
            if (cooldown > 0f) cooldown = Math.Max(0f, cooldown - step);

            if (jumpTriggered && remaining > 0f)
            {
                float tJump = FeelSpring.Clamp01(remaining / Duration);
                float curSpeed = EndSpeed + (StartSpeed - EndSpeed) * (tJump * tJump);
                jumpBoostSpeed = Math.Min(curSpeed * JumpBoostFactor, MaxJumpBoostSpeed);
                justSlideJumped = true;
                remaining = 0f;
                airGrace = 0f;
                wasCrouch = crouchPressed;
                speed = 0f;
                return false;
            }

            bool started = false;
            if (remaining <= 0f)
            {
                airGrace = 0f;
                float hSpeed = (float)Math.Sqrt(moveX * moveX + moveZ * moveZ);
                if (grounded && crouchPressed && !wasCrouch && cooldown <= 0f && hSpeed >= MinTriggerSpeed)
                {
                    dirX = moveX / hSpeed;
                    dirZ = moveZ / hSpeed;
                    remaining = Duration;
                    cooldown = CooldownDuration;
                    started = true;
                }
            }
            else
            {
                airGrace = grounded ? 0f : airGrace + step;
                if (airGrace > GraceAirWindow || (!crouchPressed && remaining < Duration * 0.65f))
                {
                    remaining = 0f;
                    airGrace = 0f;
                }
                else
                {
                    remaining = Math.Max(0f, remaining - step);
                }
            }

            wasCrouch = crouchPressed;
            if (remaining > 0f)
            {
                float t = FeelSpring.Clamp01(remaining / Duration);
                speed = EndSpeed + (StartSpeed - EndSpeed) * (t * t);
            }
            else
            {
                speed = 0f;
            }
            return started;
        }
    }

    // 按武器区分的视角冲击参数（角频率决定刚度 k = w^2 与临界阻尼 c = 2w）。
    public readonly struct WeaponKickProfile
    {
        public readonly float PitchImpulse;   // 负值代表视角向上抬起 (deg/s)
        public readonly float PitchFrequency; // 俯仰临界阻尼角频率 (rad/s)
        public readonly float YawImpulse;     // 水平微侧偏幅值 (deg/s)
        public readonly float YawFrequency;   // 偏航临界阻尼角频率 (rad/s)

        public WeaponKickProfile(float pitchImpulse, float pitchFrequency, float yawImpulse, float yawFrequency)
        {
            PitchImpulse = pitchImpulse;
            PitchFrequency = pitchFrequency;
            YawImpulse = yawImpulse;
            YawFrequency = yawFrequency;
        }
    }

    // 按武器定位区分的弹道散布、连射热度与后坐力偏移参数（AX-30 / SG-7 / VX-45 / MR-12 / SR-9 / P-19）。
    public readonly struct WeaponBallistics
    {
        public readonly float HipSpread, AdsSpread, MoveSpread, AirSpread, CrouchScale;
        public readonly float HeatPerShot, HeatDecayPerSec, MaxHeatSpread;
        public readonly float MaxRecoilPitch, MaxRecoilYaw, AdsRecoilScale;
        public readonly int SteadyShots;

        public WeaponBallistics(float hipSpread, float adsSpread, float moveSpread, float airSpread, float crouchScale,
            float heatPerShot, float heatDecayPerSec, int steadyShots, float maxHeatSpread,
            float maxRecoilPitch, float maxRecoilYaw, float adsRecoilScale)
        {
            HipSpread = hipSpread;
            AdsSpread = adsSpread;
            MoveSpread = moveSpread;
            AirSpread = airSpread;
            CrouchScale = crouchScale;
            HeatPerShot = heatPerShot;
            HeatDecayPerSec = heatDecayPerSec;
            SteadyShots = steadyShots;
            MaxHeatSpread = maxHeatSpread;
            MaxRecoilPitch = maxRecoilPitch;
            MaxRecoilYaw = maxRecoilYaw;
            AdsRecoilScale = adsRecoilScale;
        }
    }

    // 1D 临界阻尼 Hookean 弹簧（x'' + 2w x' + w^2 x = 0）的解析步进求解器。
    // 任意帧率下精确一致、无数值发散、无回弹过冲，绝不产生 NaN。
    public struct CriticallyDampedSpring
    {
        public float Position;
        public float Velocity;
        public float Frequency;

        public void Reset(float frequency = 20f)
        {
            Position = 0f;
            Velocity = 0f;
            Frequency = Math.Max(1f, FeelSpring.SafeFinite(frequency, 20f));
        }

        public void AddImpulse(float velocityDelta, float frequency, float maxVelocity = 400f)
        {
            if (!FeelSpring.Finite(velocityDelta)) return;
            float fallback = Frequency > 0f ? Frequency : 20f;
            Frequency = Math.Max(1f, FeelSpring.SafeFinite(frequency, fallback));
            float limit = Math.Max(1f, FeelSpring.SafeFinite(maxVelocity, 400f));
            Velocity = FeelSpring.Clamp(FeelSpring.SafeFinite(Velocity, 0f) + velocityDelta, -limit, limit);
        }

        public void Step(float dt, float minPos, float maxPos)
        {
            float step = FeelSpring.SafeDt(dt);
            if (step <= 0f) return;

            float w = Math.Max(1f, FeelSpring.SafeFinite(Frequency, 20f));
            double x0 = FeelSpring.SafeFinite(Position, 0f);
            double v0 = FeelSpring.SafeFinite(Velocity, 0f);

            if (Math.Abs(x0) < 1e-6 && Math.Abs(v0) < 1e-5)
            {
                Position = 0f;
                Velocity = 0f;
                return;
            }

            double decay = Math.Exp(-w * step);
            double coeff = v0 + w * x0;
            double x = decay * (x0 + coeff * step);
            double v = decay * (v0 - w * coeff * step);

            if (x < minPos)
            {
                x = minPos;
                if (v < 0.0) v = 0.0;
            }
            else if (x > maxPos)
            {
                x = maxPos;
                if (v > 0.0) v = 0.0;
            }

            if (Math.Abs(x) < 1e-5 && Math.Abs(v) < 1e-4)
            {
                Position = 0f;
                Velocity = 0f;
                return;
            }

            Position = (float)x;
            Velocity = (float)v;
        }
    }

    // 分离式 FPS 手感引擎：FOV 焦距比 ADS 灵敏度 + 临界阻尼视角冲击 + 高处落地微沉。
    // 仅产出视觉呈现偏移量，绝不改写玩家逻辑视角（me.pitch / me.yaw），不影响射线命中判定。
    public sealed class FeelSpring
    {
        public const float LandingSpeedThreshold = 5.5f;
        public const float LandingMaxSpeed = 15.0f;
        public const float LandingFrequency = 18.0f;
        public const float LandingMaxDip = 0.16f;
        public const float ExplosionShakeRadius = 14.0f;
        public const float SlideFovBoost = 4.2f;
        public const float SlideMaxRoll = 3.2f;

        const double HalfDegToRad = Math.PI / 360.0;

        static readonly WeaponKickProfile[] Profiles =
        {
            new WeaponKickProfile(-96f, 21f, 30f, 22f),  // 0: AX-30 自动步枪（扎实上跳 + 适度水平微偏）
            new WeaponKickProfile(-185f, 14f, 48f, 15f), // 1: SG-7  霰弹枪（沉重爆发 + 震散横偏）
            new WeaponKickProfile(-72f, 27f, 38f, 26f),  // 2: VX-45 冲锋枪（高频连射爬升 + 灵动左右摆动）
            new WeaponKickProfile(-152f, 18f, 24f, 20f), // 3: MR-12 精确步枪（利落重上抬 + 紧凑水平偏）
            new WeaponKickProfile(-215f, 13f, 32f, 16f), // 4: SR-9  栓动狙击枪（炮感重后坐 + 拉栓微偏）
            new WeaponKickProfile(-78f, 24f, 24f, 24f),  // 5: P-19  战术手枪（清脆上跳 + 轻微侧偏）
            new WeaponKickProfile(-24f, 28f, 18f, 26f),  // 6: BF-1  蝴蝶刀（轻快挥斩反馈）
            new WeaponKickProfile(-32f, 20f, 12f, 22f)   // 7: HE-1  破片手雷（投掷前甩反馈）
        };

        // 确定性水平微侧偏方向序列，避免偏置单侧，且不消耗全局随机数。
        static readonly float[] YawPattern = { 1f, -0.85f, -1f, 0.9f, 0.7f, -0.95f };
        // 连射水平 S 型弹道偏移方向序列（确定性左右交替，便于玩家压枪记忆）。
        static readonly float[] RecoilYawPattern = { 0.4f, -0.75f, 1.0f, -0.9f, 0.85f, -0.5f, -1.0f, 0.95f };

        static readonly WeaponBallistics[] Ballistics =
        {
            // 0: AX-30 自动步枪（全能控枪：前 2 发稳，持续连射温和上抬，横向可控）
            new WeaponBallistics(.30f, .08f, .32f, 1.45f, .68f, .15f, 3.4f, 2, .85f, 1.15f, .35f, .55f),
            // 1: SG-7  泵动霰弹（近战爆发，拉泵自然回正，下蹲收束轻微）
            new WeaponBallistics(5.40f, 3.50f, .35f, .80f, .85f, .35f, 2.8f, 1, .40f, .30f, .15f, .70f),
            // 2: VX-45 冲锋枪（高射速跑打泼水：前 3 发稳，移动惩罚最低，满热横摆最显著）
            new WeaponBallistics(.72f, .26f, .22f, .65f, .74f, .11f, 3.8f, 3, 1.15f, .80f, .78f, .62f),
            // 3: MR-12 精确射手步枪（开镜静止首发零散布，急速连点强上飘，控节奏回正清晰）
            new WeaponBallistics(1.35f, 0f, .28f, 2.20f, .64f, .36f, 2.6f, 1, .95f, 1.45f, .25f, .58f),
            // 4: SR-9  穿甲大狙（开镜静止首发零散布，盲狙/跑跳强惩罚，拉栓自然回正）
            new WeaponBallistics(4.35f, 0f, 1.35f, 3.80f, .65f, .45f, 2.5f, 1, .40f, .25f, .10f, .50f),
            // 5: P-19  战术手枪（轻快应急，回正极快，快点适度上扬）
            new WeaponBallistics(.38f, .12f, .22f, .75f, .72f, .22f, 4.5f, 1, .68f, .92f, .28f, .60f),
            // 6: BF-1  蝴蝶刀（无弹道）
            new WeaponBallistics(0f, 0f, 0f, 0f, 1f, 0f, 10f, 99, 0f, 0f, 0f, 1f),
            // 7: HE-1  破片手雷（无弹道）
            new WeaponBallistics(0f, 0f, 0f, 0f, 1f, 0f, 10f, 99, 0f, 0f, 0f, 1f)
        };

        CriticallyDampedSpring pitch;
        CriticallyDampedSpring yaw;
        CriticallyDampedSpring height;
        int shotSequence;
        float slideBlend;
        float slideRollSign = -1f;

        public FeelSpring()
        {
            Reset();
        }

        public float RawPitch => pitch.Position;
        public float RawYaw => yaw.Position;
        public float RawHeight => height.Position;
        public float SlideBlend => slideBlend;

        public void Reset()
        {
            pitch.Reset(22f);
            yaw.Reset(24f);
            height.Reset(LandingFrequency);
            shotSequence = 0;
            slideBlend = 0f;
            slideRollSign = -1f;
        }

        public static readonly string[] OpticNames = { "默认倍镜", "1× 全息红点", "2× 战术镜", "4× 精确镜", "8× 狙击镜" };
        public static readonly string[] DefaultOpticNames = { "默认 (1×红点)", "默认 (1×宽框)", "默认 (1×紧凑红点)", "默认 (2×战术镜)", "默认 (8×狙击镜)" };

        public static string DefaultOpticLabel(int gun) =>
            gun >= 0 && gun < DefaultOpticNames.Length ? DefaultOpticNames[gun] : OpticNames[0];

        // 八件装备开镜缩放系数（支持主枪自定义倍镜；P-19 固定轻度机瞄缩放，BF-1 近战与 HE-1 手雷无缩放）。
        public static float WeaponZoomFactor(int gun, int optic = 0)
        {
            if (gun >= 6) return 0f;
            if (gun == 5) return 0.78f;
            if (optic == 1) return 0.85f;
            if (optic == 2) return 1.25f;
            if (optic == 3) return 1.65f;
            if (optic == 4) return 2.15f;
            return gun == 4 ? 2.15f : gun == 3 ? 1.36f : gun == 2 ? 0.78f : 1f;
        }

        // 计算当前开镜进度下的实时垂直 FOV。
        public static float AdsFov(float baseFov, float zoomAmount, float ad, int gun, int optic = 0)
        {
            float safeBase = Clamp(SafeFinite(baseFov, 68f), 20f, 120f);
            float safeZoom = Math.Max(0f, SafeFinite(zoomAmount, 0f));
            float fov = safeBase - safeZoom * Clamp01(ad) * WeaponZoomFactor(gun, optic);
            return Clamp(fov, 18f, 120f);
        }

        // 基于标准焦距正切比 tan(currentFov/2) / tan(baseFov/2) 与 adsMultiplier 平滑结合的开镜灵敏度缩放。
        // 腰射 ad=0 时恒为 1.0f；开镜时跨不同倍率武器保持屏幕角位移肌肉记忆一致。
        public static float AdsSensitivityScale(float baseFov, float currentFov, float adsMultiplier, float ad)
        {
            float t = Clamp01(ad);
            if (t <= 0f) return 1f;
            float safeBase = Clamp(SafeFinite(baseFov, 68f), 10f, 170f);
            float safeCurrent = Clamp(SafeFinite(currentFov, safeBase), 10f, 170f);
            float safeAds = Clamp(SafeFinite(adsMultiplier, 0.70f), 0.05f, 2f);
            double denom = Math.Tan(safeBase * HalfDegToRad);
            float focalRatio = denom > 1e-6 ? (float)(Math.Tan(safeCurrent * HalfDegToRad) / denom) : 1f;
            return Lerp(1f, focalRatio * safeAds, t);
        }

        public static WeaponKickProfile GetWeaponProfile(int gun)
        {
            if (gun < 0 || gun >= Profiles.Length) return Profiles[0];
            return Profiles[gun];
        }

        public static WeaponBallistics GetBallistics(int gun)
        {
            if (gun < 0 || gun >= Ballistics.Length) return Ballistics[0];
            return Ballistics[gun];
        }

        // 计算当发子弹的散布半径与连射后坐力偏移（首发 burstShot==0 时固定偏移恒为 0，确保指哪打哪）。
        // 负 pitchOffsetDeg 表示弹道向上抬起。
        public static void ComputeShotPattern(int gun, int burstShot, float heat, bool focus, bool crouch,
            bool grounded, float pace, out float spreadDeg, out float pitchOffsetDeg, out float yawOffsetDeg)
        {
            WeaponBallistics b = GetBallistics(gun);
            float h = Clamp01(heat);
            float move = Clamp01(pace);

            float baseSpread = focus ? b.AdsSpread : b.HipSpread;
            float moveSpread = b.MoveSpread * move * (focus ? 0.65f : 1f);
            float airSpread = grounded ? 0f : b.AirSpread * (focus ? 0.85f : 1f);

            if (burstShot <= 0 || b.HeatPerShot <= 0f)
            {
                pitchOffsetDeg = 0f;
                yawOffsetDeg = 0f;
                spreadDeg = (baseSpread + moveSpread + airSpread) * (crouch ? b.CrouchScale : 1f);
                return;
            }

            int over = burstShot - b.SteadyShots + 1;
            float heatSpreadFactor = over > 0 ? h * Clamp01(over / 4f + 0.35f) : h * 0.15f;
            float heatSpread = b.MaxHeatSpread * heatSpreadFactor * (focus ? 0.58f : 1f);
            spreadDeg = (baseSpread + moveSpread + airSpread + heatSpread) * (crouch ? b.CrouchScale : 1f);

            float recScale = (focus ? b.AdsRecoilScale : 1f) * (crouch ? b.CrouchScale : 1f);
            float pitchMag = b.MaxRecoilPitch * h * (over > 0 ? 1f : 0.42f);
            float yawDir = RecoilYawPattern[(burstShot - 1) % RecoilYawPattern.Length];
            float yawMag = b.MaxRecoilYaw * h * (over > 0 ? 1f : 0.25f) * yawDir;

            pitchOffsetDeg = -pitchMag * recScale;
            yawOffsetDeg = yawMag * recScale;
        }

        // 开火时施加按武器区分的瞬时视角上跳与微侧偏冲量（下蹲/开镜各稳定减震 25%）。
        // heat <= 0f 时行为与 Wave 5 单发基准完全一致；连射 heat > 0f 时按武器特性递增视觉反馈。
        public void PunchWeapon(int gun, float ad = 0f, float crouch = 0f, float heat = 0f)
        {
            WeaponKickProfile profile = GetWeaponProfile(gun);
            float adsScale = Lerp(1f, 0.75f, Clamp01(ad)) * Lerp(1f, 0.75f, Clamp01(crouch));
            float h = Clamp01(heat);
            float pitchHeat = h <= 0f ? 1f : 1f + h * (gun == 0 ? 0.22f : gun == 2 ? 0.16f : gun == 3 ? 0.28f : gun == 5 ? 0.18f : 0.10f);
            float yawHeat = h <= 0f ? 1f : 1f + h * (gun == 2 ? 0.48f : gun == 0 ? 0.22f : gun == 5 ? 0.24f : 0.12f);
            float side = YawPattern[shotSequence++ % YawPattern.Length];
            pitch.AddImpulse(profile.PitchImpulse * adsScale * pitchHeat, profile.PitchFrequency, 320f);
            yaw.AddImpulse(profile.YawImpulse * side * adsScale * yawHeat, profile.YawFrequency, 140f);
        }

        // 高台落地（向下撞击速度超过阈值）时施加柔和的着陆微沉冲量。
        public bool AddLanding(float downwardSpeed)
        {
            if (!Finite(downwardSpeed) || downwardSpeed <= LandingSpeedThreshold)
                return false;
            float strength = Clamp01((downwardSpeed - LandingSpeedThreshold) / (LandingMaxSpeed - LandingSpeedThreshold));
            float impulse = -(strength * LandingMaxDip * LandingFrequency * (float)Math.E);
            height.AddImpulse(impulse, LandingFrequency, 14f);
            return true;
        }

        // 近距爆炸（默认半径 <= 14m）施加随距离平方衰减的轻微相机震屏脉冲。
        // 所有输出经由 PitchOffset/YawOffset/HeightOffset 乘以 weaponMotion，当 weaponMotion == 0 时完全归零。
        public bool AddExplosionShake(float distance, float radius = ExplosionShakeRadius)
        {
            if (!Finite(distance) || !Finite(radius) || radius <= 0f || distance >= radius)
                return false;
            float d = distance < 0f ? 0f : distance;
            float ratio = 1f - d / radius;
            float falloff = ratio * ratio;
            float side = YawPattern[shotSequence++ % YawPattern.Length];
            pitch.AddImpulse(-115f * falloff, 16f, 320f);
            yaw.AddImpulse(68f * side * falloff, 17f, 140f);
            height.AddImpulse(-2.6f * falloff, 15f, 14f);
            return true;
        }

        // 战术滑铲入地瞬间施加柔和下沉与俯仰微倾冲量（受 weaponMotion 控制，极简动态下归零）。
        public void AddSlideKick()
        {
            height.AddImpulse(-1.45f, 16f, 14f);
            pitch.AddImpulse(22f, 18f, 120f);
        }

        // 平滑步进滑铲视觉权重与滚转方向（供动态 FOV、相机微倾与枪模战术侧倾共享）。
        public void StepSlideVisuals(bool sliding, float lateralSpeed, float dt)
        {
            float step = SafeDt(dt);
            if (sliding && Finite(lateralSpeed) && Math.Abs(lateralSpeed) > 0.35f)
                slideRollSign = lateralSpeed > 0f ? 1f : -1f;
            float rate = sliding ? 18f : 11f;
            float alpha = 1f - (float)Math.Exp(-rate * step);
            slideBlend = Clamp01(slideBlend + ((sliding ? 1f : 0f) - slideBlend) * alpha);
            if (!sliding && slideBlend < 1e-4f) slideBlend = 0f;
        }

        public void Step(float dt)
        {
            pitch.Step(dt, -6.5f, 2.5f);
            yaw.Step(dt, -2.5f, 2.5f);
            height.Step(dt, -0.22f, 0.06f);
        }

        // 乘以现有舒适度/枪身晃动系数；当玩家选择“极简动态”（motionScale=0）时彻底归零。
        public float PitchOffset(float motionScale)
        {
            float scale = Clamp01(motionScale);
            return scale <= 0f ? 0f : pitch.Position * scale;
        }

        public float YawOffset(float motionScale)
        {
            float scale = Clamp01(motionScale);
            return scale <= 0f ? 0f : yaw.Position * scale;
        }

        public float HeightOffset(float motionScale)
        {
            float scale = Clamp01(motionScale);
            return scale <= 0f ? 0f : height.Position * scale;
        }

        public float SlideFovOffset(float motionScale, float ads)
        {
            float scale = Clamp01(motionScale);
            if (scale <= 0f || slideBlend <= 0f) return 0f;
            return SlideFovBoost * slideBlend * (1f - Clamp01(ads)) * scale;
        }

        public float SlideRollOffset(float motionScale, float ads)
        {
            float scale = Clamp01(motionScale);
            if (scale <= 0f || slideBlend <= 0f) return 0f;
            return SlideMaxRoll * slideRollSign * slideBlend * (1f - Clamp01(ads)) * scale;
        }

        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        internal static float SafeFinite(float value, float fallback) => Finite(value) ? value : fallback;

        internal static float SafeDt(float dt) => (!Finite(dt) || dt <= 0f) ? 0f : Math.Min(dt, 0.25f);

        internal static float Clamp(float value, float min, float max) =>
            value < min ? min : (value > max ? max : value);

        internal static float Clamp01(float value) => !Finite(value) ? 0f : Clamp(value, 0f, 1f);

        internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}
