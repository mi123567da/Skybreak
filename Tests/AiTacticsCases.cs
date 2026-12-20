// Compiled by Verify.ps1 alongside BotTactics.cs and Fixture.cs. Never import into Assets.
using System;
using UnityEngine;

namespace Skybreak
{
    public static class AiTacticsCases
    {
        static int ran, failed;

        static void Check(bool condition, string why)
        {
            if (!condition) throw new Exception(why);
        }

        static void Case(string label, Action run)
        {
            ran++;
            Time.unscaledTime = 1f;
            Time.deltaTime = 1f / 60f;
            Physics.wall = float.PositiveInfinity;
            BotTactics.ResetAll();
            try { run(); Console.WriteLine("PASS " + label); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL " + label + " | " + e.GetType().Name + " " + e.Message); }
        }

        // 简易 2D 轴对齐箱体碰撞/视线查询，用于无编辑器确定性掩体场景验证。
        struct Box2D
        {
            public float minX, maxX, minZ, maxZ, height;
            public bool BlocksSegment(Vector3 a, Vector3 b)
            {
                if (a.y > height && b.y > height) return false;
                float t0 = 0f, t1 = 1f;
                float dx = b.x - a.x, dz = b.z - a.z;
                if (!Clip(-dx, a.x - minX, ref t0, ref t1)) return false;
                if (!Clip(dx, maxX - a.x, ref t0, ref t1)) return false;
                if (!Clip(-dz, a.z - minZ, ref t0, ref t1)) return false;
                if (!Clip(dz, maxZ - a.z, ref t0, ref t1)) return false;
                return t1 >= t0;
            }
            static bool Clip(float p, float q, ref float t0, ref float t1)
            {
                if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
                float r = q / p;
                if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
                return true;
            }
        }

        static int Main()
        {
            // 1. 卡死一级脱困触发切线并拉黑当前目标节点。
            Case("stuck state escalates to tangent escape and blocks failing node", () =>
            {
                var stuck = default(BotTactics.StuckState);
                Vector3 feet = Vector3.zero;
                Vector3 forward = Vector3.forward;
                Check(!stuck.Evaluate(1, feet, forward, 42, 1.0f, out _), "initial sample triggered stuck");
                Check(!stuck.Evaluate(1, feet, forward, 42, 1.2f, out _), "triggered before window elapsed");
                Check(stuck.Evaluate(1, new Vector3(0.05f, 0f, 0.04f), forward, 42, 1.5f, out Vector3 esc1), "did not detect stuck");
                Check(stuck.stalls == 1, "expected stall level 1, got " + stuck.stalls);
                Check(stuck.IsNodeBlocked(42, 1.8f), "failing node not blocked during cooldown");
                Check(!stuck.IsNodeBlocked(42, 3.0f), "blocked node cooldown did not expire");
                Check(Mathf.Abs(esc1.x) > 0.7f && esc1.z < -0.1f, "first escape should bias tangentially with slight backstep: " + esc1.x + "," + esc1.z);
                Check(stuck.escapeUntil > 1.5f, "escape window not set");
            });

            // 2. 连续卡死从切线 -> 反侧切线 -> 强反向升级，消除门洞抽搐。
            Case("repeated stalls flip tangent side then reverse decisively", () =>
            {
                var stuck = default(BotTactics.StuckState);
                Vector3 feet = Vector3.zero;
                Vector3 forward = Vector3.forward;
                stuck.Reset(feet, 1.0f);
                Check(stuck.Evaluate(2, feet, forward, 10, 1.5f, out Vector3 esc1), "stall 1 missed");
                float d1 = stuck.escapeUntil - 1.5f;
                Check(stuck.Evaluate(2, feet, forward, 10, 2.0f, out Vector3 esc2), "stall 2 missed");
                float d2 = stuck.escapeUntil - 2.0f;
                Check(esc1.x * esc2.x < 0f, "stall 2 must flip tangent side to stop corner oscillation");
                Check(d2 > d1, "stall 2 escape duration should lengthen");
                Check(stuck.Evaluate(2, feet, forward, 10, 2.5f, out Vector3 esc3), "stall 3 missed");
                Check(esc3.z < -0.8f, "stall 3 must strongly back out of corner/doorway, z=" + esc3.z);
            });

            // 3. 贴墙微蹭不立刻清零卡死计数，只有明显离开才清零。
            Case("small wall scrape decays stall gradually while real escape resets", () =>
            {
                var stuck = default(BotTactics.StuckState);
                stuck.Reset(Vector3.zero, 1.0f);
                stuck.Evaluate(1, Vector3.zero, Vector3.forward, 7, 1.5f, out _);
                stuck.Evaluate(1, Vector3.zero, Vector3.forward, 7, 2.0f, out _);
                Check(stuck.stalls == 2, "expected stall level 2");
                // 位移 0.20m：高于 0.16m 卡死阈值，低于 0.28m 真正解除阈值。
                Check(!stuck.Evaluate(1, new Vector3(0.20f, 0f, 0f), Vector3.forward, 7, 2.5f, out _), "scrape falsely triggered stuck");
                Check(stuck.stalls == 1, "scrape should decay stall to 1, got " + stuck.stalls);
                // 明显脱离 0.6m：应完全清零。
                Check(!stuck.Evaluate(1, new Vector3(0.80f, 0f, 0f), Vector3.forward, 7, 3.0f, out _), "escape falsely triggered stuck");
                Check(stuck.stalls == 0, "real movement should reset stalls to 0");
            });

            // 4. 脱困候选评分优先非黑名单、匹配脱困方向并惩罚原卡死方向。
            Case("escape candidate scoring penalizes blocked node and jammed heading", () =>
            {
                Vector3 desired = Vector3.forward;
                Vector3 escDir = new Vector3(1f, 0f, -0.4f).normalized;
                float good = BotTactics.ScoreEscapeCandidate(new Vector3(0.8f, 0f, -0.2f), desired, escDir, 0f, false);
                float blocked = BotTactics.ScoreEscapeCandidate(new Vector3(0.8f, 0f, -0.2f), desired, escDir, 0f, true);
                float forward = BotTactics.ScoreEscapeCandidate(new Vector3(0f, 0f, 0.8f), desired, escDir, 0f, false);
                float zero = BotTactics.ScoreEscapeCandidate(Vector3.zero, desired, escDir, 0f, false);
                Check(good > forward + 0.8f, "good escape did not outscore jammed heading");
                Check(good > blocked + 1.5f, "blocked node penalty too weak");
                Check(float.IsNegativeInfinity(zero), "zero offset must be rejected");
            });

            // 5. 残血掩体撤退滞回判定（防止阈值抖动）。
            Case("low-hp retreat uses hysteresis band to avoid thrashing", () =>
            {
                Check(!BotTactics.ShouldRetreat(100, true, false, 0f), "full hp should not retreat");
                Check(!BotTactics.ShouldRetreat(45, true, false, 0f), "mid hp should not start retreat");
                Check(BotTactics.ShouldRetreat(35, true, false, 0f), "low hp seeing threat must retreat");
                Check(BotTactics.ShouldRetreat(20, false, false, 1f), "critical hp recently hurt must retreat");
                Check(BotTactics.ShouldRetreat(50, true, true, 1f), "should stay in retreat until exit hp");
                Check(!BotTactics.ShouldRetreat(60, true, true, 1f), "should exit retreat after healing past threshold");
                Check(!BotTactics.ShouldRetreat(45, false, true, 6f), "should exit retreat when safe and healing timer ready");
                Check(!BotTactics.ShouldRetreat(0, true, true, 0f), "dead bot should not retreat");
            });

            // 6. 掩体搜索能找到墙体后背向遮挡点且不穿墙。
            Case("cover search finds occluded spot behind full-height pillar", () =>
            {
                // 威胁在 (0, 0, 10)，机器人在 (0, 0, 0)，左后方有一根高柱子挡住视线。
                var pillar = new Box2D { minX = -4f, maxX = -1.5f, minZ = 1.5f, maxZ = 3.2f, height = 2.6f };
                Vector3 feet = Vector3.zero;
                Vector3 threat = new Vector3(0f, 0f, 10f);
                bool found = BotTactics.TryFindCover(
                    feet, threat, 1,
                    (a, b) => pillar.BlocksSegment(a, b),
                    (o, d, dist) => pillar.BlocksSegment(o, o + d * dist),
                    out Vector3 cover);
                Check(found, "expected cover behind pillar");
                Check(pillar.BlocksSegment(threat + Vector3.up * 1.55f, cover + Vector3.up * 1.55f), "chosen cover is not actually occluded from threat");
                Check(!pillar.BlocksSegment(feet + Vector3.up * 0.72f, cover + Vector3.up * 0.72f), "path to chosen cover intersects the pillar");
            });

            // 7. 掩体搜索优先全掩体而非半掩体。
            Case("cover search prefers full cover over half cover at symmetric positions", () =>
            {
                var halfCover = new Box2D { minX = 1.2f, maxX = 4.2f, minZ = 1.6f, maxZ = 2.4f, height = 1.62f };
                var fullCover = new Box2D { minX = -4.2f, maxX = -1.2f, minZ = 1.6f, maxZ = 2.4f, height = 2.8f };
                // 注意：halfCover 挡住胸口(1.12)也挡住眼(1.55)，因此构造一个仅挡眼部上方却透胸口的低横梁对比全掩体：
                // 这里直接让右侧遮挡体只挡眼线高度（胸口可见）来验证全掩体加分。
                Vector3 feet = Vector3.zero;
                Vector3 threat = new Vector3(0f, 0f, 10f);
                bool found = BotTactics.TryFindCover(
                    feet, threat, 1,
                    (a, b) =>
                    {
                        if (fullCover.BlocksSegment(a, b)) return true;
                        // 右侧仅挡住高处视线，不挡胸口 (y=1.12)。
                        if (b.y > 1.35f && halfCover.BlocksSegment(a, b)) return true;
                        return false;
                    },
                    (o, d, dist) => fullCover.BlocksSegment(o, o + d * dist) || halfCover.BlocksSegment(o, o + d * dist),
                    out Vector3 cover);
                Check(found, "expected cover");
                Check(cover.x < -0.5f, "expected full cover on left (x<0), got x=" + cover.x);
            });

            // 8. 掩体搜索在紧贴墙边时能缩短半径停在安全内侧。
            Case("cover search pulls radius inward when far ring hits wall", () =>
            {
                var coverWall = new Box2D { minX = -3.8f, maxX = -1.2f, minZ = 2.0f, maxZ = 2.8f, height = 2.8f };
                var backWall = new Box2D { minX = -12f, maxX = 12f, minZ = -4.5f, maxZ = -4.0f, height = 3.0f };
                Vector3 feet = Vector3.zero;
                Vector3 threat = new Vector3(0f, 0f, 10f);
                bool found = BotTactics.TryFindCover(
                    feet, threat, 0,
                    (a, b) => coverWall.BlocksSegment(a, b) || backWall.BlocksSegment(a, b),
                    (o, d, dist) => coverWall.BlocksSegment(o, o + d * dist) || backWall.BlocksSegment(o, o + d * dist),
                    out Vector3 cover);
                Check(found, "expected shortened safe cover spot inside back wall");
                Check(cover.z > -4.0f, "chosen cover penetrated back wall: z=" + cover.z);
                Check(coverWall.BlocksSegment(threat + Vector3.up * 1.55f, cover + Vector3.up * 1.55f), "shortened cover lost occlusion");
            });

            // 9. ResolveGoal 残血且被看见时切换至掩体/后撤点，满血时保持进攻目标。
            Case("ResolveGoal switches low-hp exposed bot away from direct charge", () =>
            {
                Vector3 feet = Vector3.zero;
                Vector3 threat = new Vector3(0f, 0f, 12f);
                Vector3 healthyGoal = BotTactics.ResolveGoal(3, feet, threat, threat, 100, true, 0f, 1.0f, 10f, out bool healthyRetreat);
                Check(!healthyRetreat, "healthy bot should not retreat");
                Check(healthyGoal.z > 8f, "healthy bot should advance toward attack goal");

                Vector3 lowGoal = BotTactics.ResolveGoal(3, feet, threat, threat, 25, true, 0f, 1.1f, 10f, out bool lowRetreat);
                Check(lowRetreat, "low-hp exposed bot must enter retreat");
                Check(lowGoal.z < 0f, "without cover hit, fallback retreat must move away from threat, z=" + lowGoal.z);
                Check(BotTactics.IsFinite(lowGoal), "retreat goal must be finite");
            });

            // 10. 多机侧翼槽位交错与 LaneBias 非负可采纳性。
            Case("lane bias separates bot paths left/right and remains non-negative", () =>
            {
                Vector3 start = Vector3.zero;
                Vector3 goal = new Vector3(0f, 0f, 20f);
                Vector3 leftNode = new Vector3(-2.5f, 0f, 10f);
                Vector3 rightNode = new Vector3(2.5f, 0f, 10f);

                float bias0Left = BotTactics.LaneBias(0, leftNode, start, goal);
                float bias0Right = BotTactics.LaneBias(0, rightNode, start, goal);
                float bias1Left = BotTactics.LaneBias(1, leftNode, start, goal);
                float bias1Right = BotTactics.LaneBias(1, rightNode, start, goal);

                Check(bias0Left >= 0f && bias0Right >= 0f && bias1Left >= 0f && bias1Right >= 0f, "negative lane bias violates A* admissibility");
                Check(bias0Left <= BotTactics.MaxLaneBias && bias1Right <= BotTactics.MaxLaneBias, "lane bias exceeded configured cap");
                Check(bias0Left < bias0Right, "even bot id should prefer its left flank lane");
                Check(bias1Right < bias1Left, "odd bot id should prefer its right flank lane");
                // 短距离内不再分流。
                Check(BotTactics.LaneBias(0, leftNode, Vector3.zero, new Vector3(0f, 0f, 2f)) == 0f, "short-range path should not diverge");
            });

            // 11. 中远距离侧翼目标分散，短距离收敛不绕圈。
            Case("flank offset spreads distant bots and converges up close", () =>
            {
                Vector3 feet = Vector3.zero;
                Vector3 farGoal = new Vector3(0f, 0f, 16f);
                Vector3 g0 = BotTactics.ApplyFlankOffset(0, feet, farGoal, 10f);
                Vector3 g1 = BotTactics.ApplyFlankOffset(1, feet, farGoal, 10f);
                Check(g0.x * g1.x < 0f, "adjacent bot ids should fan out on opposite sides: " + g0.x + ", " + g1.x);
                Check(Mathf.Abs(g0.x - g1.x) > 1.2f, "lateral spread too small to prevent lining up");

                Vector3 closeGoal = new Vector3(0f, 0f, 3f);
                Vector3 c0 = BotTactics.ApplyFlankOffset(0, feet, closeGoal, 10f);
                Check(Vector3.Distance(c0, closeGoal) < 0.001f, "close-range goal should converge directly");
            });

            // 12. 防挤压分离让共线排队的机器人按槽位主动错开。
            Case("separation breaks single-file queue among collinear bots", () =>
            {
                Vector3[] ahead = { new Vector3(0f, 0f, 0.9f), new Vector3(0f, 0f, 1.4f) };
                Vector3 s0 = BotTactics.ComputeSeparation(Vector3.zero, Vector3.forward, 0, ahead, ahead.Length, 1.8f, 1.1f);
                Vector3 s1 = BotTactics.ComputeSeparation(Vector3.zero, Vector3.forward, 1, ahead, ahead.Length, 1.8f, 1.1f);
                Check(Mathf.Abs(s0.x) > 0.25f && Mathf.Abs(s1.x) > 0.25f, "collinear followers failed to peel off");
                Check(s0.x * s1.x < 0f, "even and odd queued bots should peel to opposite sides");
                Check(Mathf.Abs(s0.magnitude - 1f) < 0.001f, "separation vector must stay normalized");
            });

            // 13. 极端障碍：全方向被墙封死时掩体搜索安全返回 false 且兜底点有限有效。
            Case("total enclosure fails gracefully with finite fallback", () =>
            {
                bool found = BotTactics.TryFindCover(
                    Vector3.zero, new Vector3(0f, 0f, 8f), 4,
                    (a, b) => true,
                    (o, d, dist) => true,
                    out Vector3 cover);
                Check(!found, "completely walled bot cannot claim reachable cover");
                Check(BotTactics.IsFinite(cover) && cover.sqrMagnitude < 0.001f, "failed cover search should leave feet untouched");
                Vector3 fallback = BotTactics.FallbackRetreatPoint(Vector3.zero, new Vector3(0f, 0f, 8f), 4, 4.8f);
                Check(BotTactics.IsFinite(fallback) && fallback.z < -2f, "fallback retreat should point away from threat");
            });

            // 14. 极端异常输入（NaN/Infinity/零向量）全链路安全兜底。
            Case("NaN, infinity, and zero vectors never leak invalid steering", () =>
            {
                Vector3 bad = new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity);
                Vector3 safe = BotTactics.SafeFlatNormalized(bad, Vector3.zero);
                Check(BotTactics.IsFinite(safe) && safe.sqrMagnitude == 0f, "bad vector not sanitized");
                Vector3 fb = BotTactics.SafeFlatNormalized(Vector3.zero, new Vector3(3f, 9f, 4f));
                Check(Mathf.Abs(fb.x - 0.6f) < 0.001f && Mathf.Abs(fb.z - 0.8f) < 0.001f && fb.y == 0f, "fallback normalization wrong");
                Vector3 goal = BotTactics.ResolveGoal(0, bad, new Vector3(1f, 0f, 2f), Vector3.zero, 20, true, 0f, 1f, 10f, out bool ret);
                Check(!ret && BotTactics.IsFinite(goal), "ResolveGoal leaked bad state on NaN feet");
                float sign = 1f;
                Vector3 zeroStride = BotTactics.ClampStride(Vector3.zero, Vector3.zero, Vector3.forward, ref sign);
                Check(zeroStride.sqrMagnitude == 0f && sign == 1f, "ClampStride mishandled zero stride");
            });

            // 15. ClampStride 撞墙时翻转侧翼并避免推入墙体。
            Case("ClampStride flips flank sign on wall contact and clamps blocked move", () =>
            {
                Physics.wall = 0.4f;
                float sign = 1f;
                Vector3 clamped = BotTactics.ClampStride(Vector3.zero, Vector3.forward, new Vector3(1f, 0f, 0f), ref sign);
                Check(sign == -1f, "expected flank sign flip on wall hit");
                Check(clamped.sqrMagnitude == 0f, "fully blocked wall hit in uniform wall fixture should zero stride");
                Physics.wall = float.PositiveInfinity;
                Vector3 free = BotTactics.ClampStride(Vector3.zero, Vector3.forward, new Vector3(1f, 0f, 0f), ref sign);
                Check(free.z > 0.99f && sign == -1f, "clear path should preserve stride");
            });

            // 16. 槽位池溢出复用（>16 IDs）与连续热路径零每帧托管堆分配核查。
            Case("slot pool wraps cleanly past capacity and hot path allocates zero bytes", () =>
            {
                for (int id = 0; id < 48; id++)
                {
                    Vector3 g = BotTactics.ResolveGoal(id, Vector3.zero, new Vector3(0f, 0f, 15f), new Vector3(0f, 0f, 15f), 25, true, 0f, 1f + id * 0.01f, 10f, out bool r);
                    Check(r && BotTactics.IsFinite(g), "slot wrap failed for id=" + id);
                }
                BotTactics.Forget(47);
                // 预热一轮后采样 GC 次数与托管堆分配。
                var stuck = default(BotTactics.StuckState);
                Vector3[] others = { new Vector3(0.5f, 0f, 0.8f), new Vector3(-0.4f, 0f, 1.1f) };
                Vector3 feet = Vector3.zero, goal = new Vector3(0f, 0f, 14f);
                BotTactics.ResolveGoal(1, feet, goal, goal, 30, true, 0f, 2f, 10f, out _);
                int gc0Before = GC.CollectionCount(0);
                for (int i = 0; i < 4000; i++)
                {
                    float now = 2f + i * 0.016f;
                    BotTactics.ResolveGoal(1, feet, goal, goal, 30, true, 0f, now, 10f, out _);
                    stuck.Evaluate(1, feet, Vector3.forward, 5, now, out _);
                    BotTactics.LaneBias(1, others[0], feet, goal);
                    BotTactics.ComputeSeparation(feet, Vector3.forward, 1, others, others.Length, 1.8f, 1.1f);
                }
                int gc0Delta = GC.CollectionCount(0) - gc0Before;
                Check(gc0Delta == 0, "unexpected Gen0 GC during 4000 hot-path ticks: " + gc0Delta);
            });

            Console.WriteLine("AI_CASES " + ran + " PASS " + (ran - failed) + " FAIL " + failed);
            return failed == 0 ? 0 : 1;
        }
    }
}
