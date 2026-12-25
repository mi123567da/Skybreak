using System;
using UnityEngine;

namespace Skybreak
{
    /// <summary>
    /// 机器人战术 AI 纯逻辑模块（零每帧托管堆分配）。
    /// 负责：卡死检测与切线/反向脱困状态机、残血掩体撤退评估、侧翼槽位分流与安全向量兜底。
    /// 仅依赖 UnityEngine 基础值类型与基础 Physics 查询，可直接纳入无编辑器逻辑测试。
    /// </summary>
    public static class BotTactics
    {
        public const int LowHpThreshold = 38;
        public const int LowHpEvadeThreshold = 35;
        public const float LowHpEvadeWindow = 1.2f;
        public const int CriticalHpThreshold = 22;
        public const int RetreatExitHp = 58;
        public const float StuckWindow = 0.45f;
        public const float StuckDistance = 0.16f;
        public const float StuckClearDistance = 0.28f;
        public const float EscapeDurationBase = 0.28f;
        public const float EscapeDurationStep = 0.08f;
        public const float EscapeDurationMax = 0.56f;
        public const float BlockedNodeCooldown = 1.0f;
        public const float CoverNearRadius = 3.2f;
        public const float CoverFarRadius = 6.2f;
        public const float CoverMinDist = 1.2f;
        public const float CoverClearance = 0.45f;
        public const float CoverHoldSeconds = 1.15f;
        public const float CoverRescanSeconds = 0.35f;
        public const float MaxLaneBias = 0.36f;

        const float EyeHeight = 1.55f;
        const float ChestHeight = 1.12f;
        const float WaistHeight = 0.72f;
        const float StuckDistSqr = StuckDistance * StuckDistance;
        const float ClearDistSqr = StuckClearDistance * StuckClearDistance;
        const float MinVecSqr = 0.000001f;
        const float TwoPi = 6.2831853f;
        const int MaxSlots = 16;
        const int CoverProbeCount = 12;

        // 预分配 12 方向单位水平向量（30 度间隔），杜绝运行期三角函数重复计算与堆分配。
        static readonly Vector3[] CoverDirs = BuildCoverDirs();
        // 预分配环形半径倍增表。
        static readonly float[] CoverRadii = { CoverNearRadius, CoverFarRadius };
        // 预分配机器人战术槽位表，复用所有状态，零每帧堆分配。
        static readonly BotSlotState[] Slots = new BotSlotState[MaxSlots];
        static readonly float[] LaneOffsets = { -1f, 1f, -2f, 2f, -0.5f, 0.5f, -1.5f, 1.5f };

        static Vector3[] BuildCoverDirs()
        {
            var dirs = new Vector3[CoverProbeCount];
            for (int i = 0; i < CoverProbeCount; i++)
            {
                float angle = i * (TwoPi / CoverProbeCount);
                dirs[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            }
            return dirs;
        }

        // 卡死检测与阶梯切线/反向脱困状态（值类型，可内嵌到 ArenaNav.Agent 或槽位表）。
        public struct StuckState
        {
            public Vector3 samplePos;
            public Vector3 escapeDir;
            public float sampleAt;
            public float escapeUntil;
            public float blockedUntil;
            public int blockedNode;
            public int stalls;
            public bool initialized;

            public void Reset(Vector3 feet, float now)
            {
                samplePos = feet;
                sampleAt = now + StuckWindow;
                escapeDir = Vector3.zero;
                escapeUntil = 0f;
                blockedNode = 0;
                blockedUntil = 0f;
                stalls = 0;
                initialized = true;
            }

            public void NotifyArrived(Vector3 feet, float now)
            {
                samplePos = feet;
                sampleAt = now + StuckWindow;
                escapeUntil = 0f;
                stalls = 0;
                initialized = true;
            }

            public bool IsNodeBlocked(int node, float now)
            {
                return node != 0 && node == blockedNode && now < blockedUntil;
            }

            public bool Evaluate(int botId, Vector3 feet, Vector3 desiredDir, int targetNode,
                                 float now, out Vector3 escapeBias)
            {
                escapeBias = Vector3.zero;
                if (!initialized)
                {
                    Reset(feet, now);
                    return false;
                }
                if (now < sampleAt) return false;

                float movedSqr = FlatSqrDistance(feet, samplePos);
                samplePos = feet;
                sampleAt = now + StuckWindow;

                if (movedSqr >= StuckDistSqr)
                {
                    // 只有明显离开原地才清零卡死阶梯；贴着墙边蹭滑仅温和衰减，防止反复左右抽搐。
                    if (movedSqr >= ClearDistSqr) stalls = 0;
                    else if (stalls > 0) stalls--;
                    return false;
                }

                stalls = stalls < 6 ? stalls + 1 : 6;
                Vector3 forward = SafeFlatNormalized(desiredDir, Vector3.forward);
                Vector3 right = new Vector3(forward.z, 0f, -forward.x);
                float sideSign = ((botId + stalls) & 1) == 0 ? 1f : -1f;

                if (stalls == 1)
                {
                    // 一级卡死：偏向机器人对应侧的切线方向脱困，略微后撤。
                    escapeBias = SafeFlatNormalized(right * sideSign - forward * 0.45f, right * sideSign);
                }
                else if (stalls == 2)
                {
                    // 二级卡死：切到反侧切线并加强后撤，消除门框/箱角同侧反复碰撞。
                    escapeBias = SafeFlatNormalized(right * sideSign * 1.15f - forward * 0.72f, -forward);
                }
                else
                {
                    // 三级及以上卡死：强力反向脱困并交错摆动，彻底退出死胡同/箱角。
                    escapeBias = SafeFlatNormalized(-forward * 1.25f + right * sideSign * 0.6f, -forward);
                }

                escapeDir = escapeBias;
                escapeUntil = now + Mathf.Min(EscapeDurationMax, EscapeDurationBase + (stalls - 1) * EscapeDurationStep);
                if (targetNode != 0)
                {
                    blockedNode = targetNode;
                    blockedUntil = now + BlockedNodeCooldown + Mathf.Min(stalls - 1, 3) * 0.25f;
                }
                return true;
            }
        }

        struct BotSlotState
        {
            public bool active;
            public int id;
            public float lastSeen;
            public Vector3 lastPos;
            public int lastHp;
            public bool retreating;
            public bool hasCoverGoal;
            public Vector3 coverGoal;
            public float coverUntil;
            public float nextCoverScan;
        }

        /// <summary>清空全部预分配槽位状态（用于对局重开或单元测试隔离）。</summary>
        public static void ResetAll()
        {
            for (int i = 0; i < MaxSlots; i++) Slots[i] = default;
        }

        /// <summary>释放单个机器人的战术状态（与 ArenaNav.Forget 联动）。</summary>
        public static void Forget(int botId)
        {
            for (int i = 0; i < MaxSlots; i++)
            {
                if (Slots[i].active && Slots[i].id == botId)
                {
                    Slots[i] = default;
                    return;
                }
            }
        }

        static int AcquireSlot(int botId, Vector3 feet, int hp, float now)
        {
            int match = -1, empty = -1, oldest = 0;
            float oldestTime = float.PositiveInfinity;
            for (int i = 0; i < MaxSlots; i++)
            {
                if (Slots[i].active)
                {
                    if (Slots[i].id == botId) { match = i; break; }
                    if (Slots[i].lastSeen < oldestTime) { oldestTime = Slots[i].lastSeen; oldest = i; }
                }
                else if (empty < 0)
                {
                    empty = i;
                }
            }
            int idx = match >= 0 ? match : (empty >= 0 ? empty : oldest);
            bool reset = match < 0
                || now - Slots[idx].lastSeen > 0.75f
                || FlatSqrDistance(feet, Slots[idx].lastPos) > 16f
                || hp > Slots[idx].lastHp + 20;
            if (reset)
            {
                Slots[idx] = default;
                Slots[idx].active = true;
                Slots[idx].id = botId;
            }
            Slots[idx].lastSeen = now;
            Slots[idx].lastPos = feet;
            Slots[idx].lastHp = hp;
            return idx;
        }

        public static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        public static float FlatSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        /// <summary>安全水平归一化：过滤 NaN/Infinity 与近零长度，绝不返回非法向量。</summary>
        public static Vector3 SafeFlatNormalized(Vector3 v, Vector3 fallback)
        {
            if (!IsFinite(v)) v = Vector3.zero;
            v.y = 0f;
            float sqr = v.x * v.x + v.z * v.z;
            if (sqr > MinVecSqr)
            {
                float inv = 1f / Mathf.Sqrt(sqr);
                return new Vector3(v.x * inv, 0f, v.z * inv);
            }
            if (!IsFinite(fallback)) return Vector3.zero;
            fallback.y = 0f;
            float fSqr = fallback.x * fallback.x + fallback.z * fallback.z;
            if (fSqr <= MinVecSqr) return Vector3.zero;
            float fInv = 1f / Mathf.Sqrt(fSqr);
            return new Vector3(fallback.x * fInv, 0f, fallback.z * fInv);
        }

        /// <summary>确定性槽位偏置索引（非零左右交错），减少多机挤在中轴线。</summary>
        public static float LaneSign(int botId)
        {
            int index = ((botId % LaneOffsets.Length) + LaneOffsets.Length) % LaneOffsets.Length;
            return LaneOffsets[index];
        }

        /// <summary>
        /// 计算 A* 节点的轻微侧翼分流非负代价（0 ~ MaxLaneBias），保持启发式可采纳性。
        /// </summary>
        public static float LaneBias(int botId, Vector3 nodePos, Vector3 startPos, Vector3 goalPos)
        {
            float dx = goalPos.x - startPos.x;
            float dz = goalPos.z - startPos.z;
            float lenSqr = dx * dx + dz * dz;
            if (lenSqr < 9f) return 0f; // 短距离直接收敛，不再分流绕弯。

            float invLen = 1f / Mathf.Sqrt(lenSqr);
            // 起点->目标的右法线。
            float rx = dz * invLen;
            float rz = -dx * invLen;
            float perp = (nodePos.x - startPos.x) * rx + (nodePos.z - startPos.z) * rz;
            float lane = LaneSign(botId);
            // 与目标侧翼槽位同侧则 0 代价，反侧施加轻微递增代价，使多机自然分翼。
            float preferredSide = lane * 1.1f;
            float diff = Mathf.Abs(perp - preferredSide);
            return Mathf.Min(MaxLaneBias, diff * 0.045f);
        }

        /// <summary>为脱困候选邻居节点评分（方向契合优先、惩罚原卡死方向与黑名单节点）。</summary>
        public static float ScoreEscapeCandidate(Vector3 candidateOffset, Vector3 desiredDir,
                                                 Vector3 escapeDir, float nodePenalty, bool isBlockedNode)
        {
            Vector3 dir = SafeFlatNormalized(candidateOffset, Vector3.zero);
            if (dir.sqrMagnitude <= MinVecSqr) return float.NegativeInfinity;
            float dist = Mathf.Sqrt(candidateOffset.x * candidateOffset.x + candidateOffset.z * candidateOffset.z);
            float distBonus = Mathf.Min(0.45f, dist * 0.35f);
            float score = Vector3.Dot(dir, escapeDir) * 1.25f
                        - Vector3.Dot(dir, desiredDir) * 0.60f
                        - nodePenalty * 0.75f
                        + distBonus;
            if (isBlockedNode) score -= 2.0f;
            return score;
        }

        /// <summary>残血战术撤退滞回判定：防止血线在阈值边缘反复横跳。</summary>
        public static bool ShouldRetreat(int hp, bool seesThreat, bool wasRetreating, float sinceHurt)
        {
            if (hp <= 0) return false;
            if (!wasRetreating)
                return (hp <= LowHpThreshold && seesThreat)
                    || (hp < LowHpEvadeThreshold && sinceHurt < LowHpEvadeWindow)
                    || (hp <= CriticalHpThreshold && sinceHurt < 4.5f);
            if (hp >= RetreatExitHp) return false;
            if (!seesThreat && sinceHurt >= 5.0f) return false;
            return true;
        }

        /// <summary>
        /// 结合机器人血量与视线状态决定移动目标：残血且暴露时优先撤往最近掩体回血。
        /// 无托管堆分配。
        /// </summary>
        public static Vector3 ResolveGoal(int botId, Vector3 feet, Vector3 attackGoal, Vector3 threatPos,
                                          int hp, bool seesThreat, float sinceHurt, float now,
                                          float desiredRange, out bool retreating)
        {
            retreating = false;
            if (!IsFinite(feet) || !IsFinite(attackGoal) || !IsFinite(threatPos))
                return IsFinite(attackGoal) ? attackGoal : Vector3.zero;

            int idx = AcquireSlot(botId, feet, hp, now);
            bool wantRetreat = ShouldRetreat(hp, seesThreat, Slots[idx].retreating, sinceHurt);
            Slots[idx].retreating = wantRetreat;
            if (!wantRetreat)
            {
                Slots[idx].hasCoverGoal = false;
                return ApplyFlankOffset(botId, feet, attackGoal, desiredRange);
            }

            retreating = true;
            bool needRescan = !Slots[idx].hasCoverGoal
                || now >= Slots[idx].nextCoverScan
                || FlatSqrDistance(feet, Slots[idx].coverGoal) < 0.36f
                || (now >= Slots[idx].coverUntil && seesThreat);

            if (needRescan)
            {
                Slots[idx].nextCoverScan = now + CoverRescanSeconds;
                if (TryFindCoverDefault(feet, threatPos, botId, out Vector3 found))
                {
                    Slots[idx].hasCoverGoal = true;
                    Slots[idx].coverGoal = found;
                    Slots[idx].coverUntil = now + CoverHoldSeconds;
                }
                else
                {
                    // 极端开阔地无掩体：沿远离威胁并带槽位切向的安全方向后撤。
                    Slots[idx].hasCoverGoal = true;
                    Slots[idx].coverGoal = FallbackRetreatPoint(feet, threatPos, botId, 4.8f);
                    Slots[idx].coverUntil = now + 0.5f;
                }
            }
            return Slots[idx].coverGoal;
        }

        /// <summary>在中远距离追击时为不同机器人槽位注入轻微侧翼目标偏移，减少排队直线冲锋。</summary>
        public static Vector3 ApplyFlankOffset(int botId, Vector3 feet, Vector3 goal, float desiredRange)
        {
            float distSqr = FlatSqrDistance(feet, goal);
            float threshold = Mathf.Max(6f, desiredRange * 0.85f);
            if (distSqr < threshold * threshold) return goal;
            Vector3 toGoal = SafeFlatNormalized(goal - feet, Vector3.zero);
            if (toGoal.sqrMagnitude <= MinVecSqr) return goal;
            Vector3 right = new Vector3(toGoal.z, 0f, -toGoal.x);
            float offset = Mathf.Clamp(LaneSign(botId) * 0.85f, -2.1f, 2.1f);
            return goal + right * offset;
        }

        /// <summary>零分配侧翼与墙面安全钳制：避免侧翼叠加将机器人推入墙体，零向量不调用射线。</summary>
        public static Vector3 ClampStride(Vector3 feet, Vector3 stride, Vector3 flank, ref float flankSign)
        {
            if (!IsFinite(stride) || stride.sqrMagnitude < MinVecSqr) return Vector3.zero;
            Vector3 flat = new Vector3(stride.x, 0f, stride.z);
            float mag = flat.magnitude;
            if (mag < 0.001f) return Vector3.zero;
            Vector3 dir = flat * (1f / mag);
            Vector3 origin = feet + Vector3.up * WaistHeight;
            if (!DefaultWallHit(origin, dir, 0.85f)) return flat;

            flankSign *= -1f;
            Vector3 alt = new Vector3(flat.x - flank.x * 1.4f, 0f, flat.z - flank.z * 1.4f);
            Vector3 altDir = SafeFlatNormalized(alt, Vector3.zero);
            if (altDir.sqrMagnitude > MinVecSqr && !DefaultWallHit(origin, altDir, 0.85f))
                return altDir * Mathf.Min(mag, 1f);
            return Vector3.zero;
        }

        /// <summary>极端无掩体或全阻挡时的安全撤退兜底点，保证有限且远离威胁。</summary>
        public static Vector3 FallbackRetreatPoint(Vector3 feet, Vector3 threatPos, int botId, float distance)
        {
            Vector3 away = SafeFlatNormalized(feet - threatPos, Vector3.forward);
            Vector3 right = new Vector3(away.z, 0f, -away.x);
            float side = LaneSign(botId) >= 0f ? 1f : -1f;
            Vector3 retreatDir = SafeFlatNormalized(away * 1.15f + right * side * 0.5f, away);
            return feet + retreatDir * Mathf.Max(1.5f, distance);
        }

        static bool DefaultLineBlocked(Vector3 from, Vector3 to)
        {
            return Physics.Linecast(from, to, 1, QueryTriggerInteraction.Ignore);
        }

        static bool DefaultWallHit(Vector3 origin, Vector3 dir, float distance)
        {
            return Physics.Raycast(origin, dir, out _, distance, 1, QueryTriggerInteraction.Ignore);
        }

        /// <summary>使用默认 Physics 射线/视线查询最近掩体（零委托分配）。</summary>
        public static bool TryFindCoverDefault(Vector3 feet, Vector3 threatPos, int botId, out Vector3 coverPoint)
        {
            return TryFindCoverCore(feet, threatPos, botId, null, null, true, out coverPoint);
        }

        /// <summary>
        /// 可注入探针的掩体搜索接口（供无 Unity 编辑器逻辑测试使用）。
        /// isLineBlocked(a, b) 返回 true 表示视线被墙/掩体遮挡；
        /// isWallHit(origin, dir, dist) 返回 true 表示路径遇阻。
        /// </summary>
        public static bool TryFindCover(Vector3 feet, Vector3 threatPos, int botId,
                                        Func<Vector3, Vector3, bool> isLineBlocked,
                                        Func<Vector3, Vector3, float, bool> isWallHit,
                                        out Vector3 coverPoint)
        {
            coverPoint = feet;
            if (isLineBlocked == null || isWallHit == null) return false;
            return TryFindCoverCore(feet, threatPos, botId, isLineBlocked, isWallHit, false, out coverPoint);
        }

        static bool TryFindCoverCore(Vector3 feet, Vector3 threatPos, int botId,
                                     Func<Vector3, Vector3, bool> isLineBlocked,
                                     Func<Vector3, Vector3, float, bool> isWallHit,
                                     bool usePhysics, out Vector3 coverPoint)
        {
            coverPoint = feet;
            if (!IsFinite(feet) || !IsFinite(threatPos)) return false;

            Vector3 away = SafeFlatNormalized(feet - threatPos, Vector3.forward);
            Vector3 threatEye = threatPos + Vector3.up * EyeHeight;
            Vector3 feetWaist = feet + Vector3.up * WaistHeight;
            int startIdx = ((botId * 3) % CoverProbeCount + CoverProbeCount) % CoverProbeCount;
            float sideBias = LaneSign(botId) >= 0f ? 1f : -1f;
            Vector3 right = new Vector3(away.z, 0f, -away.x) * sideBias;
            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int r = 0; r < CoverRadii.Length; r++)
            {
                float radius = CoverRadii[r];
                for (int k = 0; k < CoverProbeCount; k++)
                {
                    Vector3 dir = CoverDirs[(startIdx + k) % CoverProbeCount];
                    float probeDist = radius;
                    bool blocked = usePhysics
                        ? DefaultWallHit(feetWaist, dir, probeDist + CoverClearance)
                        : isWallHit(feetWaist, dir, probeDist + CoverClearance);
                    if (blocked)
                    {
                        // 尝试缩短距离以停在掩体/墙面安全内侧。
                        probeDist = Mathf.Max(CoverMinDist, radius * 0.55f);
                        bool shortBlocked = usePhysics
                            ? DefaultWallHit(feetWaist, dir, probeDist + CoverClearance)
                            : isWallHit(feetWaist, dir, probeDist + CoverClearance);
                        if (shortBlocked) continue;
                    }

                    Vector3 candidate = feet + dir * probeDist;
                    Vector3 candEye = candidate + Vector3.up * EyeHeight;
                    bool eyeHidden = usePhysics
                        ? DefaultLineBlocked(threatEye, candEye)
                        : isLineBlocked(threatEye, candEye);
                    if (!eyeHidden) continue;

                    Vector3 candChest = candidate + Vector3.up * ChestHeight;
                    bool chestHidden = usePhysics
                        ? DefaultLineBlocked(threatEye, candChest)
                        : isLineBlocked(threatEye, candChest);

                    float distFromThreat = Mathf.Sqrt(FlatSqrDistance(candidate, threatPos));
                    float score = Vector3.Dot(dir, away) * 2.2f
                                + Vector3.Dot(dir, right) * 0.35f
                                + (chestHidden ? 1.25f : 0f)
                                + Mathf.Min(distFromThreat, 14f) * 0.14f
                                - probeDist * 0.28f;
                    if (distFromThreat < 2.2f) score -= 2.5f;

                    if (!found || score > bestScore)
                    {
                        found = true;
                        bestScore = score;
                        coverPoint = candidate;
                    }
                }
            }
            return found;
        }

        /// <summary>纯计算防挤压分离向量（供多机拥挤测试与避障复用，零堆分配）。</summary>
        public static Vector3 ComputeSeparation(Vector3 feet, Vector3 forward, int botId,
                                                Vector3[] others, int otherCount,
                                                float maxDist, float maxLateral)
        {
            Vector3 fwd = SafeFlatNormalized(forward, Vector3.forward);
            if (others == null || otherCount <= 0 || fwd.sqrMagnitude <= MinVecSqr) return fwd;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            float maxDistSqr = maxDist * maxDist;
            float preferredSide = LaneSign(botId) >= 0f ? 1f : -1f;
            float shift = 0f;

            for (int i = 0; i < otherCount; i++)
            {
                Vector3 other = others[i];
                if (!IsFinite(other) || Mathf.Abs(other.y - feet.y) > 1.2f) continue;
                Vector3 offset = new Vector3(other.x - feet.x, 0f, other.z - feet.z);
                float d2 = offset.x * offset.x + offset.z * offset.z;
                if (d2 < 0.0001f || d2 > maxDistSqr) continue;
                if (Vector3.Dot(offset, fwd) < -0.15f) continue;
                float side = Vector3.Dot(offset, right);
                if (Mathf.Abs(side) > maxLateral) continue;
                // 若正前方几乎共线，按各自槽位倾向主动错开，避免纵队排队卡在同一直线。
                float pushDir = Mathf.Abs(side) > 0.08f ? (side > 0f ? -1f : 1f) : preferredSide;
                shift += pushDir * (maxDistSqr - d2) * 1.45f;
            }
            if (Mathf.Abs(shift) < 0.02f) return fwd;
            return SafeFlatNormalized(fwd + right * Mathf.Clamp(shift, -2f, 2f), fwd);
        }
    }
}
