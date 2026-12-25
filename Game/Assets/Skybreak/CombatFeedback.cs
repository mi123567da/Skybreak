using System;

namespace Skybreak
{
    // 命中确认层级枚举（数值越大优先级越高）。
    internal enum HitKind : byte
    {
        None = 0,
        Shielded = 1,
        Normal = 2,
        Headshot = 3,
        Kill = 4
    }

    // 与渲染层调色板解耦的语义色调。
    internal enum FeedbackTone : byte
    {
        Paper = 0,
        Acid = 1,
        Rust = 2,
        Ice = 3
    }

    // 单层命中确认的视觉参数定义。
    internal readonly struct HitVisual
    {
        public readonly HitKind Kind;
        public readonly int Priority;
        public readonly float Duration;
        public readonly float Spread;
        public readonly float Length;
        public readonly float Thickness;
        public readonly float PopScale;
        public readonly FeedbackTone Tone;
        public readonly bool ShowDamage;
        public readonly string Tag;

        public HitVisual(
            HitKind kind,
            int priority,
            float duration,
            float spread,
            float length,
            float thickness,
            float popScale,
            FeedbackTone tone,
            bool showDamage,
            string tag)
        {
            Kind = kind;
            Priority = priority;
            Duration = duration;
            Spread = spread;
            Length = length;
            Thickness = thickness;
            PopScale = popScale;
            Tone = tone;
            ShowDamage = showDamage;
            Tag = tag;
        }
    }

    // 单个受击方向指示槽位（纯值类型，零堆分配）。
    internal struct DamageArc
    {
        public bool Active;
        public float Angle;
        public float Alpha;
        public float Remaining;
        public float Duration;
        public float Intensity;
        public float PeakHit;
    }

    // 纯 C# 战斗反馈状态机：
    // 1. 连杀与 6 秒多杀节奏追踪（2=双杀 / 3=三杀 / 4=四杀 / 5+=主宰战场）；
    // 2. 4 槽 3D→2D 受击方向指示器（零向量/NaN 安全兜底、并发平滑衰减、零每帧 GC）；
    // 3. 分层命中确认（护盾免疫 / 普通命中 / 爆头暴击 / 击杀确认）。
    internal sealed class CombatFeedback
    {
        public const float MultiKillWindow = 6f;
        public const int MaxDamageSlots = 4;
        public const float DamageMergeDegrees = 18f;
        public const float BaseDamageDuration = 0.72f;
        public const float HeavyDamageDuration = 0.85f;
        public const int HeavyDamageThreshold = 45;

        static readonly HitVisual NoneVisual = new HitVisual(
            HitKind.None, 0, 0f, 0f, 0f, 0f, 1f, FeedbackTone.Paper, false, "");
        static readonly HitVisual ShieldedVisual = new HitVisual(
            HitKind.Shielded, 1, 0.22f, 8f, 6f, 2.5f, 1.04f, FeedbackTone.Ice, false, "免疫");
        static readonly HitVisual NormalVisual = new HitVisual(
            HitKind.Normal, 2, 0.17f, 7f, 8f, 3f, 1.18f, FeedbackTone.Paper, true, "");
        static readonly HitVisual HeadshotVisual = new HitVisual(
            HitKind.Headshot, 3, 0.28f, 9f, 11.5f, 4f, 1.44f, FeedbackTone.Acid, true, "爆头");
        static readonly HitVisual KillVisual = new HitVisual(
            HitKind.Kill, 4, 0.38f, 11.5f, 14.5f, 4.5f, 1.72f, FeedbackTone.Rust, true, "击杀");

        readonly DamageArc[] damageSlots = new DamageArc[MaxDamageSlots];

        // 单命连杀计数与 6 秒多杀窗口状态。
        public int Streak { get; private set; }
        public int MultiKillCount { get; private set; }
        public float MultiKillWindowRemaining { get; private set; }
        public int CalloutTier { get; private set; }
        public string Callout { get; private set; } = "";
        public float CalloutTimer { get; private set; }
        public float CalloutDuration { get; private set; }
        public string LastVictim { get; private set; } = "";
        public bool LastKillHead { get; private set; }

        // 分层命中确认状态。
        public HitKind ActiveHitKind { get; private set; }
        public float HitTimer { get; private set; }
        public float HitDuration { get; private set; }
        public int ActiveHitDamage { get; private set; }
        public bool ActiveHitHead { get; private set; }

        public HitVisual ActiveHitVisual => GetHitVisual(ActiveHitKind);

        public float HitProgress =>
            HitTimer > 0f && HitDuration > 0f ? Clamp01(HitTimer / HitDuration) : 0f;

        // 命中瞬间由 PopScale 快速回弹至 1.0。
        public float HitScale
        {
            get
            {
                if (HitTimer <= 0f) return 1f;
                float t = HitProgress;
                return 1f + (ActiveHitVisual.PopScale - 1f) * t * t;
            }
        }

        public float MultiKillProgress =>
            MultiKillWindowRemaining > 0f ? Clamp01(MultiKillWindowRemaining / MultiKillWindow) : 0f;

        public float CalloutProgress =>
            CalloutTimer > 0f && CalloutDuration > 0f ? Clamp01(CalloutTimer / CalloutDuration) : 0f;

        public int ActiveDamageCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < MaxDamageSlots; i++)
                    if (damageSlots[i].Active) count++;
                return count;
            }
        }

        public DamageArc GetDamageSlot(int index)
        {
            if (index < 0 || index >= MaxDamageSlots) return default;
            return damageSlots[index];
        }

        public static HitVisual GetHitVisual(HitKind kind)
        {
            switch (kind)
            {
                case HitKind.Shielded: return ShieldedVisual;
                case HitKind.Normal: return NormalVisual;
                case HitKind.Headshot: return HeadshotVisual;
                case HitKind.Kill: return KillVisual;
                default: return NoneVisual;
            }
        }

        public static string MultiKillLabel(int count)
        {
            if (count <= 1) return "";
            if (count == 2) return "双杀";
            if (count == 3) return "三杀";
            if (count == 4) return "四杀";
            return "主宰战场";
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static float Clamp01(float value)
        {
            if (!IsFinite(value) || value <= 0f) return 0f;
            return value >= 1f ? 1f : value;
        }

        public static float DeltaAngle(float current, float target)
        {
            if (!IsFinite(current) || !IsFinite(target)) return 0f;
            float diff = target - current;
            diff -= (float)Math.Floor((diff + 180f) / 360f) * 360f;
            return IsFinite(diff) ? diff : 0f;
        }

        // 计算攻击者相对于受击者朝向的水平方位角（度，[-180, 180]，0=正前，+90=正右，-90=正左）。
        // 零向量或 NaN/Infinity 输入返回 false 并将 angle 置为 0。
        public static bool TryComputeRelativeYaw(
            float victimX, float victimZ, float victimYaw,
            float attackerX, float attackerZ,
            out float angle)
        {
            angle = 0f;
            if (!IsFinite(victimX) || !IsFinite(victimZ) || !IsFinite(victimYaw) ||
                !IsFinite(attackerX) || !IsFinite(attackerZ))
            {
                return false;
            }

            float dx = attackerX - victimX;
            float dz = attackerZ - victimZ;
            float sqrLen = dx * dx + dz * dz;
            if (!IsFinite(sqrLen) || sqrLen <= 1e-6f)
            {
                return false;
            }

            float worldAngle = (float)(Math.Atan2(dx, dz) * (180.0 / Math.PI));
            angle = DeltaAngle(victimYaw, worldAngle);
            if (!IsFinite(angle))
            {
                angle = 0f;
                return false;
            }
            return true;
        }

        // 记录一次命中确认，按优先级防止低优先级反馈覆盖高优先级反馈。
        public bool RecordHit(HitKind kind, int damage, bool showHeadTag = false)
        {
            if (kind == HitKind.None) return false;
            HitVisual incoming = GetHitVisual(kind);
            if (incoming.Priority <= 0) return false;

            if (HitTimer > 0f)
            {
                int currentPriority = GetHitVisual(ActiveHitKind).Priority;
                if (incoming.Priority < currentPriority) return false;
            }

            ActiveHitKind = kind;
            HitDuration = incoming.Duration;
            HitTimer = incoming.Duration;
            ActiveHitDamage = incoming.ShowDamage && damage > 0 ? damage : 0;
            ActiveHitHead = kind == HitKind.Headshot || (kind == HitKind.Kill && showHeadTag);
            return true;
        }

        // 记录一次本地击杀：推进单命连杀与 6 秒多杀窗口。
        public void RegisterKill(string victim, bool head)
        {
            Streak++;
            MultiKillCount = MultiKillWindowRemaining > 0f ? MultiKillCount + 1 : 1;
            MultiKillWindowRemaining = MultiKillWindow;
            LastVictim = victim ?? "";
            LastKillHead = head;

            if (MultiKillCount >= 2)
            {
                int tier = MultiKillCount >= 5 ? 5 : MultiKillCount;
                CalloutTier = tier;
                Callout = MultiKillLabel(MultiKillCount);
                CalloutDuration = tier >= 5 ? 2.6f : tier >= 3 ? 2.2f : 1.85f;
                CalloutTimer = CalloutDuration;
            }
            else
            {
                CalloutTier = 0;
                Callout = "";
                CalloutDuration = 0f;
                CalloutTimer = 0f;
            }
        }

        // 从 3D 世界坐标写入 4 槽受击方向指示器。
        // 零向量或 NaN 输入安全兜底为 0 度，不污染槽位状态。
        public int RegisterDamageFrom(
            float victimX, float victimZ, float victimYaw,
            float attackerX, float attackerZ,
            int damage)
        {
            TryComputeRelativeYaw(victimX, victimZ, victimYaw, attackerX, attackerZ, out float relativeAngle);
            return RegisterDamageAngle(relativeAngle, damage);
        }

        // 直接按相对方位角写入 4 槽受击方向指示器（同向合并刷新，满槽替换剩余时间最短槽）。
        public int RegisterDamageAngle(float relativeAngle, int damage)
        {
            float safeAngle = IsFinite(relativeAngle) ? DeltaAngle(0f, relativeAngle) : 0f;
            float safeDamage = damage > 0 ? damage : 0f;
            // 按单次受击伤害（轻擦 vs 狙击/爆头重击）动态加权红弧强度与持续时间
            float intensity = Clamp01(0.28f + safeDamage / 72f);
            float duration = safeDamage >= HeavyDamageThreshold
                ? HeavyDamageDuration + Clamp01((safeDamage - HeavyDamageThreshold) / 75f) * 0.45f
                : BaseDamageDuration + Clamp01(safeDamage / HeavyDamageThreshold) * 0.13f;

            // 先检查同方向合并与空闲槽。
            int freeIndex = -1;
            int oldestIndex = 0;
            float oldestRemaining = float.MaxValue;

            for (int i = 0; i < MaxDamageSlots; i++)
            {
                if (!damageSlots[i].Active)
                {
                    if (freeIndex < 0) freeIndex = i;
                    continue;
                }

                float sep = Math.Abs(DeltaAngle(damageSlots[i].Angle, safeAngle));
                if (sep < DamageMergeDegrees)
                {
                    damageSlots[i].Angle = safeAngle;
                    damageSlots[i].Duration = duration > damageSlots[i].Duration ? duration : damageSlots[i].Duration;
                    damageSlots[i].Remaining = damageSlots[i].Duration;
                    damageSlots[i].Alpha = 1f;
                    damageSlots[i].Intensity = intensity > damageSlots[i].Intensity ? intensity : damageSlots[i].Intensity;
                    damageSlots[i].PeakHit = 1f;
                    return i;
                }

                if (damageSlots[i].Remaining < oldestRemaining)
                {
                    oldestRemaining = damageSlots[i].Remaining;
                    oldestIndex = i;
                }
            }

            int target = freeIndex >= 0 ? freeIndex : oldestIndex;
            damageSlots[target] = new DamageArc
            {
                Active = true,
                Angle = safeAngle,
                Alpha = 1f,
                Remaining = duration,
                Duration = duration,
                Intensity = intensity,
                PeakHit = 1f
            };
            return target;
        }

        // 每帧纯数值平滑衰减（零分配）。
        public void Tick(float dt)
        {
            if (!IsFinite(dt) || dt <= 0f) return;

            if (MultiKillWindowRemaining > 0f)
            {
                MultiKillWindowRemaining -= dt;
                if (MultiKillWindowRemaining <= 0f)
                {
                    MultiKillWindowRemaining = 0f;
                    MultiKillCount = 0;
                }
            }

            if (CalloutTimer > 0f)
            {
                CalloutTimer -= dt;
                if (CalloutTimer <= 0f)
                {
                    CalloutTimer = 0f;
                    CalloutDuration = 0f;
                    CalloutTier = 0;
                    Callout = "";
                }
            }

            if (HitTimer > 0f)
            {
                HitTimer -= dt;
                if (HitTimer <= 0f)
                {
                    HitTimer = 0f;
                    HitDuration = 0f;
                    ActiveHitKind = HitKind.None;
                    ActiveHitDamage = 0;
                    ActiveHitHead = false;
                }
            }

            for (int i = 0; i < MaxDamageSlots; i++)
            {
                if (!damageSlots[i].Active) continue;
                float rem = damageSlots[i].Remaining - dt;
                if (rem <= 0f)
                {
                    damageSlots[i] = default;
                    continue;
                }
                float t = Clamp01(rem / damageSlots[i].Duration);
                damageSlots[i].Remaining = rem;
                // 使用 smoothstep 曲线，保证透明度在 (0, 1] 内平滑单调衰减。
                damageSlots[i].Alpha = t * t * (3f - 2f * t);
                float peak = damageSlots[i].PeakHit - dt * 6f;
                damageSlots[i].PeakHit = peak > 0f ? peak : 0f;
            }
        }

        // 阵亡时清零连杀、多杀与攻击方命中确认，保留受击方向供阵亡界面辨识来源。
        public void OnDeath()
        {
            ClearStreakAndHits();
        }

        // 重生、新局、离房时全量清零。
        public void ResetAll()
        {
            ClearStreakAndHits();
            for (int i = 0; i < MaxDamageSlots; i++)
                damageSlots[i] = default;
        }

        void ClearStreakAndHits()
        {
            Streak = 0;
            MultiKillCount = 0;
            MultiKillWindowRemaining = 0f;
            CalloutTier = 0;
            Callout = "";
            CalloutTimer = 0f;
            CalloutDuration = 0f;
            LastVictim = "";
            LastKillHead = false;
            ActiveHitKind = HitKind.None;
            HitTimer = 0f;
            HitDuration = 0f;
            ActiveHitDamage = 0;
            ActiveHitHead = false;
        }
    }
}
