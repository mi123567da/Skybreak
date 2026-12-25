using System;
using UnityEngine;

namespace Skybreak
{
    public readonly struct CampaignStage
    {
        public readonly int index;          // 0..4
        public readonly int mapIndex;       // 0=中继站, 1=锻造厂, 2=临港码头, 3=穹顶花园, 4=深层仓库
        public readonly string title;
        public readonly string subtitle;
        public readonly int botCount;
        public readonly int difficulty;     // 0=简单, 1=中等, 2=困难, 3=噩梦
        public readonly int killGoal;
        public readonly int maxDeaths;      // 0 = 不限阵亡次数
        public readonly int[] botLoadout;   // 敌方初始主武器轮换池（0=AX-30, 1=SG-7, 2=VX-45, 3=MR-12）

        public CampaignStage(int index, int mapIndex, string title, string subtitle,
            int botCount, int difficulty, int killGoal, int maxDeaths, int[] botLoadout)
        {
            this.index = index; this.mapIndex = mapIndex; this.title = title; this.subtitle = subtitle;
            this.botCount = botCount; this.difficulty = difficulty; this.killGoal = killGoal;
            this.maxDeaths = maxDeaths; this.botLoadout = botLoadout;
        }
    }

    public static class Campaign
    {
        public static readonly CampaignStage[] Stages =
        {
            new CampaignStage(0, 0, "第 1 关 · 启航校准", "中继站 · 3 名简单对手 · 先拿 8 杀", 3, 0,  8, 0, new[]{ 0 }),
            new CampaignStage(1, 1, "第 2 关 · 炉心清剿", "锻造厂 · 4 名中等对手 · 近战编组 · 10 杀", 4, 1, 10, 0, new[]{ 1, 2 }),
            new CampaignStage(2, 2, "第 3 关 · 龙门制空", "临港码头 · 5 名困难对手 · 精确/狙击压制 · 12 杀", 5, 2, 12, 0, new[]{ 0, 3, 4 }),
            new CampaignStage(3, 3, "第 4 关 · 穹顶围猎", "穹顶花园 · 6 名困难对手 · 阵亡≤4 · 12 杀", 6, 2, 12, 4, new[]{ 0, 1, 2, 3 }),
            new CampaignStage(4, 4, "第 5 关 · 金库终战", "深层仓库 · 5 名噩梦对手 · 全武器终战 · 15 杀", 5, 3, 15, 0, new[]{ 0, 1, 2, 3, 4 })
        };

        const string KeyUnlocked = "sky_camp_unlocked";
        const string KeyStarPrefix = "sky_camp_star_";

        public static int UnlockedCount => Mathf.Clamp(PlayerPrefs.GetInt(KeyUnlocked, 1), 1, Stages.Length);
        public static int StarsOf(int idx) => Mathf.Clamp(PlayerPrefs.GetInt(KeyStarPrefix + idx, 0), 0, 3);

        public static int EvaluateStars(bool cleared, int deaths, float elapsedSeconds, float roundLength)
        {
            if (!cleared) return 0;
            int stars = 1;
            if (deaths <= 2) stars = 2;
            if (deaths <= 1 && elapsedSeconds <= roundLength * 0.5f) stars = 3;
            return stars;
        }

        public static int RecordClear(int idx, int deaths, float elapsedSeconds, float roundLength)
        {
            if (idx < 0 || idx >= Stages.Length) return 0;
            int stars = EvaluateStars(true, deaths, elapsedSeconds, roundLength);
            if (stars > StarsOf(idx)) PlayerPrefs.SetInt(KeyStarPrefix + idx, stars);
            int nextUnlock = Mathf.Min(Stages.Length, idx + 2);
            if (nextUnlock > UnlockedCount) PlayerPrefs.SetInt(KeyUnlocked, nextUnlock);
            PlayerPrefs.Save();
            return stars;
        }
    }
}
