using UnityEngine;

namespace Skybreak
{
    // 独立战斗反馈绘制层（挂接于 Visor 的单 pass Mesh 管线，零每帧 GC）。
    public sealed partial class Relay
    {
        static readonly string[] HeadDamageLabels = BuildPrefixedLabels("爆头  ", 256);
        static readonly string[] StreakBadges = BuildStreakBadges(64);
        static readonly Color HeadshotGoldRed = new Color32(255, 86, 36, 255);
        static readonly Color HeadshotGoldCore = new Color32(255, 204, 68, 255);
        static readonly Color KillGlowColor = new Color32(255, 112, 48, 255);

        static string[] BuildPrefixedLabels(string prefix, int count)
        {
            var table = new string[count];
            for (int i = 0; i < count; i++) table[i] = prefix + i.ToString();
            return table;
        }

        static string[] BuildStreakBadges(int count)
        {
            var table = new string[count];
            for (int i = 0; i < count; i++) table[i] = i.ToString() + " 连杀";
            return table;
        }

        static string StreakBadge(int streak)
        {
            if (streak >= 0 && streak < StreakBadges.Length) return StreakBadges[streak];
            return "5+ 连杀";
        }

        Color FeedbackColor(FeedbackTone tone)
        {
            switch (tone)
            {
                case FeedbackTone.Acid: return Acid;
                case FeedbackTone.Rust: return Rust;
                case FeedbackTone.Ice: return Ice;
                default: return Paper;
            }
        }

        // 绘制 4 槽并发 3D→2D 受击方向弧，阵亡当帧仍可辨识击倒方向。
        void DrawDamageIndicators(float x, float y)
        {
            float baseOutline = HudSizing.MinimumPixels(2f, scale, 1f);
            for (int i = 0; i < CombatFeedback.MaxDamageSlots; i++)
            {
                DamageArc slot = combatFeedback.GetDamageSlot(i);
                if (!slot.Active || slot.Alpha <= 0.005f) continue;

                float radius = 120f + slot.PeakHit * 13f;
                float span = 6.5f + slot.Intensity * 4.5f;
                float thick = HudSizing.MinimumPixels(3.5f + slot.Intensity * 6.5f, scale, 2f);
                float alpha = slot.Alpha * (0.52f + 0.42f * slot.Intensity);
                float segHalf = 6.5f + slot.Intensity * 7.5f;
                Color fill = A(Rust, alpha);
                Color rim = A(Ink, alpha * 0.55f);

                for (int n = -2; n <= 2; n++)
                {
                    float ang = (slot.Angle + n * span) * Mathf.Deg2Rad;
                    float sin = Mathf.Sin(ang);
                    float cos = Mathf.Cos(ang);
                    var center = new Vector2(x + sin * radius, y - cos * radius);
                    var radial = new Vector2(sin, -cos) * segHalf;
                    // 按强度与脉冲略微向外拉伸，增强受击方向瞬时辨识度。
                    var start = center - radial * 0.7f;
                    var end = center + radial * (0.9f + slot.PeakHit * 0.35f);
                    Line(start, end, thick + baseOutline, rim);
                    Line(start, end, thick, fill);
                }
            }
        }

        // 绘制分层命中确认（护盾免疫 / 普通命中 / 爆头暴击 / 击杀确认）。
        void DrawHitConfirmation(float x, float y)
        {
            if (combatFeedback.HitTimer <= 0f) return;
            HitVisual visual = combatFeedback.ActiveHitVisual;
            if (visual.Kind == HitKind.None) return;

            float progress = combatFeedback.HitProgress;
            float fade = Mathf.Clamp01(progress * 2.4f);
            float pop = combatFeedback.HitScale;
            if (visual.Kind == HitKind.Kill)
            {
                // 击杀确认时追加一次短暂外扩弹跳，强化终结爽感。
                pop += Mathf.Sin(progress * Mathf.PI) * 0.14f;
            }
            float gap = visual.Spread * pop;
            float len = HudSizing.MinimumPixels(visual.Length * pop, scale, 3f);
            float width = HudSizing.MinimumPixels(visual.Thickness, scale, 1.5f);
            float rimWidth = width + HudSizing.MinimumPixels(2f, scale, 1f);
            Color baseTone = visual.Kind == HitKind.Headshot ? HeadshotGoldRed : FeedbackColor(visual.Tone);
            Color tint = A(baseTone, fade);
            Color rim = A(Ink, fade * 0.65f);

            var origin = new Vector2(x, y);
            if (visual.Kind == HitKind.Kill)
            {
                // 击杀确认：先铺一层轻微发光描边增强终结层次。
                float glowWidth = rimWidth + HudSizing.MinimumPixels(5.5f, scale, 3f);
                Color glow = A(KillGlowColor, fade * 0.34f);
                for (int i = 0; i < 4; i++)
                {
                    var dir = new Vector2(i % 2 == 0 ? 1f : -1f, i < 2 ? 1f : -1f);
                    Line(origin + dir * (gap - 1.5f), origin + dir * (gap + len + 2.5f), glowWidth, glow);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                var dir = new Vector2(i % 2 == 0 ? 1f : -1f, i < 2 ? 1f : -1f);
                var p0 = origin + dir * gap;
                var p1 = origin + dir * (gap + len);
                Line(p0, p1, rimWidth, rim);
                Line(p0, p1, width, tint);
                if (visual.Kind == HitKind.Headshot)
                {
                    // 爆头命中：金红加粗双线 X，叠加一条内侧偏移高亮金线。
                    var perp = new Vector2(-dir.y, dir.x) * 2.1f;
                    float coreW = HudSizing.MinimumPixels(1.6f, scale, 1f);
                    Line(p0 + perp, p1 + perp, coreW, A(HeadshotGoldCore, fade * 0.96f));
                }
            }

            // 爆头与击杀额外绘制外层短副翼，强化暴击与终结确认层次。
            if (visual.Kind == HitKind.Headshot || visual.Kind == HitKind.Kill)
            {
                float wingGap = gap + len + 4f;
                float wingLen = HudSizing.MinimumPixels(visual.Kind == HitKind.Kill ? 7.5f : 5f, scale, 2.5f);
                float wingWidth = HudSizing.MinimumPixels(2f, scale, 1f);
                Color wingColor = A(visual.Kind == HitKind.Kill ? Acid : HeadshotGoldCore, fade * 0.92f);
                for (int i = 0; i < 4; i++)
                {
                    var dir = new Vector2(i % 2 == 0 ? 1f : -1f, i < 2 ? 1f : -1f);
                    Line(origin + dir * wingGap, origin + dir * (wingGap + wingLen), wingWidth, wingColor);
                }
            }

            // 护盾免疫仅显示标签，不显示伤害数字，避免误导为有效掉血。
            if (!visual.ShowDamage)
            {
                Txt(visual.Tag, x + 28f, y - 40f, 110f, 32f, 18, tint, 0, 1, true);
                return;
            }

            int dmg = combatFeedback.ActiveHitDamage;
            if (dmg <= 0) return;

            if (combatFeedback.ActiveHitHead)
            {
                string label = dmg < HeadDamageLabels.Length ? HeadDamageLabels[dmg] : "爆头";
                Txt(label, x + 30f, y - 42f, 145f, 34f, 19, tint, 0, 1, true);
            }
            else
            {
                Txt(Number(dmg), x + 30f, y - 40f, 120f, 34f, 19, tint, 0, 1, true);
            }
        }

        // 绘制多杀播报条（双杀 / 三杀 / 四杀 / 主宰战场）与单命连杀徽章。
        void DrawKillStreakBanner(float x, float y)
        {
            bool topBannerActive = (pierceUntil > Time.time && pierceCount >= 2) ||
                shutdownUntil > Time.time ||
                (streakBannerUntil > Time.time && streakBannerCount >= 2);
            if (!topBannerActive && combatFeedback.Streak >= 2)
            {
                float badgeY = 109f;
                Box(x - 62f, badgeY, 124f, 24f, A(Ink, 0.76f));
                Box(x - 62f, badgeY, 3f, 24f, combatFeedback.Streak >= 5 ? Rust : Acid);
                Txt(StreakBadge(combatFeedback.Streak), x - 58f, badgeY, 118f, 24f, 14,
                    combatFeedback.Streak >= 5 ? Rust : Paper, 1, 1);

                if (combatFeedback.MultiKillWindowRemaining > 0f)
                {
                    float bar = 124f * combatFeedback.MultiKillProgress;
                    Box(x - 62f, badgeY + 22f, bar, 2f,
                        combatFeedback.MultiKillCount >= 4 ? Rust : Acid);
                }
            }

            if (combatFeedback.CalloutTimer <= 0f || combatFeedback.CalloutTier < 2) return;

            float progress = combatFeedback.CalloutProgress;
            float alpha = Mathf.Clamp01(progress * 3.2f);
            float popIn = progress > 0.85f ? 1f + (progress - 0.85f) * 0.9f : 1f;
            float w = 248f * popIn;
            float h = 44f;
            float top = y + 182f;
            int tier = combatFeedback.CalloutTier;

            Color accent = tier >= 5 ? Rust : tier == 4 ? Ice : Acid;
            Color textColor = tier >= 5 ? Rust : tier >= 3 ? Acid : Paper;

            Box(x - w * 0.5f, top, w, h, A(Ink, 0.86f * alpha));
            Box(x - w * 0.5f, top, 4f, h, A(accent, alpha));
            Box(x + w * 0.5f - 4f, top, 4f, h, A(accent, alpha));
            Txt(combatFeedback.Callout, x - w * 0.5f, top, w, h - 4f,
                tier >= 5 ? 25 : 23, A(textColor, alpha), 1, 1, true);

            if (combatFeedback.MultiKillWindowRemaining > 0f)
            {
                float ratio = combatFeedback.MultiKillProgress;
                Box(x - w * 0.5f + 4f, top + h - 4f, (w - 8f) * ratio, 3f, A(accent, alpha));
            }
        }
    }
}
