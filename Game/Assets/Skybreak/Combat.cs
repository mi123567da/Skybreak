using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    public enum HitZone : byte
    {
        None = 0,
        Limbs = 1,
        Thigh = 2,
        Abdomen = 3,
        Chest = 4,
        Head = 5,
        Backstab = 6
    }

    public sealed partial class Relay
    {
        struct Elim { public string a, b, tag; public int weapon; public HitZone zone; public bool head, local, pierce; public float time; }
        static readonly string[] FeedWeaponTags = { "[AX-30]", "[SG-7]", "[VX-45]", "[MR-12]", "[SR-9]", "[P-19]", "[BF-1]", "[HE-1]" };
        readonly List<Elim> feed = new List<Elim>(6);
        float predictedShot, aimBloom, pierceUntil, streakBannerUntil, assistUntil, shutdownUntil;
        // Each press gets an id for this life. Automatic fire shares the id, with
        // one entry per predicted round. TCP preserves order within a press.
        int nextTriggerId;
        readonly Queue<(int triggerId, int gun)> pendingFire = new Queue<(int, int)>(16);
        bool ConsumePrediction(int triggerId, int weapon)
        {
            // Once a later press fires, earlier unmatched predictions were rejected.
            while (pendingFire.Count > 0 && pendingFire.Peek().triggerId < triggerId)
                pendingFire.Dequeue();
            if (pendingFire.Count == 0 || pendingFire.Peek().triggerId != triggerId ||
                pendingFire.Peek().gun != weapon) return false;
            pendingFire.Dequeue();
            return true;
        }
        int shotsSeen, ownShots, contacts, totalKills, lastDamage, pierceCount, streakBannerCount;
        string assistVictim = "", shutdownVictim = "";
        bool lastKillShutdown;
        const float VxFalloffStart = 10f, VxFalloffSpan = 16f;
        const float SgFalloffStart = 10f, SgFalloffSpan = 12f;
        const float PistolFalloffStart = 12f, PistolFalloffSpan = 16f;
        const float HumanSightRange = 95f;
        const float HumanFovCos = 0.64f; // 约 100° 水平可视角，与玩家默认 68° 垂直 FOV (16:9) 一致
        const float MeleeSlashRange = 2.45f, MeleeThrustRange = 2.65f;
        const float MeleeSlashDelay = .42f, MeleeThrustDelay = .68f;
        const int MeleeSlashDamage = 50, MeleeThrustDamage = 75, MeleeBackstabDamage = 120;
        const float GrenadeFuse = 2.0f, GrenadeRadius = 6.5f;
        internal const float GrenadeGravity = 20f;
        internal const float GrenadeStartOffset = 0.48f;
        internal const float GrenadeThrowSpeed = 18.5f, GrenadeLobSpeed = 10.5f;
        internal const float GrenadeThrowLift = 3.8f, GrenadeLobLift = 2.4f;
        internal const float GrenadeMinSpeedScale = 0.84f, GrenadeMaxSpeedScale = 1.24f;
        internal const float GrenadeMinLiftScale = 0.92f, GrenadeMaxLiftScale = 1.12f;
        internal const float GrenadeMoveInherit = 0.25f;
        const int GrenadeMaxDamage = 105, GrenadeMinDamage = 22;
        internal const float AssistWindow = 6f;
        internal const int AssistMinDamage = 35;
        internal const int ShutdownMinStreak = 3;
        internal const float MaxLagComp = 0.20f;
        internal const float GrenadePredictTimeout = 0.45f;
        struct Grenade { public Pilot owner; public Vector3 pos, vel; public float fuse; public Transform visual; public TrailRenderer trail; public bool predicted; public float spawnedAt; }
        readonly List<Grenade> grenades = new List<Grenade>(8);
        readonly Stack<Transform> grenadePool = new Stack<Transform>(8);

        internal static string HitZoneName(HitZone zone)
        {
            switch (zone)
            {
                case HitZone.Head: return "爆头";
                case HitZone.Chest: return "胸部";
                case HitZone.Abdomen: return "腹部";
                case HitZone.Thigh: return "大腿";
                case HitZone.Limbs: return "四肢";
                case HitZone.Backstab: return "背刺";
                default: return "躯干";
            }
        }

        internal static int ZoneDamage(int weapon, HitZone zone)
        {
            if (zone == HitZone.None) return 0;
            switch (weapon)
            {
                case 0: // AX-30：2 枪爆头击杀（52×2=104），胸部 5 枪
                    switch (zone) { case HitZone.Head: return 52; case HitZone.Chest: return 24; case HitZone.Abdomen: return 23; case HitZone.Thigh: return 20; default: return 18; }
                case 1: // SG-7 (单颗弹丸 x9，10m 起距衰减)
                    switch (zone) { case HitZone.Head: return 25; case HitZone.Chest: return 17; case HitZone.Abdomen: return 16; case HitZone.Thigh: return 14; default: return 13; }
                case 2: // VX-45 (10m 起距衰减)
                    switch (zone) { case HitZone.Head: return 25; case HitZone.Chest: return 15; case HitZone.Abdomen: return 14; case HitZone.Thigh: return 13; default: return 11; }
                case 3: // MR-12
                    switch (zone) { case HitZone.Head: return 108; case HitZone.Chest: return 56; case HitZone.Abdomen: return 53; case HitZone.Thigh: return 48; default: return 42; }
                case WeaponSniper: // SR-9 穿甲大狙：全部位一枪致死，直线穿透多名敌人
                    switch (zone) { case HitZone.Head: return 180; case HitZone.Chest: return 115; case HitZone.Abdomen: return 105; case HitZone.Thigh: return 105; default: return 100; }
                case WeaponPistol: // P-19 战术半自动手枪（12m 起距衰减，副武器补刀定位）
                    switch (zone) { case HitZone.Head: return 42; case HitZone.Chest: return 21; case HitZone.Abdomen: return 19; case HitZone.Thigh: return 15; default: return 13; }
                case WeaponKnife: // BF-1 蝴蝶刀
                    return zone == HitZone.Backstab ? MeleeBackstabDamage : MeleeSlashDamage;
                case WeaponGrenade: // HE-1 破片手雷
                    return GrenadeMaxDamage;
                default:
                    return 24;
            }
        }

        bool IsTeammate(Pilot a, Pilot b) => matchMode == 1 && a != null && b != null && a != b && a.faction == b.faction;

        internal readonly struct BotSkill
        {
            public readonly float reactMin, reactMax, alertReact, yawSpeed, pitchSpeed, scatter, aimHeight;
            public readonly float burstMin, burstMax, restMin, restMax, fireAngle, strafeBase, evadeBoost, evadeDur;
            public readonly float adsDist;
            public readonly bool tacticalRetreat;
            public BotSkill(float reactMin, float reactMax, float alertReact, float yawSpeed, float pitchSpeed,
                float scatter, float aimHeight, float burstMin, float burstMax, float restMin, float restMax, float fireAngle,
                float strafeBase, float evadeBoost, float evadeDur, float adsDist, bool tacticalRetreat)
            {
                this.reactMin = reactMin; this.reactMax = reactMax; this.alertReact = alertReact;
                this.yawSpeed = yawSpeed; this.pitchSpeed = pitchSpeed; this.scatter = scatter; this.aimHeight = aimHeight;
                this.burstMin = burstMin; this.burstMax = burstMax; this.restMin = restMin; this.restMax = restMax;
                this.fireAngle = fireAngle; this.strafeBase = strafeBase; this.evadeBoost = evadeBoost; this.evadeDur = evadeDur;
                this.adsDist = adsDist; this.tacticalRetreat = tacticalRetreat;
            }
        }
        // 0=简单, 1=中等(默认), 2=困难, 3=噩梦（纯策略与操作差异：位移、血量、伤害、子弹散布、可视角与视距 100% 同人类）
        static readonly BotSkill[] BotSkills = {
            new BotSkill(.50f, .92f, .30f, 150f, 100f, 1.45f, 1.12f, .24f, .48f, .55f, .95f, 11.0f, .45f, .75f, .22f, 999f, false),
            new BotSkill(.30f, .58f, .18f, 220f, 150f,  .98f, 1.22f, .30f, .65f, .30f, .62f,  9.0f, .72f, 1.25f, .36f, 999f, true),
            new BotSkill(.16f, .34f, .10f, 310f, 210f,  .58f, 1.38f, .45f, .85f, .15f, .35f,  7.0f, 1.00f, 1.45f, .48f, 12f,  true),
            new BotSkill(.08f, .18f, .05f, 420f, 290f,  .28f, 1.54f, .65f, 1.10f, .06f, .16f, 5.5f, 1.28f, 1.65f, .60f,  8f,  true)
        };
        internal static BotSkill SkillFor(int level) => BotSkills[Mathf.Clamp(level, 0, BotSkills.Length - 1)];
        sealed class Brain
        {
            public Pilot target;
            public Vector3 goal, error;
            public float nextThink, react, roam, dodge, burst, rest, jumpAt, evadeUntil, sign = 1;
            public bool sees;
        }
        bool Visible(Pilot a, Pilot b)
        {
            return !Physics.Linecast(a.Eye, b.Eye - Vector3.up * .14f, WorldStaticMask, QueryTriggerInteraction.Ignore);
        }
        Intent Think(Pilot p, float dt)
        {
            Brain brain = p.brain;
            BotSkill skill = SkillFor(matchDifficulty);
            var input = new Intent { gun = p.gun, yaw = p.yaw, pitch = p.pitch };
            float now = Time.time;
            if (brain.target != null && (!brain.target.Alive || IsTeammate(p, brain.target)))
            {
                brain.target = null; brain.sees = false;
            }
            if (brain.nextThink <= now || brain.target != null && !brain.target.Alive)
            {
                brain.nextThink = now + Rand(.10f, .20f);
                Pilot best = null; float bestCost = 100;
                foreach (var other in roster)
                {
                    if (other == p || !other.Alive || other.shield > .02f || IsTeammate(p, other)) continue;
                    var gap = other.Pos - p.Pos;
                    float cost = gap.magnitude;
                    if (cost >= HumanSightRange) continue;
                    // 与人类同等可视角度：非当前已交战目标必须在正面视野锥内
                    if (other != brain.target && Vector3.Dot(p.Aim, gap * (1f / Mathf.Max(cost, .001f))) < HumanFovCos) continue;
                    if (other == brain.target) cost *= .7f;
                    if (cost < bestCost && Visible(p, other)) { best = other; bestCost = cost; }
                }
                if (best != null && brain.target != best)
                {
                    brain.react = now + Rand(skill.reactMin, skill.reactMax);
                    brain.rest = brain.burst = 0;
                }
                brain.sees = best != null;
                brain.target = best;
                if (best != null)
                {
                    brain.goal = best.Pos; brain.roam = now + 1.4f;
                    float distance = Vector3.Distance(best.Pos, p.Pos);
                    float scatter = (.33f + distance * .033f) * skill.scatter;
                    brain.error = Random.insideUnitSphere * scatter;
                }
                if (brain.dodge < now) { brain.sign = rng.Next(2) == 0 ? 1 : -1; brain.dodge = now + Rand(.65f, 1.6f); }
            }
            Vector3 stride;
            if (brain.target != null && brain.target.Alive)
            {
                var enemy = brain.target;
                float aimH = Mathf.Lerp(skill.aimHeight, skill.aimHeight * 0.68f, enemy.crouchBlend);
                Vector3 delta = enemy.Pos + Vector3.up * aimH + brain.error - p.Eye;
                float distance = delta.magnitude;
                var aim = Quaternion.LookRotation(delta).eulerAngles;
                input.yaw = Mathf.MoveTowardsAngle(p.yaw, aim.y, dt * skill.yawSpeed);
                input.pitch = Mathf.MoveTowardsAngle(p.pitch, Mathf.DeltaAngle(0, aim.x), dt * skill.pitchSpeed);
                if (now > brain.rest && now > brain.burst) { brain.burst = now + Rand(skill.burstMin, skill.burstMax); brain.rest = brain.burst + Rand(skill.restMin, skill.restMax); }
                input.attack = now > brain.react && now < brain.burst && Vector3.Angle(delta, p.Aim) < skill.fireAngle;
                // 机器人与人类 100% 遵守同一套武器规则：
                // - 局内切主枪开启时，机器人也会按交战距离合法切换 5 把主枪（遵循正常切枪冷却）
                // - 仅主武器模式禁用副手枪与近战；一条命一主枪模式则严格锁死本命主枪
                if (IsFfaFreeSwitch)
                {
                    int desiredPrimary = distance < 8f ? ((p.id & 1) == 0 ? 1 : 2) : distance > 22f ? ((p.id & 1) == 0 ? WeaponSniper : 3) : 0;
                    if (IsFfaPrimaryOnly) input.gun = desiredPrimary;
                    else if (p.gun == WeaponKnife && distance > 4.5f) input.gun = desiredPrimary;
                    else if (IsPrimary(p.gun) && p.clip[p.gun] == 0 && p.clip[WeaponPistol] > 0 && distance < 14f) input.gun = WeaponPistol;
                    else input.gun = desiredPrimary;
                }
                else if (IsFfaPrimaryOnly) input.gun = p.primaryGun;
                else if (p.gun == WeaponKnife && distance > 4.5f) input.gun = p.primaryGun;
                else if (p.gun == WeaponPistol && p.clip[p.primaryGun] > 0 && distance > 12f) input.gun = p.primaryGun;
                else if (IsPrimary(p.gun) && p.clip[p.gun] == 0 && p.clip[WeaponPistol] > 0 && distance < 14f) input.gun = WeaponPistol;
                else if (!IsPrimary(p.gun) && p.gun != WeaponPistol && p.gun != WeaponKnife) input.gun = p.primaryGun;
                if (p.gun == 3 || p.gun == WeaponSniper || p.gun == WeaponPistol) { input.focus = p.gun != WeaponPistol && p.cool <= .15f; input.attack &= !p.held && p.cool <= dt; }
                else if (p.gun == WeaponKnife) { input.attack = distance <= MeleeSlashRange && now > brain.react; input.focus = false; }
                else if (p.gun != 1 && distance >= skill.adsDist) { input.focus = true; }
                float desired = p.gun == 0 ? 10 : p.gun == WeaponSniper ? 22 : p.gun == 3 ? 16 : p.gun == 2 ? 7 : p.gun == WeaponPistol ? 8 : p.gun == WeaponKnife ? 1.8f : 5;
                Vector3 flank = Vector3.Cross(Vector3.up, delta.normalized) * brain.sign;
                float evade = now < brain.evadeUntil ? skill.evadeBoost : skill.strafeBase;
                bool retreat = false;
                Vector3 moveGoal = skill.tacticalRetreat
                    ? BotTactics.ResolveGoal(p.id, p.Pos, brain.goal, enemy.Pos, p.hp, brain.sees, p.sinceHurt, now, desired, out retreat)
                    : brain.goal;
                bool lowHpPeek = skill.tacticalRetreat && p.hp < BotTactics.LowHpEvadeThreshold && p.sinceHurt < BotTactics.LowHpEvadeWindow;
                if (lowHpPeek)
                {
                    evade = Mathf.Max(evade, skill.evadeBoost) * 1.22f;
                    retreat = true;
                }
                if (matchDifficulty >= 2 && !retreat && p.grounded && p.gun != WeaponKnife && distance > 11f && distance < 40f && now < brain.burst)
                    input.crouch = true;
                float flankWeight = retreat ? (lowHpPeek ? .48f : .12f) : now < brain.evadeUntil ? .78f : .28f;
                stride = retreat || distance > desired + 3 || p.reload > 0 ? nav.Steer(p.id, p.Pos, moveGoal) + flank * flankWeight :
                    (distance < desired * .54f ? -delta.normalized * .6f : Vector3.zero) + flank * evade;
                stride = BotTactics.ClampStride(p.Pos, stride, flank, ref brain.sign);
            }
            else
            {
                if (now >= brain.roam || (brain.goal - p.Pos).sqrMagnitude < 2.5f)
                {
                    var other = roster[rng.Next(roster.Count)];
                    brain.goal = other != p && other.Alive && !IsTeammate(p, other) && rng.Next(4) != 0 ? other.Pos : starts[rng.Next(starts.Length)];
                    brain.roam = now + Rand(2.5f, 5.5f);
                }
                stride = nav.Steer(p.id, p.Pos, brain.goal);
                if (stride.sqrMagnitude > .05f)
                    input.yaw = Mathf.MoveTowardsAngle(p.yaw, Mathf.Atan2(stride.x, stride.z) * Mathf.Rad2Deg, dt * 165);
                input.pitch = Mathf.MoveTowardsAngle(p.pitch, 0, dt * 80);
            }
            if (p.grounded && stride.sqrMagnitude > .15f && now >= brain.jumpAt &&
               Physics.Raycast(p.Pos + Vector3.up * .35f, stride, 1.1f, WorldStaticMask) && !Physics.Raycast(p.Pos + Vector3.up * 1.25f, stride, 1.1f, WorldStaticMask))
            {
                input.jump = true; brain.jumpAt = now + 1.3f;
            }
            var local = Quaternion.Euler(0, -input.yaw, 0) * stride;
            input.axis = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1);
            input.reload = !IsMelee(p.gun) && !IsGrenade(p.gun) && (p.clip[p.gun] == 0 || brain.target == null && p.clip[p.gun] < Mag[p.gun] / 2);
            return input;
        }

        void AlertBot(Pilot bot, Pilot attacker, bool head)
        {
            if (client || !bot.bot || attacker == null || !attacker.Alive || IsTeammate(bot, attacker)) return;
            var brain = bot.brain ?? (bot.brain = new Brain());
            BotSkill skill = SkillFor(matchDifficulty);
            float reaction = skill.alertReact * (head ? .8f : 1);
            brain.target = attacker; brain.sees = true; brain.goal = attacker.Pos;
            brain.error = Random.insideUnitSphere * (0.42f * skill.scatter);
            brain.react = Time.time + reaction; brain.nextThink = Time.time + .06f;
            brain.burst = brain.rest = 0; brain.sign = rng.Next(2) == 0 ? 1 : -1;
            brain.evadeUntil = Time.time + skill.evadeDur;
        }

        Intent PredictEffects(Pilot p, Intent i, float dt)
        {
            i.triggerId = !i.attack ? 0 : p.command.triggerId > 0 && p.command.gun == i.gun
                ? p.command.triggerId : ++nextTriggerId;
            p.command = i;
            predictedShot -= dt;
            if (p.reload > 0f) p.ResetRecoil();
            else CoolRecoilFeedback(p, dt);
            if (IsMelee(p.gun))
            {
                bool slash = i.attack && !p.held;
                bool thrust = i.focus && !p.heldAlt;
                p.held = i.attack; p.heldAlt = i.focus;
                if ((slash || thrust) && p.cool <= .05f && predictedShot <= 0 && p.gun == i.gun)
                {
                    predictedShot = thrust ? MeleeThrustDelay : MeleeSlashDelay;
                    Kick(p, thrust);
                }
                return i;
            }
            if (IsGrenade(p.gun))
            {
                bool nadeTrigger = i.attack && !p.held;
                bool nadeAltTrigger = i.focus && !p.heldAlt;
                p.held = i.attack; p.heldAlt = i.focus;
                if ((nadeTrigger || nadeAltTrigger) && p.cool <= .05f && predictedShot <= 0 && p.clip[WeaponGrenade] > 0 && p.gun == i.gun)
                {
                    bool lob = nadeAltTrigger && !nadeTrigger;
                    predictedShot = Delay[WeaponGrenade];
                    Vector3 eye = p.Eye;
                    Vector3 start = ComputeGrenadeStart(eye, p.Aim);
                    if (Physics.SphereCast(eye, 0.08f, p.Aim, out var wallBlock, GrenadeStartOffset, WorldStaticMask, QueryTriggerInteraction.Ignore))
                        start = eye + p.Aim * Mathf.Max(0.08f, wallBlock.distance - 0.06f);
                    Vector3 velocity = ComputeGrenadeVelocity(p.Aim, p.move, lob, i.grenadeCharge);
                    SpawnGrenade(p, start, velocity, GrenadeFuse, true);
                    gun.ThrowRelease();
                    sound.Cue("nade_throw");
                }
                return i;
            }
            bool trigger = i.attack && (!IsSemiAuto(p.gun) || !p.held);
            p.held = i.attack; p.heldAlt = i.focus;
            if (trigger && p.reload <= 0 && p.cool <= .05f && p.clip[p.gun] > 0 && predictedShot <= 0 && p.gun == i.gun)
            {
                predictedShot = Delay[p.gun];
                pendingFire.Enqueue((i.triggerId, p.gun));
                Kick(p, false);
                AddRecoilFeedback(p);
            }
            return i;
        }
        static void AddRecoilFeedback(Pilot p)
        {
            p.recoilHeat = Mathf.Min(1f, p.recoilHeat + FeelSpring.GetBallistics(p.gun).HeatPerShot);
            // Hold heat through the next shot at normal cadence for rapid-fire weapons.
            p.recoilHeatHold = Mathf.Min(.35f, Delay[p.gun] + .05f);
        }
        static void CoolRecoilFeedback(Pilot p, float dt)
        {
            if (p.recoilHeat <= 0f) return;
            float coolingTime = p.recoilHeatHold > 0f ? TickWeaponTimer(ref p.recoilHeatHold, dt) : dt;
            p.recoilHeat = Mathf.Max(0f, p.recoilHeat - FeelSpring.GetBallistics(p.gun).HeatDecayPerSec * coolingTime);
        }
        static bool IsLowAmmo(int weapon, int clip)
        {
            if (IsMelee(weapon) || IsGrenade(weapon) || clip <= 0) return false;
            int mag = Mag[weapon];
            int threshold = mag <= 5 ? 1 : Mathf.FloorToInt(mag * 0.25f);
            return clip <= threshold;
        }
        void Kick(Pilot p, bool heavyMelee = false)
        {
            if (IsMelee(p.gun))
            {
                feel.PunchWeapon(p.gun, 0f, p.crouchBlend);
                gun.MeleeSwing(heavyMelee);
                sound.Cue(heavyMelee ? "knife_heavy" : "knife_swing");
                return;
            }
            float factor = p.gun == 0 ? 1 : p.gun == 1 ? 2.15f : p.gun == 2 ? .85f : p.gun == WeaponSniper ? 2.4f : p.gun == WeaponPistol ? 1.15f : 1.55f;
            aimBloom = Mathf.Min(1, aimBloom + .42f * factor * (p.crouch ? .75f : 1f));
            feel.PunchWeapon(p.gun, ad, p.crouchBlend, p.recoilHeat);
            gun.Fire();
            sound.Shot(p.Eye, p.gun, true);
            if (p.gun == WeaponSniper) sound.Cue("bolt");
            int remAmmo = client ? p.clip[p.gun] - 1 : p.clip[p.gun];
            if (IsLowAmmo(p.gun, remAmmo)) sound.Cue("low_ammo");
        }
        // Carry only the portion of this frame past an active deadline.
        // Idle time must not accumulate into a burst when fire is pressed again.
        static float TickWeaponTimer(ref float timer, float dt)
        {
            if (timer <= 0) return 0;
            timer -= dt;
            if (timer > .00001f) return 0;
            float excess = Mathf.Max(0, -timer);
            timer = 0;
            return excess;
        }
        void Simulate(Pilot p, Intent input, float dt)
        {
            p.shield = Mathf.Max(0, p.shield - dt);
            for (int n = 0; n < Weapons; n++)
                if (p.weaponCool[n] > 0) p.weaponCool[n] = Mathf.Max(0, p.weaponCool[n] - dt);
            CoolRecoilFeedback(p, dt);
            if (p.ballisticHeat > 0f)
            {
                float decay = FeelSpring.GetBallistics(p.gun).HeatDecayPerSec;
                p.ballisticHeat = Mathf.Max(0f, p.ballisticHeat - decay * dt);
                if (p.ballisticHeat <= 0.03f) p.burstShots = 0;
            }

            // 服务端/主机强校验：根据当前模式（全装备/仅主武器、死后可换/局内切主枪）校验武器合法性
            int reqGun = Mathf.Clamp(input.gun, 0, Weapons - 1);
            if (IsFfaPrimaryOnly && !IsPrimary(reqGun)) reqGun = p.primaryGun;
            if (IsPrimary(reqGun))
            {
                if (IsFfaFreeSwitch) p.primaryGun = reqGun;
                else if (reqGun != p.primaryGun) reqGun = p.primaryGun;
            }
            if (IsGrenade(reqGun) && p.clip[WeaponGrenade] <= 0) reqGun = p.gun == WeaponGrenade ? p.primaryGun : p.gun;
            bool melee = IsMelee(reqGun), utility = IsGrenade(reqGun);
            bool trigger = input.attack && (!IsSemiAuto(reqGun) && !utility || !p.held || p.tap);
            bool altTrigger = (melee || utility) && input.focus && (!p.heldAlt || p.tap);
            p.held = input.attack;
            p.heldAlt = input.focus;
            float carry = TickWeaponTimer(ref p.cool, dt);
            p.sinceHurt += dt;
            if (p.sinceHurt >= 5 && p.hp < 100)
            {
                int ticks = Mathf.FloorToInt((p.sinceHurt - 5) * 18) - Mathf.FloorToInt(Mathf.Max(0, p.sinceHurt - 5 - dt) * 18);
                p.hp = Mathf.Min(100, p.hp + ticks);
            }
            if (reqGun != p.gun)
            {
                p.gun = reqGun;
                if (p == me) CancelInspect();
                // 切回大狙等慢射速武器时严格继承该武器剩余冷却，杜绝 Q 切枪卡连发漏洞；切蝴蝶刀则仅需流畅拔刀时间
                p.cool = Mathf.Max(.28f, p.weaponCool[p.gun]);
                p.reload = 0;
                if (p == me) sound.Cue(IsMelee(p.gun) ? "knife_draw" : IsGrenade(p.gun) ? "pin" : "switch");
            }
            int w = p.gun;
            if (IsMelee(w))
            {
                p.reload = 0;
                if ((!trigger && !altTrigger) || p.cool > 0) return;
                bool heavy = altTrigger && !trigger;
                float swingDelay = heavy ? MeleeThrustDelay : MeleeSlashDelay;
                p.shield = 0;
                p.cool = swingDelay - carry;
                p.weaponCool[w] = p.cool;
                MeleeAttack(p, heavy);
                return;
            }
            if (IsGrenade(w))
            {
                p.reload = 0;
                if ((!trigger && !altTrigger) || p.cool > 0 || p.clip[w] <= 0) return;
                bool lob = altTrigger && !trigger;
                p.shield = 0;
                p.clip[w]--;
                p.cool = Delay[w] - carry;
                p.weaponCool[w] = p.cool;
                float charge = p == me ? lastThrowCharge : (p.bot ? 0.5f : (p.tap && p.press.gun == w ? p.press.grenadeCharge : input.grenadeCharge));
                ThrowGrenade(p, lob, charge);
                if (p == me)
                {
                    CancelInspect();
                    feel.PunchWeapon(WeaponGrenade, 0f);
                    gun.ThrowRelease();
                    sound.Cue("nade_throw");
                    if (p.clip[w] <= 0) SelectWeapon(p.primaryGun);
                }
                else if (p.clip[w] <= 0)
                {
                    p.gun = p.primaryGun;
                }
                return;
            }
            if (p.reload > 0)
            {
                carry = TickWeaponTimer(ref p.reload, dt);
                if (p.reload > 0) return;
                int load = Mathf.Min(Mag[w] - p.clip[w], p.stock[w]);
                p.clip[w] += load; p.stock[w] -= load;
                if (p == me) sound.Cue("reload_done");
                // A held trigger may fire on this very frame.
            }
            if (p.stock[w] == 0 && p.clip[w] == 0 && p.cool <= 0)
            {
                // The relay supplies a reserve magazine after an empty-weapon delay.
                p.stock[w] = Mag[w]; p.cool = 1.3f - carry; p.weaponCool[w] = p.cool;
            }
            if ((input.reload || p.clip[w] == 0 && p.cool <= 0) && p.stock[w] > 0 && p.clip[w] < Mag[w])
            {
                p.reload = ReloadTime[w] - (input.reload ? 0 : carry);
                p.ResetRecoil();
                if (p == me) sound.Cue("reload");
                return;
            }
            if (!trigger || p.cool > 0 || p.clip[w] <= 0) return;
            p.shield = 0; p.clip[w]--; p.cool = Delay[w] - carry; p.weaponCool[w] = p.cool;
            // A short tap may already have been released when the host steps.
            var source = p.tap && p.press.gun == w ? p.press : input;
            Shoot(p, source.gun == w ? source.triggerId : 0);
            if (w == WeaponSniper)
            {
                p.focus = false;
                if (p == me) { focusPhase = 0f; ad = 0f; }
            }
        }

        // 零 GC 纯解析几何：球体与胶囊体求交，对齐 OperatorRig 真实骨骼比例。
        static float Sphere(Vector3 from, Vector3 dir, Vector3 center, float radius)
        {
            var v = center - from; float b = Vector3.Dot(v, dir);
            float d = b * b - (v.sqrMagnitude - radius * radius);
            if (d < 0 || b < 0) return float.PositiveInfinity;
            return Mathf.Max(0, b - Mathf.Sqrt(d));
        }

        static float Capsule(Vector3 ro, Vector3 rd, Vector3 pa, Vector3 pb, float r)
        {
            Vector3 ba = pb - pa;
            Vector3 oa = ro - pa;
            float baba = Vector3.Dot(ba, ba);
            float bard = Vector3.Dot(ba, rd);
            float baoa = Vector3.Dot(ba, oa);
            float rdoa = Vector3.Dot(rd, oa);
            float oaoa = Vector3.Dot(oa, oa);

            float a = baba - bard * bard;
            float b = baba * rdoa - baoa * bard;
            float c = baba * oaoa - baoa * baoa - r * r * baba;
            float h = b * b - a * c;
            float best = float.PositiveInfinity;

            if (h >= 0f && a > 1e-6f)
            {
                float t = (-b - Mathf.Sqrt(h)) / a;
                if (t >= 0f)
                {
                    float y = baoa + t * bard;
                    if (y >= 0f && y <= baba) best = t;
                }
            }
            float sA = Sphere(ro, rd, pa, r);
            float sB = Sphere(ro, rd, pb, r);
            if (sA < best) best = sA;
            if (sB < best) best = sB;
            return best;
        }

        /// <summary>
        /// 在目标局部空间执行 5 部位解析命中检测（头 / 胸 / 腹 / 大腿 / 四肢）。
        /// 防手臂遮挡规则：单条射线命中多个部位时，按优先级（头 > 胸 > 腹 > 大腿 > 四肢）结算最高伤害部位。
        /// </summary>
        internal static bool TestHitZones(Vector3 origin, Vector3 ray, Vector3 targetPos, float targetYaw,
            float maxDist, out float hitDist, out HitZone zone, float crouchBlend = 0f)
        {
            hitDist = maxDist;
            zone = HitZone.None;
            float cb = Mathf.Clamp01(crouchBlend);

            // 粗略包围球剔除，避免对无关目标做多胶囊计算
            if (Sphere(origin, ray, targetPos + Vector3.up * Mathf.Lerp(0.92f, 0.64f, cb), 1.05f) >= maxDist) return false;

            float rad = targetYaw * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            Vector3 rel = origin - targetPos;
            Vector3 lo = new Vector3(rel.x * cos - rel.z * sin, rel.y, rel.x * sin + rel.z * cos);
            Vector3 ld = new Vector3(ray.x * cos - ray.z * sin, ray.y, ray.x * sin + ray.z * cos);

            // 1. 头部（最高优先级）：对齐头盔与颈部（下蹲时随骨盆平滑下降至 ~1.15m）
            float dHead = Sphere(lo, ld, new Vector3(0f, Mathf.Lerp(1.63f, 1.15f, cb), Mathf.Lerp(0.01f, 0.08f, cb)), 0.165f);
            if (dHead < maxDist) { hitDist = dHead; zone = HitZone.Head; return true; }

            // 2. 胸部（站立 y = 1.30~1.44m，下蹲 y = 0.88~1.00m）
            float dChest = Capsule(lo, ld, new Vector3(0f, Mathf.Lerp(1.30f, 0.88f, cb), Mathf.Lerp(0.01f, 0.05f, cb)), new Vector3(0f, Mathf.Lerp(1.44f, 1.00f, cb), Mathf.Lerp(0.01f, 0.06f, cb)), 0.185f);
            if (dChest < maxDist) { hitDist = dChest; zone = HitZone.Chest; return true; }

            // 3. 腹部（站立 y = 0.96~1.11m，下蹲 y = 0.62~0.76m）
            float dAbd = Capsule(lo, ld, new Vector3(0f, Mathf.Lerp(0.96f, 0.62f, cb), 0f), new Vector3(0f, Mathf.Lerp(1.11f, 0.76f, cb), 0f), 0.165f);
            if (dAbd < maxDist) { hitDist = dAbd; zone = HitZone.Abdomen; return true; }

            // 4. 大腿（左右独立胶囊，下蹲屈膝高度同步收拢）
            float thTop = Mathf.Lerp(0.92f, 0.58f, cb), thBot = Mathf.Lerp(0.49f, 0.34f, cb);
            float dThighL = Capsule(lo, ld, new Vector3(-0.101f, thTop, 0f), new Vector3(-0.105f, thBot, Mathf.Lerp(0.02f, 0.16f, cb)), 0.105f);
            float dThighR = Capsule(lo, ld, new Vector3( 0.101f, thTop, 0f), new Vector3( 0.105f, thBot, Mathf.Lerp(0.02f, 0.16f, cb)), 0.105f);
            float dThigh = Mathf.Min(dThighL, dThighR);
            if (dThigh < maxDist) { hitDist = dThigh; zone = HitZone.Thigh; return true; }

            // 5. 四肢（左右手臂 + 左右小腿独立胶囊）
            float armTop = Mathf.Lerp(1.38f, 0.96f, cb), armBot = Mathf.Lerp(1.18f, 0.78f, cb);
            float calfTop = Mathf.Lerp(0.48f, 0.34f, cb);
            float dArmL = Capsule(lo, ld, new Vector3(-0.216f, armTop, 0f), new Vector3(-0.14f, armBot, 0.28f), 0.075f);
            float dArmR = Capsule(lo, ld, new Vector3( 0.216f, armTop, 0f), new Vector3( 0.14f, armBot, 0.24f), 0.075f);
            float dCalfL = Capsule(lo, ld, new Vector3(-0.105f, calfTop, 0.01f), new Vector3(-0.105f, 0.05f, -0.01f), 0.082f);
            float dCalfR = Capsule(lo, ld, new Vector3( 0.105f, calfTop, 0.01f), new Vector3( 0.105f, 0.05f, -0.01f), 0.082f);
            float dLimb = Mathf.Min(Mathf.Min(dArmL, dArmR), Mathf.Min(dCalfL, dCalfR));
            if (dLimb < maxDist) { hitDist = dLimb; zone = HitZone.Limbs; return true; }

            return false;
        }

        bool HitPilotShield(Vector3 origin, Vector3 ray, float maxDist, Pilot shooter)
        {
            for (int k = 0; k < roster.Count; k++)
            {
                var other = roster[k];
                if (other == shooter || !other.Alive || other.shield <= 0 || IsTeammate(shooter, other)) continue;
                if (TestHitZones(origin, ray, other.Pos, other.yaw, maxDist, out _, out _, other.crouchBlend)) return true;
            }
            return false;
        }

        static void RecordPoseHistory(Pilot p, float now)
        {
            if (p == null || !p.Alive) return;
            if (p.historyCount > 0 && now - p.lastHistoryTime < 0.015f) return;
            p.history[p.historyHead] = new PoseSample { time = now, pos = p.Pos, yaw = p.yaw, crouchBlend = p.crouchBlend };
            p.historyHead = (p.historyHead + 1) % HistoryCapacity;
            if (p.historyCount < HistoryCapacity) p.historyCount++;
            p.lastHistoryTime = now;
        }

        static bool SamplePoseAt(Pilot p, float targetTime, float now, out Vector3 pos, out float yaw, out float crouchBlend)
        {
            pos = p.Pos; yaw = p.yaw; crouchBlend = p.crouchBlend;
            if (p == null || p.historyCount <= 0) return false;
            float clamped = Mathf.Clamp(targetTime, now - MaxLagComp, now);
            int newest = (p.historyHead - 1 + HistoryCapacity) % HistoryCapacity;
            int oldest = (p.historyHead - p.historyCount + HistoryCapacity) % HistoryCapacity;
            if (clamped >= p.history[newest].time)
            {
                var s = p.history[newest];
                pos = s.pos; yaw = s.yaw; crouchBlend = s.crouchBlend; return true;
            }
            if (clamped <= p.history[oldest].time)
            {
                var s = p.history[oldest];
                pos = s.pos; yaw = s.yaw; crouchBlend = s.crouchBlend; return true;
            }
            for (int n = 0; n < p.historyCount - 1; n++)
            {
                int i0 = (oldest + n) % HistoryCapacity;
                int i1 = (oldest + n + 1) % HistoryCapacity;
                var a = p.history[i0]; var b = p.history[i1];
                if (clamped >= a.time && clamped <= b.time)
                {
                    float span = b.time - a.time;
                    float t = span > 1e-5f ? (clamped - a.time) / span : 0f;
                    pos = Vector3.Lerp(a.pos, b.pos, t);
                    yaw = Mathf.LerpAngle(a.yaw, b.yaw, t);
                    crouchBlend = Mathf.Lerp(a.crouchBlend, b.crouchBlend, t);
                    return true;
                }
            }
            return false;
        }

        Transform AcquireGrenadeVisual(Vector3 start, out TrailRenderer trail)
        {
            trail = null;
            if (testing) return null;
            Transform vis;
            if (grenadePool.Count > 0)
            {
                vis = grenadePool.Pop();
                vis.position = start;
                vis.rotation = Quaternion.Euler(0f, 0f, 0f);
                vis.gameObject.SetActive(true);
                trail = vis.gameObject.GetComponent<TrailRenderer>();
                if (trail != null) { trail.Clear(); trail.emitting = true; }
                return vis;
            }
            var obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            obj.name = "HE-1 Grenade";
            var col = obj.GetComponent<Collider>();
            if (col) Destroy(col);
            obj.transform.position = start;
            obj.transform.localScale = new Vector3(0.115f, 0.155f, 0.115f);
            var r = obj.GetComponent<Renderer>();
            if (r)
            {
                if (grenadeMat == null)
                {
                    grenadeMat = new Material(r.sharedMaterial) { name = "HE-1 Shared" };
                    grenadeMat.color = new Color32(235, 110, 42, 255);
                }
                r.sharedMaterial = grenadeMat;
            }
            trail = obj.AddComponent<TrailRenderer>();
            trail.time = 0.36f;
            trail.startWidth = 0.07f;
            trail.endWidth = 0.01f;
            if (grenadeMat != null) trail.sharedMaterial = grenadeMat;
            trail.startColor = new Color32(255, 168, 72, 210);
            trail.endColor = new Color32(140, 140, 148, 0);
            trail.emitting = true;
            return obj.transform;
        }

        void ReleaseGrenadeVisual(Transform vis, TrailRenderer trail)
        {
            if (vis == null) return;
            if (trail != null) { trail.emitting = false; trail.Clear(); }
            vis.gameObject.SetActive(false);
            grenadePool.Push(vis);
        }

        void ClearGrenades(bool destroyPool = false)
        {
            for (int i = 0; i < grenades.Count; i++)
            {
                if (destroyPool)
                {
                    if (grenades[i].visual != null) Destroy(grenades[i].visual.gameObject);
                }
                else ReleaseGrenadeVisual(grenades[i].visual, grenades[i].trail);
            }
            grenades.Clear();
            if (destroyPool)
            {
                while (grenadePool.Count > 0)
                {
                    var pooled = grenadePool.Pop();
                    if (pooled != null) Destroy(pooled.gameObject);
                }
            }
        }

        void SpawnGrenade(Pilot owner, Vector3 start, Vector3 velocity, float fuse, bool predicted = false)
        {
            var vis = AcquireGrenadeVisual(start, out var trail);
            grenades.Add(new Grenade { owner = owner, pos = start, vel = velocity, fuse = fuse, visual = vis, trail = trail, predicted = predicted, spawnedAt = Time.unscaledTime });
        }

        void ReconcileOrSpawnGrenade(Vector3 start, Vector3 velocity, float fuse)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < grenades.Count; i++)
            {
                var g = grenades[i];
                if (!g.predicted || now - g.spawnedAt > GrenadePredictTimeout) continue;
                if ((g.pos - start).sqrMagnitude <= 36f)
                {
                    g.owner = null;
                    g.pos = start;
                    g.vel = velocity;
                    g.fuse = fuse;
                    g.predicted = false;
                    if (g.visual != null) g.visual.position = start;
                    grenades[i] = g;
                    return;
                }
            }
            SpawnGrenade(null, start, velocity, fuse);
        }

        internal static Vector3 ComputeGrenadeStart(Vector3 eye, Vector3 aim) => eye + aim * GrenadeStartOffset;

        internal static Vector3 ComputeGrenadeVelocity(Vector3 aim, Vector3 move, bool lob, float charge)
        {
            float c = Mathf.Clamp01(charge);
            float speedScale = Mathf.Lerp(GrenadeMinSpeedScale, GrenadeMaxSpeedScale, c);
            float liftScale = Mathf.Lerp(GrenadeMinLiftScale, GrenadeMaxLiftScale, c);
            return aim * ((lob ? GrenadeLobSpeed : GrenadeThrowSpeed) * speedScale)
                + Vector3.up * ((lob ? GrenadeLobLift : GrenadeThrowLift) * liftScale)
                + move * GrenadeMoveInherit;
        }

        void ThrowGrenade(Pilot p, bool lob, float charge = 0.5f)
        {
            charge = Mathf.Clamp01(charge);
            if (p == me) lastThrowCharge = 0f;
            Vector3 eye = p.Eye;
            Vector3 start = ComputeGrenadeStart(eye, p.Aim);
            if (Physics.SphereCast(eye, 0.08f, p.Aim, out var wallBlock, GrenadeStartOffset, WorldStaticMask, QueryTriggerInteraction.Ignore))
                start = eye + p.Aim * Mathf.Max(0.08f, wallBlock.distance - 0.06f);
            Vector3 velocity = ComputeGrenadeVelocity(p.Aim, p.move, lob, charge);
            SpawnGrenade(p, start, velocity, GrenadeFuse);
            if (hosting) EmitGrenadeThrow(start, velocity, GrenadeFuse);
        }

        internal static int GrenadeBlastDamage(float dist)
        {
            if (dist >= GrenadeRadius) return 0;
            if (dist <= 1.5f) return GrenadeMaxDamage;
            float t = (dist - 1.5f) / (GrenadeRadius - 1.5f);
            return Mathf.RoundToInt(Mathf.Lerp(GrenadeMaxDamage, GrenadeMinDamage, t));
        }

        void TickGrenades(float dt)
        {
            if (grenades.Count == 0) return;
            float now = Time.unscaledTime;
            for (int i = grenades.Count - 1; i >= 0; i--)
            {
                var g = grenades[i];
                if (g.predicted && now - g.spawnedAt > GrenadePredictTimeout)
                {
                    ReleaseGrenadeVisual(g.visual, g.trail);
                    grenades.RemoveAt(i);
                    continue;
                }
                g.fuse -= dt;
                g.vel.y -= GrenadeGravity * dt;
                Vector3 step = g.vel * dt;
                float len = step.magnitude;
                if (len > .001f && Physics.Raycast(g.pos, step / len, out var hit, len + .08f, WorldStaticMask, QueryTriggerInteraction.Ignore))
                {
                    g.pos = hit.point + hit.normal * .09f;
                    g.vel = Vector3.Reflect(g.vel, hit.normal) * (hit.normal.y > .6f ? .42f : .52f);
                    if (g.vel.sqrMagnitude > 1.5f) sound.Bounce(g.pos);
                    if (hit.normal.y > .6f && g.vel.sqrMagnitude < .6f) g.vel *= .4f;
                }
                else
                {
                    g.pos += step;
                }
                if (g.visual != null)
                {
                    g.visual.position = g.pos;
                    float spin = g.fuse * 540f;
                    g.visual.rotation = Quaternion.Euler(spin, spin * 0.7f, 0f);
                }
                if (g.fuse <= 0f)
                {
                    ReleaseGrenadeVisual(g.visual, g.trail);
                    grenades.RemoveAt(i);
                    if (!client) DetonateGrenade(g.owner, g.pos);
                }
                else
                {
                    grenades[i] = g;
                }
            }
        }

        void DetonateGrenade(Pilot owner, Vector3 pos)
        {
            EmitExplosion(pos);
            if (phase != Phase.Match) return;
            Vector3 blastOrigin = pos + Vector3.up * 0.18f;
            for (int k = 0; k < roster.Count && phase == Phase.Match; k++)
            {
                var target = roster[k];
                if (!target.Alive || target.shield > 0) continue;
                if (owner != null && IsTeammate(owner, target)) continue; // 零友伤
                Vector3 targetCenter = target.Pos + Vector3.up * Mathf.Lerp(0.95f, 0.65f, target.crouchBlend);
                float dist = Vector3.Distance(blastOrigin, targetCenter);
                if (dist >= GrenadeRadius) continue;
                if (Physics.Linecast(blastOrigin, targetCenter, WorldStaticMask, QueryTriggerInteraction.Ignore)) continue;
                int dmg = GrenadeBlastDamage(dist);
                if (target == owner) dmg = Mathf.RoundToInt(dmg * 0.5f);
                if (dmg > 0) Damage(owner ?? target, target, dmg, HitZone.Chest, WeaponGrenade);
            }
        }

        void MeleeAttack(Pilot p, bool heavy)
        {
            Vector3 origin = p.Eye;
            Vector3 ray = p.Aim;
            float range = heavy ? MeleeThrustRange : MeleeSlashRange;
            float bestDist = range;
            if (Physics.Raycast(origin, ray, out var wallHit, range, WorldStaticMask, QueryTriggerInteraction.Ignore))
                bestDist = wallHit.distance;

            Pilot target = null;
            HitZone bestZone = HitZone.Chest;
            bool shieldHit = false;
            for (int k = 0; k < roster.Count; k++)
            {
                var other = roster[k];
                if (other == p || !other.Alive || IsTeammate(p, other)) continue;
                Vector3 targetPoint = other.Pos + Vector3.up * 1.15f;
                Vector3 toOther = targetPoint - origin;
                float dist = toOther.magnitude;
                if (dist > bestDist || dist < .001f) continue;
                float align = Vector3.Dot(ray, toOther / dist);
                if (align < (heavy ? 0.80f : 0.72f)) continue;
                if (Physics.Linecast(origin, targetPoint, WorldStaticMask, QueryTriggerInteraction.Ignore)) continue;
                if (other.shield > 0) { if (p == me && !client) shieldHit = true; continue; }
                bestDist = dist;
                target = other;
            }
            if (p == me && !client) { CancelInspect(); Kick(p, heavy); }
            else if (p != me) { p.rig?.Fire(); sound.Cue(heavy ? "knife_heavy" : "knife_swing"); }
            if (shieldHit && target == null) { combatFeedback.RecordHit(HitKind.Shielded, 0); return; }
            if (target == null) return;

            int dmg = heavy ? MeleeThrustDamage : MeleeSlashDamage;
            bestZone = HitZone.Chest;
            if (heavy)
            {
                // 背刺判定：攻击者位于目标身后（目标朝向与攻击方向同向点积 > 0.25）
                Vector3 targetFwd = Quaternion.Euler(0, target.yaw, 0) * Vector3.forward;
                Vector3 attackFlat = target.Pos - p.Pos; attackFlat.y = 0f;
                if (attackFlat.sqrMagnitude > 0.001f && Vector3.Dot(targetFwd, attackFlat.normalized) > 0.25f)
                {
                    dmg = MeleeBackstabDamage;
                    bestZone = HitZone.Backstab;
                }
            }
            Damage(p, target, dmg, bestZone, WeaponKnife);
        }

        readonly int[] hits = new int[Capacity];
        readonly int[] headHits = new int[Capacity];
        readonly HitZone[] hitZones = new HitZone[Capacity];
        void Shoot(Pilot p, int triggerId = 0)
        {
            p.shotsFired++;
            var origin = p.Eye; int w = p.gun;
            // Resolve the first ray from the press without changing the pilot's
            // latest pose. Damage can publish the final snapshot inside Shoot.
            var aim = p.tap && p.press.gun == w ? p.press :
                new Intent { yaw = p.yaw, pitch = p.pitch, focus = p.focus };
            var ballistics = FeelSpring.GetBallistics(w);
            FeelSpring.ComputeShotPattern(w, p.burstShots, p.ballisticHeat, aim.focus, p.crouch, p.grounded, p.pace,
                out float spread, out float recoilPitch, out float recoilYaw);
            int count = w == 1 ? 9 : 1;
            bool shieldHit = false;
            System.Array.Clear(hits, 0, Capacity);
            System.Array.Clear(headHits, 0, Capacity);
            System.Array.Clear(hitZones, 0, Capacity);
            for (int i = 0; i < count; i++)
            {
                Vector2 ang;
                if (w == 1)
                {
                    if (i == 0)
                    {
                        ang = Vector2.zero;
                    }
                    else
                    {
                        // SG-7 其余 8 颗弹丸按 8 等分扇区 + 轻微抖动均匀分布，避免聚团偏空。
                        var jitter = Random.insideUnitCircle;
                        if (jitter.x * jitter.x + jitter.y * jitter.y < 1e-8f)
                        {
                            ang = Vector2.zero;
                        }
                        else
                        {
                            float sectorAngle = ((i - 1) * 0.78539816f) + jitter.x * 0.22f;
                            float radius = spread * Mathf.Clamp(0.50f + (i % 2) * 0.26f + jitter.y * 0.22f, 0.28f, 1.0f);
                            ang = new Vector2(Mathf.Cos(sectorAngle) * radius, Mathf.Sin(sectorAngle) * radius);
                        }
                    }
                }
                else
                {
                    ang = Random.insideUnitCircle * spread;
                }
                var ray = Quaternion.Euler(aim.pitch + recoilPitch + ang.y, aim.yaw + recoilYaw + ang.x, 0) * Vector3.forward;
                float wallDist = 95; Vector3 normal = Vector3.zero;
                if (Physics.Raycast(origin, ray, out var hit, 95, WorldStaticMask, QueryTriggerInteraction.Ignore))
                {
                    wallDist = hit.distance; normal = hit.normal;
                }
                float distance = wallDist;
                bool useRewind = !client && p.peer >= 0 && !p.bot && p.rttEstimate > 0.005f;
                float rewindTime = useRewind ? Time.time - Mathf.Clamp(p.rttEstimate * 0.5f, 0f, MaxLagComp) : Time.time;
                if (w == WeaponSniper)
                {
                    // SR-9 穿甲穿透：单发子弹沿射线贯穿墙体前所有直线上敌方目标
                    bool anyHit = false;
                    for (int k = 0; k < roster.Count; k++)
                    {
                        var other = roster[k];
                        if (other == p || !other.Alive || other.shield > 0 || IsTeammate(p, other)) continue;
                        Vector3 tPos = other.Pos; float tYaw = other.yaw; float tCrouch = other.crouchBlend;
                        if (useRewind) SamplePoseAt(other, rewindTime, Time.time, out tPos, out tYaw, out tCrouch);
                        if (!TestHitZones(origin, ray, tPos, tYaw, wallDist, out _, out HitZone z, tCrouch)) continue;
                        anyHit = true;
                        hits[k] += ZoneDamage(w, z);
                        if ((byte)z > (byte)hitZones[k]) hitZones[k] = z;
                    }
                    if (p == me && !client && !shieldHit && HitPilotShield(origin, ray, wallDist, p)) shieldHit = true;
                    EmitShot(p, origin + wallDist * ray, anyHit ? -ray : normal, anyHit, i == 0, triggerId);
                }
                else
                {
                    int index = -1; HitZone bestZone = HitZone.None;
                    for (int k = 0; k < roster.Count; k++)
                    {
                        var other = roster[k];
                        if (other == p || !other.Alive || other.shield > 0 || IsTeammate(p, other)) continue;
                        Vector3 tPos = other.Pos; float tYaw = other.yaw; float tCrouch = other.crouchBlend;
                        if (useRewind) SamplePoseAt(other, rewindTime, Time.time, out tPos, out tYaw, out tCrouch);
                        if (!TestHitZones(origin, ray, tPos, tYaw, distance, out float d, out HitZone z, tCrouch)) continue;
                        distance = d; index = k; bestZone = z; normal = -ray;
                    }
                    if (p == me && !client && !shieldHit && HitPilotShield(origin, ray, distance, p)) shieldHit = true;
                    if (index >= 0)
                    {
                        int raw = ZoneDamage(w, bestZone);
                        if (w == 2 && distance > VxFalloffStart)
                            raw = Mathf.RoundToInt(raw * Mathf.Lerp(1f, .62f, (distance - VxFalloffStart) / VxFalloffSpan));
                        else if (w == 1 && distance > SgFalloffStart)
                            raw = Mathf.RoundToInt(raw * Mathf.Lerp(1f, .45f, (distance - SgFalloffStart) / SgFalloffSpan));
                        else if (w == WeaponPistol && distance > PistolFalloffStart)
                            raw = Mathf.RoundToInt(raw * Mathf.Lerp(1f, .52f, (distance - PistolFalloffStart) / PistolFalloffSpan));
                        hits[index] += raw;
                        if (bestZone == HitZone.Head) headHits[index] += raw;
                        if ((byte)bestZone > (byte)hitZones[index]) hitZones[index] = bestZone;
                    }
                    if (w == 0 || i < 4 || index >= 0) EmitShot(p, origin + distance * ray, normal, index >= 0, i == 0, triggerId);
                }
            }
            if (shieldHit) combatFeedback.RecordHit(HitKind.Shielded, 0);
            bool anyEnemyHit = false;
            int killsBefore = p.kills;
            for (int k = 0; k < roster.Count && phase == Phase.Match; k++)
                if (hits[k] > 0)
                {
                    // Damage can end the round and send the podium immediately.
                    if (!anyEnemyHit) { p.shotsHit++; anyEnemyHit = true; }
                    HitZone finalZone = (w == 1 && hitZones[k] == HitZone.Head && headHits[k] * 2 < hits[k]) ? HitZone.Chest : hitZones[k];
                    Damage(p, roster[k], hits[k], finalZone, w);
                }
            p.ballisticHeat = Mathf.Min(1f, p.ballisticHeat + ballistics.HeatPerShot);
            p.burstShots++;
            AddRecoilFeedback(p);
            int shotKills = p.kills - killsBefore;
            if (w == WeaponSniper && p == me && shotKills >= 2)
            {
                pierceCount = shotKills;
                pierceUntil = Time.time + 2.4f;
                sound.Cue("pierce_multi");
            }
            if (w == WeaponSniper && shotKills >= 2)
            {
                for (int i = 0; i < feed.Count && i < shotKills; i++)
                {
                    var e = feed[i];
                    if (e.weapon == WeaponSniper && e.a == p.name && !e.pierce)
                    {
                        e.pierce = true;
                        e.tag = e.zone == HitZone.Head ? "[SR-9 穿甲] [爆头]" : "[SR-9 穿甲]";
                        feed[i] = e;
                    }
                }
            }
        }

        internal static bool IsShutdownStreak(int victimStreak) => victimStreak >= ShutdownMinStreak;

        void RecordAssistDamage(Pilot victim, Pilot attacker, int amount, float now)
        {
            if (victim == null || attacker == null || victim == attacker || amount <= 0 || IsTeammate(attacker, victim)) return;
            var ledger = victim.assistLedger;
            int freeSlot = -1, oldestSlot = 0;
            float oldestTime = float.MaxValue;
            for (int i = 0; i < ledger.Length; i++)
            {
                if (ledger[i].attackerId == attacker.id)
                {
                    if (now - ledger[i].lastHitTime <= AssistWindow)
                        ledger[i].damage += amount;
                    else
                        ledger[i].damage = amount;
                    ledger[i].lastHitTime = now;
                    return;
                }
                if (ledger[i].attackerId == 0 || now - ledger[i].lastHitTime > AssistWindow)
                {
                    if (freeSlot < 0) freeSlot = i;
                }
                if (ledger[i].lastHitTime < oldestTime)
                {
                    oldestTime = ledger[i].lastHitTime;
                    oldestSlot = i;
                }
            }
            int slot = freeSlot >= 0 ? freeSlot : oldestSlot;
            ledger[slot] = new AssistEntry { attackerId = attacker.id, damage = amount, lastHitTime = now };
        }

        static bool QualifiesForAssist(Pilot victim, int attackerId, float now)
        {
            if (victim == null || attackerId <= 0) return false;
            var ledger = victim.assistLedger;
            for (int i = 0; i < ledger.Length; i++)
            {
                var entry = ledger[i];
                if (entry.attackerId == attackerId)
                    return now - entry.lastHitTime <= AssistWindow && entry.damage >= AssistMinDamage;
            }
            return false;
        }

        void ProcessAssistsOnKill(Pilot killer, Pilot victim, float now)
        {
            if (killer == null || victim == null) return;
            var ledger = victim.assistLedger;
            for (int i = 0; i < ledger.Length; i++)
            {
                var entry = ledger[i];
                if (entry.attackerId <= 0 || entry.attackerId == killer.id) continue;
                if (now - entry.lastHitTime > AssistWindow || entry.damage < AssistMinDamage) continue;
                Pilot assister = ById(entry.attackerId);
                if (assister == null || assister == victim || !IsTeammate(killer, assister)) continue;
                assister.assists++;
                if (assister == me)
                {
                    assistVictim = victim.name;
                    assistUntil = now + 1.55f;
                }
            }
        }

        void Damage(Pilot a, Pilot b, int amount, HitZone zone, int weapon)
        {
            if (IsTeammate(a, b)) return;
            float now = Time.time;
            bool head = zone == HitZone.Head || zone == HitZone.Backstab;
            b.hp = Mathf.Max(0, b.hp - amount); b.sinceHurt = 0;
            if (a != b) a.damageDealt += amount;
            RecordAssistDamage(b, a, amount, now);
            if (b.Alive) AlertBot(b, a, head);
            bool selfKill = a == b;
            if (!b.Alive)
            {
                b.deaths++;
                if (!selfKill)
                {
                    lastKillShutdown = IsShutdownStreak(b.streak);
                    a.kills++; a.streak++;
                    if (a.streak > a.bestStreak) a.bestStreak = a.streak;
                    if (head) a.headKills++;
                    if (matchMode == 1 && (uint)a.faction < 2) teamScore[a.faction]++;
                    ProcessAssistsOnKill(a, b, now);
                    if (!IsMelee(a.gun) && !IsGrenade(a.gun))
                        a.stock[a.gun] = Mathf.Min(Mag[a.gun] * 5, a.stock[a.gun] + Mag[a.gun]);
                    a.clip[WeaponGrenade] = Mathf.Min(Mag[WeaponGrenade], a.clip[WeaponGrenade] + 1);
                }
                b.streak = 0;
                b.motor.enabled = false; b.respawn = 2.5f; b.reload = 0;
            }
            EmitHit(a, b, amount, weapon, zone, !b.Alive);
            if (!b.Alive) { b.ClearAssists(); lastKillShutdown = false; }
            if (hosting) { RecordDamage(a, b, amount, head, !b.Alive); if (!b.Alive && !selfKill) RecordKill(a, b, head); }
            if (campaignStage >= 0 && b == me && !b.Alive)
            {
                int maxD = Campaign.Stages[campaignStage].maxDeaths;
                if (maxD > 0 && me.deaths > maxD) { Finish(); return; }
            }
            if (!selfKill)
            {
                if (matchMode == 1)
                {
                    if ((uint)a.faction < 2 && teamScore[a.faction] >= goal) Finish();
                }
                else if (a.kills >= goal) Finish();
            }
        }

        void ShowShot(Pilot p, Vector3 end, Vector3 normal, bool flesh, bool main, int weapon, int triggerId)
        {
            if (main)
            {
                shotsSeen++;
                p.mapRevealUntil = Time.time + 1.5f;
                if (p == me)
                {
                    ownShots++;
                    if (!client) Kick(p);
                    else if (!ConsumePrediction(triggerId, weapon) && p.Alive && p.gun == weapon)
                    {
                        // An unpredicted round still gets feedback. Don't predict it
                        // again on the very next frame of the same held trigger.
                        Kick(p);
                        AddRecoilFeedback(p);
                        if (triggerId != 0 && triggerId == p.command.triggerId)
                            predictedShot = Mathf.Max(predictedShot, Delay[weapon]);
                    }
                }
                else { if (p.gun == weapon) p.rig.Fire(); sound.Shot(p.Eye, weapon, false); }
            }
            if (client && p == me && !flesh)
            {
                var delta = end - p.Eye; float dist = delta.magnitude;
                if (dist > .001f && HitPilotShield(p.Eye, delta * (1f / dist), dist, p))
                    combatFeedback.RecordHit(HitKind.Shielded, 0);
            }
            var muzzle = p == me ? gun.Muzzle : p.rig.Muzzle;
            if (p.gun != weapon || (muzzle - p.Eye).sqrMagnitude > 5) muzzle = p.Eye + p.Aim * .6f;
            effects.Shot(muzzle, end, normal, flesh, weapon, p == me);
        }

        void ShowHit(Pilot a, Pilot b, int damage, int weapon, HitZone zone, bool died)
        {
            contacts++;
            float now = Time.time;
            if (client && a != null && me != null && a.id == me.id) RecordAssistDamage(b, a, damage, now);
            bool head = zone == HitZone.Head || zone == HitZone.Backstab;
            if (b == me)
            {
                var v = a.Pos - b.Pos;
                hurtAngle = Mathf.DeltaAngle(me.yaw, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg);
                combatFeedback.RegisterDamageFrom(me.Pos.x, me.Pos.z, me.yaw, a.Pos.x, a.Pos.z, damage);
                damageFx = .52f; sound.Cue(died ? "down" : "hurt");
                if (died)
                {
                    CancelInspect();
                    killerId = a.id;
                    killer = a.name;
                    killerWeapon = Mathf.Clamp(weapon, 0, Weapons - 1);
                    killerZone = zone;
                    killerDist = Vector3.Distance(a.Pos, b.Pos);
                    killerLastPos = a.Eye;
                    killcamYaw = me.yaw;
                    killcamPitch = me.pitch;
                    killcamZoom = 0f;
                    mapOpen = false;
                    streakBannerUntil = 0f;
                    streakBannerCount = 0;
                    shutdownUntil = 0f;
                    assistUntil = 0f;
                    combatFeedback.OnDeath();
                }
            }
            else b.rig?.Hit();
            if (a == me)
            {
                lastDamage = damage; hitFx = died ? .32f : .17f; headFx = head; killFx = died;
                combatFeedback.RecordHit(died ? HitKind.Kill : (head ? HitKind.Headshot : HitKind.Normal), damage, head);
                sound.Cue(weapon == WeaponKnife ? "knife_hit" : (died ? "kill" : (head ? "head" : "hit")));
                if (died)
                {
                    fragFx = 1.65f; fragLabel = b.name; combatFeedback.RegisterKill(b.name, head);
                    bool shutdown = client ? IsShutdownStreak(b.streak) : lastKillShutdown;
                    if (shutdown) { shutdownVictim = b.name; shutdownUntil = now + 2.2f; }
                    int streak = Mathf.Max(me.streak, combatFeedback.Streak);
                    if (streak >= 2) { streakBannerCount = streak; streakBannerUntil = now + 1.8f; sound.Cue("streak_up"); }
                }
            }
            else if (client && died && b != me && me != null && IsTeammate(me, a) && QualifiesForAssist(b, me.id, now))
            {
                me.assists++;
                assistVictim = b.name;
                assistUntil = now + 1.55f;
            }
            if (head)
            {
                Vector3 n = a.Eye - b.Eye;
                effects.HeadImpact(b.Eye, n.sqrMagnitude > .0001f ? n.normalized : Vector3.up, weapon);
            }
            if (!died) return;
            if (client) { b.ClearAssists(); a.streak++; b.streak = 0; }
            totalKills++;
            effects.Eliminate(b.Pos);
            string wTag = (uint)weapon < (uint)FeedWeaponTags.Length ? FeedWeaponTags[weapon] : "[武器]";
            string fTag = zone == HitZone.Backstab ? wTag + " [背刺]" : zone == HitZone.Head ? wTag + " [爆头]" : wTag;
            if (a != null && a.slide.Active) fTag += " [滑铲]";
            feed.Insert(0, new Elim { a = a.name, b = b.name, tag = fTag, weapon = weapon, zone = zone, head = head, local = a == me || b == me, time = Time.time });
            if (feed.Count > 4) feed.RemoveAt(feed.Count - 1);
            Debug.Log("[Skybreak] Elimination " + a.id + " > " + b.id + " w=" + weapon + " zone=" + zone);
        }
    }
}
