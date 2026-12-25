using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skybreak
{
    /// <summary>Camera-local presentation only. The controller owns aiming, hits, ammo and timing.</summary>
    public sealed class ViewGun : MonoBehaviour
    {
        const int GunLayer = 8;
        const float Mm = .001f;
        const float Riser = 36f;

        // Geometry is authored in millimetres around the optical centre, transforms in metres.
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Vector3 M(float x, float y, float z) => V(x, y, z) * Mm;

        sealed class Rig
        {
            public Transform root, bolt, magazine, foreEnd, muzzle, flash, dot, gripHand;
            public Transform safeHandle, biteHandle;
            public Transform[] opticModels;
            public int activeOptic = -1;
            public Vector3 magSocket, support, boltHome;
            public Vector3 hip, angles, magGrip, wrist = M(54,-171,-104);
            public float eye, rate, kick, flame;
            public bool cycling, lit, isSniper, isMelee, isPistol, isGrenade;
            public float lastAim;
        }

        readonly List<Object> owned = new List<Object>(64);
        readonly Rig[] rigs = new Rig[8];
        Rig active;
        Transform mount, supportHand, leftArm, rightArm;
        Material metal, alloy, fabric, dotInk, flameInk;
        string skinKey = Relay.DefaultWeaponSkin;
        Texture2D skinMap, ownedSkinMap;
        float gait, run, movement, swayX, swayY, reloadPhase, swapTime = 1f;
        float shotTime = 1.4f, recoil, velocity, currentAim;
        float inspectTime = 1f, meleeTime = 1f;
        float throwCharge, throwReleaseTime = 1f;
        float motion = .65f, flash = .55f;
        int viewmodelStyle;
        float carriedWork, eye;
        Vector3 restHip, restAngles;
        int shotFrame = -1;
        bool isFlashing, movingHand, settledAim, meleeHeavy;

        // Motion controls cosmetic movement only. Functional controls and ADS remain live at zero.
        public float Motion
        {
            get => motion;
            set => motion = Mathf.Clamp01(value);
        }

        // 0=标准, 1=紧凑低位, 2=迷你竞技（仅作用于腰射持枪偏移与比例，开镜完全对齐光学中心）
        public int ViewmodelStyle
        {
            get => viewmodelStyle;
            set
            {
                int clamped = Mathf.Clamp(value, 0, 2);
                if (viewmodelStyle == clamped) return;
                viewmodelStyle = clamped;
                settledAim = false;
            }
        }

        public float Flash
        {
            get => flash;
            set
            {
                float level = Mathf.Clamp01(value);
                if (flash == level) return;
                flash = level;
                if (flameInk != null) ApplyFlashColor();
                if (active != null && isFlashing) UpdateFlash();
            }
        }

        public Vector3 Muzzle => active != null ? active.muzzle.position : transform.position;

        public void Init(Camera view)
        {
            if (active != null) return;
            mount = transform;
            if (mount.parent == null && view != null && view.transform != mount)
                mount.SetParent(view.transform, false);
            gameObject.layer = GunLayer;
            mount.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            mount.localScale = Vector3.one;

            BuildMaterials();
            // Warm all eight models here: changing weapons or optics never builds a mesh during play.
            for (int i = 0; i < rigs.Length; i++)
            {
                rigs[i] = BuildGun(i);
                if (i != 0) rigs[i].root.gameObject.SetActive(false);
            }
            active = rigs[0];
            restHip = active.hip;
            restAngles = active.angles;
            eye = active.eye;
            var hand = new Part(2200);
            AddGlove(hand, true);
            supportHand = Bake(hand,mount,"Left / cradle",fabric);
            BuildSleeves();
            movingHand = true;
            Pose(0, 0f, 0f, -1f, 0f, 0f, false);
        }

        public void SetOptic(int weapon, int opticIndex)
        {
            if (weapon < 0 || weapon >= rigs.Length) return;
            var rig = rigs[weapon];
            if (rig == null || rig.opticModels == null || rig.opticModels.Length == 0) return;
            int idx = Mathf.Clamp(opticIndex, 0, rig.opticModels.Length - 1);
            if (rig.activeOptic == idx) return;
            for (int i = 0; i < rig.opticModels.Length; i++)
                if (rig.opticModels[i] != null) rig.opticModels[i].gameObject.SetActive(i == idx);
            rig.activeOptic = idx;
        }

        public void Fire()
        {
            if (active == null) return;
            inspectTime = 1f;
            if (active.isGrenade) { ThrowRelease(); return; }
            shotTime = 0f;
            shotFrame = Time.frameCount;
            velocity = Mathf.Min(82f, velocity + (active.isSniper ? 82f : active.isPistol ? 64f : 74f));
            if (flash > 0f && !active.isMelee) UpdateFlash();
        }

        public void ThrowPrep(float charge01)
        {
            throwCharge = Mathf.Clamp01(charge01);
            if (throwCharge > 0f) inspectTime = 1f;
            if (active != null && active.isGrenade) settledAim = false;
        }

        public void ThrowRelease()
        {
            inspectTime = 1f;
            throwReleaseTime = 0f;
            throwCharge = 0f;
            settledAim = false;
        }

        public void Inspect()
        {
            if (active == null) return;
            inspectTime = 0f;
            meleeTime = 1f;
            settledAim = false;
        }

        public void CancelInspect()
        {
            if (inspectTime >= 1f) return;
            inspectTime = 1f;
            settledAim = false;
        }

        public void MeleeSwing(bool heavy)
        {
            if (active == null) return;
            meleeTime = 0f;
            meleeHeavy = heavy;
            inspectTime = 1f;
            shotTime = 0f;
            shotFrame = Time.frameCount;
            velocity = Mathf.Min(64f, velocity + (heavy ? 54f : 36f));
            settledAim = false;
        }

        void UpdateFlash()
        {
            if (active == null || active.isMelee || active.isGrenade || active.flash == null) return;
            float age = shotTime / (active == rigs[1] || active.isSniper ? .064f : .048f);
            bool show = flash > 0f && age < 1f;
            if (show)
            {
                float pulse = (.90f + .10f * Ease(0, .18f, age)) * (1 - Ease(.30f, 1f, age));
                float scale = active.flame * Mathf.Sqrt(flash) * pulse * (1f - currentAim * .43f);
                show = scale > .025f;
                if (show) active.flash.localScale = Vector3.one * scale;
            }
            if (show == isFlashing) return;
            active.flash.gameObject.SetActive(show);
            isFlashing = show;
        }

        static float Ease(float a, float b, float t)
        {
            float u = Mathf.Clamp01((t - a) / (b - a));
            return u * u * (3f - 2f * u);
        }

        void Select(Rig gun)
        {
            if (isFlashing && active.flash != null) active.flash.gameObject.SetActive(false);
            isFlashing = false;
            active.root.gameObject.SetActive(false);
            active = gun;
            gun.root.gameObject.SetActive(true);
            if (gun.bolt != null) { gun.bolt.localPosition = gun.boltHome; gun.bolt.localRotation = Quaternion.identity; }
            if (gun.foreEnd != null) gun.foreEnd.localPosition = Vector3.zero;
            bool twoHand = !gun.isMelee && !gun.isPistol && !gun.isGrenade;
            if (supportHand != null) supportHand.gameObject.SetActive(twoHand);
            if (leftArm != null) leftArm.gameObject.SetActive(twoHand);
            shotTime = 1.4f;
            swapTime = 0f;
            inspectTime = 1f;
            meleeTime = 1f;
            throwCharge = 0f;
            throwReleaseTime = 1f;
            meleeHeavy = false;
            settledAim = false;
            carriedWork = ReloadWeight(reloadPhase);
            reloadPhase = 0f;
            movingHand = twoHand;
        }

        static float ReloadWeight(float t) => Ease(0f,.235f,t) * (1f - Ease(.72f,1f,t));

        public void Showcase(int weapon, float yaw, float pitch, float zoomOffset)
        {
            if (active == null) return;
            Rig gun = rigs[(uint)weapon < (uint)rigs.Length ? weapon : 0];
            if (gun != active) Select(gun);
            if (supportHand != null) supportHand.gameObject.SetActive(false);
            if (leftArm != null) leftArm.gameObject.SetActive(false);
            if (rightArm != null) rightArm.gameObject.SetActive(false);
            if (gun.gripHand != null) gun.gripHand.gameObject.SetActive(false);
            if (gun.dot != null && gun.lit) { gun.lit = false; gun.dot.gameObject.SetActive(false); }
            if (isFlashing && gun.flash != null) { isFlashing = false; gun.flash.gameObject.SetActive(false); }
            if (gun.isMelee && gun.safeHandle != null && gun.biteHandle != null)
            {
                gun.safeHandle.localRotation = Quaternion.identity;
                gun.biteHandle.localRotation = Quaternion.identity;
            }
            if (gun.bolt != null) { gun.bolt.localPosition = gun.boltHome; gun.bolt.localRotation = Quaternion.identity; }
            if (gun.foreEnd != null) gun.foreEnd.localPosition = Vector3.zero;
            if (gun.magazine != null) { gun.magazine.SetLocalPositionAndRotation(gun.magSocket, Quaternion.identity); }
            movingHand = !gun.isMelee && !gun.isPistol && !gun.isGrenade;
            // 按 ConsoleUI 右侧 3D 视口矩形计算 NDC 中心（左侧固定放全部菜单按钮），确保 8 件装备完整居中且不被裁切。
            int idx = (uint)weapon < (uint)rigs.Length ? weapon : 0;
            float sw = Mathf.Max(1f, Screen.width), sh = Mathf.Max(1f, Screen.height);
            float aspect = sw / sh;
            float uiScale = Mathf.Min(sw / 1440f, sh / 900f);
            float uiW = sw / uiScale, uiH = sh / uiScale;
            float margin = Mathf.Max(58f, uiW * .067f);
            float vpLeft = margin + 414f + 54f;
            float vpRight = Mathf.Max(vpLeft + 220f, uiW - margin);
            float vpTop = uiH * .5f - 385f + 52f + 64f;
            float vpBottom = uiH - 88f - 76f;
            float ndcX = ((vpLeft + vpRight) * .5f / uiW) * 2f - 1f;
            float ndcY = 1f - ((vpTop + vpBottom) * .5f / uiH) * 2f;
            float baseDist = idx == 7 ? .34f : idx == 6 ? .38f : idx == 5 ? .48f : idx == 2 ? .76f : idx == 4 ? 1.56f : idx == 3 ? 1.32f : idx == 1 ? .98f : 1.08f;
            float aspectPad = aspect < 1.68f ? (1.72f / Mathf.Max(1.25f, aspect)) : 1f;
            float dist = Mathf.Clamp(baseDist * aspectPad - zoomOffset * (baseDist / .85f), .22f, 2.15f);
            Vector3 center = idx == 7 ? M(0, -10, 0)
                : idx == 6 ? M(0, 2, 16)
                : idx == 5 ? M(0, -68, 22)
                : idx == 4 ? M(0, -100, 306)
                : idx == 3 ? M(0, -98, 251)
                : idx == 2 ? M(0, -112, 75)
                : idx == 1 ? M(0, -98, 114)
                : M(0, -102, 154);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            float halfH = dist * Mathf.Tan(23f * Mathf.Deg2Rad);
            float halfW = halfH * aspect;
            Vector3 stagePos = new Vector3(ndcX * halfW, ndcY * halfH, dist);
            mount.localScale = Vector3.one;
            mount.SetLocalPositionAndRotation(stagePos - rot * center, rot);
            settledAim = false;
        }

        public void Pose(int weapon, float ads, float speed, float reload,
                         float deltaYaw, float deltaPitch, bool sprint, float slideBlend = 0f)
        {
            if (active == null) return;
            int idx = Mathf.Clamp(weapon, 0, rigs.Length - 1);
            bool scatter = idx == 1, sniper = idx == 4, pistol = idx == 5, melee = idx == 6, grenade = idx == 7;
            bool twoHand = !melee && !pistol && !grenade;
            Rig gun = rigs[idx];
            if (gun != active) Select(gun);
            if (rightArm != null && !rightArm.gameObject.activeSelf) rightArm.gameObject.SetActive(true);
            if (gun.gripHand != null && !gun.gripHand.gameObject.activeSelf) gun.gripHand.gameObject.SetActive(true);
            if (supportHand != null && supportHand.gameObject.activeSelf != twoHand) supportHand.gameObject.SetActive(twoHand);
            if (leftArm != null && leftArm.gameObject.activeSelf != twoHand) leftArm.gameObject.SetActive(twoHand);

            float dt = Mathf.Clamp(Time.deltaTime, 0, .065f);
            float follow = 1f - Mathf.Exp(-10f * dt);
            speed = Mathf.Clamp01(speed);
            movement += (speed - movement) * follow;
            run += ((sprint ? speed : 0f) - run) * follow;
            if (swapTime < .6f)
            {
                float mix = motion == 0f || swapTime + dt >= .6f ? 1f : follow;
                restHip = Vector3.Lerp(restHip, gun.hip, mix);
                restAngles = Vector3.Lerp(restAngles, gun.angles, mix);
                eye = Mathf.Lerp(eye, gun.eye, mix);
            }
            float turn = 1f / Mathf.Max(.125f, dt * 60f);
            swayX += (Mathf.Clamp(deltaYaw * turn, -3f, 3f) - swayX) * follow;
            swayY += (Mathf.Clamp(deltaPitch * turn, -3f, 3f) - swayY) * follow;
            gait = (gait + dt * (5f + 3.3f * movement + 1.5f * run)) % (2f * Mathf.PI);

            if (melee || grenade)
            {
                reloadPhase = 0f;
            }
            else if (reload >= 0)
                reloadPhase = Mathf.MoveTowards(reloadPhase, Mathf.Clamp01(reload), 3f * dt);
            else if (reloadPhase > 0)
            {
                reloadPhase = Mathf.MoveTowards(reloadPhase, reloadPhase < .5f ? 0f : 1f, 3.5f * dt);
                if (reloadPhase >= 1f) reloadPhase = 0f;
            }
            float t = reloadPhase;
            float work = (melee || grenade) ? 0f : Mathf.Max(ReloadWeight(t), carriedWork * (1f - Ease(0, .16f, swapTime)));
            float aim = currentAim = (melee || grenade) ? 0f : Mathf.Clamp01(ads) * (1f - work);
            float free = 1f - aim;
            float dash = run * (1f - work);
            swapTime = Mathf.Min(1f, swapTime + dt);
            if ((aim > .05f || t > 0f || motion == 0f) && inspectTime < 1f) inspectTime = 1f;
            if (inspectTime < 1f) inspectTime = Mathf.Min(1f, inspectTime + dt / (melee ? 1.35f : 1.45f));
            if (meleeTime < 1f) meleeTime = Mathf.Min(1f, meleeTime + dt * (meleeHeavy ? 1.75f : 2.5f));
            if (throwReleaseTime < 1f) throwReleaseTime = Mathf.Min(1f, throwReleaseTime + dt * 2.2f);
            float dip = melee ? 0f : Ease(0f, .075f, swapTime) * (1f - Ease(.075f, .23f, swapTime));

            if (shotTime < 1.4f && shotFrame != Time.frameCount) shotTime += dt;
            if (isFlashing) UpdateFlash();
            if (velocity != 0 || recoil != 0)
            {
                float rate = gun.rate;
                float b = velocity + rate * recoil;
                float decay = Mathf.Exp(-rate * dt);
                recoil = (recoil + b * dt) * decay;
                velocity = (velocity - rate * b * dt) * decay;
                if (recoil < .0001f && Mathf.Abs(velocity) < .01f) velocity = recoil = 0;
            }
            float kick = Mathf.Min(1.35f, recoil) * motion * gun.kick;
            float pump = scatter ? Ease(.09f, .225f, shotTime) * (1f - Ease(.24f, .405f, shotTime)) : 0f;
            float boltLift = sniper ? Ease(.14f, .28f, shotTime) * (1f - Ease(.92f, 1.08f, shotTime)) : 0f;
            float boltPull = sniper ? Ease(.28f, .54f, shotTime) * (1f - Ease(.58f, .88f, shotTime)) : 0f;
            float seat = Ease(.64f, .705f, t) * (1f - Ease(.705f, .79f, t));
            float rack = Ease(.74f, .82f, t) * (1f - Ease(.82f, .91f, t));
            float cycle = (melee || grenade) ? 0f : sniper ? Mathf.Max(rack, boltPull) : Mathf.Max(rack, scatter ? pump : Mathf.Min(1f, recoil));
            Vector3 slide = M(0, 0, -39f * (scatter ? cycle : 0f));
            if (!melee && !grenade && (cycle > 0f || boltLift > 0f || gun.cycling))
            {
                float stroke = sniper ? 58f : pistol ? 28f : 26f;
                gun.bolt.localPosition = gun.boltHome + M(0, 0, -stroke * cycle);
                if (sniper) gun.bolt.localRotation = Quaternion.Euler(0, 0, 62f * boltLift);
                if (scatter && gun.foreEnd != null) gun.foreEnd.localPosition = slide;
                gun.cycling = cycle > 0f || boltLift > 0f;
            }

            // 蝴蝶刀：切刀 3 段式甩刀展开（0-0.22s 起手甩开 / 0.22-0.42s 惯性翻转回抛 / 0.42-0.58s 清脆合拢定格）
            float drawWristRoll = 0f, drawWristPitch = 0f, drawWristYaw = 0f;
            Vector3 drawDrift = Vector3.zero;
            if (melee && gun.safeHandle != null && gun.biteHandle != null)
            {
                float safeAngle = 0f, biteAngle = 0f;
                if (swapTime < .58f)
                {
                    float d = swapTime / .58f;
                    if (d < .38f) // 0.00-0.22s 起手甩开
                    {
                        float u = Ease(0f, .38f, d);
                        biteAngle = -165f * u;
                        safeAngle = 32f * u;
                        drawWristPitch = -14f * u;
                        drawWristRoll = -26f * u;
                        drawDrift = M(10f, -24f, -12f) * u;
                    }
                    else if (d < .72f) // 0.22-0.42s 惯性翻转回抛
                    {
                        float u = Ease(.38f, .72f, d);
                        biteAngle = Mathf.Lerp(-165f, -72f, u);
                        safeAngle = Mathf.Lerp(32f, 152f, u);
                        drawWristPitch = Mathf.Lerp(-14f, 16f, u);
                        drawWristYaw = Mathf.Sin(u * Mathf.PI) * -28f;
                        drawWristRoll = Mathf.Lerp(-26f, 34f, u);
                        drawDrift = M(Mathf.Lerp(10f, -14f, u), Mathf.Lerp(-24f, 14f, u), Mathf.Lerp(-12f, 10f, u));
                    }
                    else // 0.42-0.58s 清脆合拢定格 + 轻微阻尼回弹
                    {
                        float u = (d - .72f) / .28f;
                        float snap = 1f - Mathf.Exp(-7.5f * u) * Mathf.Cos(u * Mathf.PI * 1.4f);
                        snap = Mathf.Clamp(snap, 0f, 1.12f);
                        biteAngle = Mathf.Lerp(-72f, 0f, snap);
                        safeAngle = Mathf.Lerp(152f, 0f, snap);
                        drawWristPitch = Mathf.Lerp(16f, 0f, Ease(0f, 1f, u));
                        drawWristRoll = Mathf.Lerp(34f, 0f, Ease(0f, 1f, u));
                        drawDrift = Vector3.Lerp(M(-14f, 14f, 10f), Vector3.zero, Ease(0f, 1f, u));
                    }
                }
                if (inspectTime < 1f)
                {
                    float u = inspectTime;
                    // 0.00-0.35 开柄甩转 / 0.35-0.75 横转展示刃面 / 0.75-1.00 回扣锁定
                    if (u < .35f)
                    {
                        float w = Ease(0f, .35f, u);
                        safeAngle = Mathf.Max(safeAngle, 148f * Mathf.Sin(w * Mathf.PI));
                        biteAngle = Mathf.Min(biteAngle, -162f * w);
                    }
                    else if (u < .75f)
                    {
                        float w = (u - .35f) / .40f;
                        safeAngle = Mathf.Max(safeAngle, 128f * Mathf.Abs(Mathf.Sin(w * Mathf.PI)));
                        biteAngle = Mathf.Min(biteAngle, -162f * (1f - .35f * Mathf.Sin(w * Mathf.PI)));
                    }
                    else
                    {
                        float w = Ease(.75f, 1f, u);
                        safeAngle = Mathf.Max(safeAngle, 0f);
                        biteAngle = Mathf.Min(biteAngle, Mathf.Lerp(-162f, 0f, w));
                    }
                }
                // 严格限制 safeHandle >= 0、biteHandle <= 0（绕 X 轴单侧展开），绝不交叉穿模
                gun.safeHandle.localRotation = Quaternion.Euler(Mathf.Clamp(safeAngle, 0f, 178f), 0f, 0f);
                gun.biteHandle.localRotation = Quaternion.Euler(Mathf.Clamp(biteAngle, -178f, 0f), 0f, 0f);
            }

            float slideCant = Mathf.Clamp01(slideBlend);
            bool fixedAim = !melee && !grenade && aim == 1f && slideCant <= .001f && swapTime >= .6f && kick == 0f && t == 0f &&
                            !movingHand && !gun.cycling && shotTime > (sniper ? 1.2f : .41f);
            if (fixedAim && settledAim) return;
            settledAim = fixedAim;

            float step = Mathf.Sin(gait), bounce = Mathf.Cos(gait * 2f);
            float breath = Mathf.Sin(Time.time * 1.45f);
            Vector3 hip = restHip;
            Vector3 drift = M(step * movement * (2.6f + 1.9f * dash) - .86f * swayX + .55f * breath,
                              bounce * movement * (1.45f + 1.2f * dash) + .72f * swayY + .8f * breath,
                              step * movement * 1.3f);
            drift += M(2, -13, 6) * dash + M(2, -18, 2) * dip + M(-28, 70, 28) * work + M(0, 2, 0) * seat;
            Vector3 tilt = V(.16f * movement * bounce + .15f * swayY,
                             -.19f * swayX + .25f * movement * step,
                             .12f * swayX - .35f * movement * step);
            tilt += V(3, -8, 7) * dash + V(2, -1, -2) * dip + V(2, -8, -20) * work + V(-.55f, 0, .6f) * seat;
            if (!melee && !grenade && slideCant > .001f)
            {
                // 战术滑铲 2.0 枪模低姿 14.5° 侧倾（开镜时由 free 系数自动归零回正，weaponMotion=0 时完全静稳）
                drift += M(-18f, -26f, 16f) * slideCant;
                tilt += V(3.2f, 4.8f, 14.5f) * slideCant;
            }
            if (sniper && boltLift > 0f)
            {
                drift += M(-12, 14, -10) * boltLift;
                tilt += V(4.2f, -6.5f, -11f) * boltLift;
            }
            if (melee)
            {
                drift += drawDrift;
                tilt += V(drawWristPitch, drawWristYaw, drawWristRoll);
                if (inspectTime < 1f)
                {
                    float u = inspectTime;
                    float fl = Ease(0f, .2f, u) * (1f - Ease(.82f, 1f, u));
                    float showBlade = u >= .32f && u <= .78f ? Mathf.Sin(((u - .32f) / .46f) * Mathf.PI) : 0f;
                    drift += M(-34f * fl, 24f * fl + 10f * showBlade, 22f * fl);
                    tilt += V(10f * fl - 12f * showBlade, -28f * fl - 22f * showBlade, Mathf.Sin(u * Mathf.PI * 2f) * 32f * fl);
                }
                if (meleeTime < 1f)
                {
                    float u = meleeTime;
                    if (meleeHeavy)
                    {
                        // 右键重刺：前 0.22 蓄力微收，中段干脆前刺，尾段利落收回
                        float pull = u < .22f ? Ease(0f, .22f, u) : 1f - Ease(.22f, .42f, u);
                        float stab = u >= .18f ? Ease(.18f, .42f, u) * (1f - Ease(.52f, 1f, u)) : 0f;
                        drift += M(12f * pull - 22f * stab, -10f * pull + 14f * stab, -26f * pull + 148f * stab);
                        tilt += V(-8f * pull + 14f * stab, 10f * pull - 18f * stab, -38f * stab);
                    }
                    else
                    {
                        // 左键轻划：右上到左下干脆斜削 + 轻微手腕回正
                        float slash = Ease(0f, .38f, u) * (1f - Ease(.46f, 1f, u));
                        drift += M(-116f * slash, -32f * slash, 48f * slash);
                        tilt += V(-18f * slash, -56f * slash, 52f * slash);
                    }
                }
            }
            if (!melee && !grenade && inspectTime < 1f)
            {
                // 通用热兵器检视（约 1.45s）：微拉近抬起向左倾斜展示涂装 -> 顺滑翻转向右展示另一侧 -> 柔和回正
                float u = inspectTime;
                float env = Ease(0f, .18f, u) * (1f - Ease(.82f, 1f, u));
                float leftShow = Ease(0f, .24f, u) * (1f - Ease(.38f, .56f, u));
                float rightShow = Ease(.34f, .58f, u) * (1f - Ease(.78f, 1f, u));
                drift += M(-24f * leftShow + 30f * rightShow, 34f * env, -42f * env);
                tilt += V(-8f * env - 6f * rightShow, -26f * leftShow + 34f * rightShow, -28f * leftShow + 24f * rightShow);
            }
            if (grenade)
            {
                if (inspectTime < 1f)
                {
                    float u = inspectTime;
                    float env = Ease(0f, .20f, u) * (1f - Ease(.80f, 1f, u));
                    drift += M(-18f * env, 26f * env, -22f * env);
                    tilt += V(-10f * env, -24f * Mathf.Sin(u * Mathf.PI * 2f) * env, 28f * Mathf.Sin(u * Mathf.PI) * env);
                }
                if (swapTime < .45f)
                {
                    float bob = Mathf.Sin((swapTime / .45f) * Mathf.PI);
                    drift += M(0f, 18f * bob, 0f);
                    tilt += V(-12f * bob, 0f, -10f * bob);
                }
                if (throwCharge > 0f)
                {
                    drift += M(38f, 44f, -68f) * throwCharge;
                    tilt += V(-22f, 18f, -16f) * throwCharge;
                }
                if (throwReleaseTime < 1f)
                {
                    float throwArc = Ease(0f, .26f, throwReleaseTime) * (1f - Ease(.38f, 1f, throwReleaseTime));
                    drift += M(-48f, -34f, 128f) * throwArc;
                    tilt += V(36f, -16f, 12f) * throwArc;
                }
            }
            Vector3 vmOffset = viewmodelStyle == 2 ? M(26f, -40f, -32f) : viewmodelStyle == 1 ? M(14f, -24f, -16f) : Vector3.zero;
            float vmScale = viewmodelStyle == 2 ? Mathf.Lerp(.82f, 1f, aim) : viewmodelStyle == 1 ? Mathf.Lerp(.91f, 1f, aim) : 1f;
            Vector3 angles = (restAngles + tilt * motion) * free;
            angles += V(-1.68f + 1.08f * aim, .24f, .28f) * kick;
            Vector3 pivot = (hip + vmOffset + drift * motion) * free + M(0,0,eye) * aim;
            pivot += M(0, 1.55f * free, -9.6f + 4.8f * aim) * kick;
            Quaternion rotation = Quaternion.Euler(angles);
            Quaternion inverse = Quaternion.Inverse(rotation);
            mount.localScale = Vector3.one * vmScale;
            mount.SetLocalPositionAndRotation(pivot, rotation);
            if (!melee && !grenade) AimDot(gun, pivot, inverse, aim);

            if (twoHand && (t > 0 || (scatter && cycle > 0) || movingHand))
            {
                ReloadHand(gun, t, slide, seat);
                movingHand = t > 0 || (scatter && cycle > 0);
            }
            if (pistol && t > 0 && gun.magazine != null)
            {
                float pull = Ease(.20f, .40f, t) * (1f - Ease(.58f, .76f, t));
                gun.magazine.SetLocalPositionAndRotation(gun.magSocket + M(0, -110f * pull, 14f * pull), Quaternion.Euler(-8f * pull, 0, 0));
            }
            if (twoHand) FitSleeve(leftArm, leftWrist, inverse * (M(-245,-374,135) - pivot));
            FitSleeve(rightArm, gun.wrist, inverse * (M(287,-356,65) - pivot));
        }

        // The dot is the lens-plane intersection of the central ray, even during the raise.
        static void AimDot(Rig gun, Vector3 pivot, Quaternion inverse, float aim)
        {
            if (aim < .78f && !gun.lit) return;
            float visible = Ease(.78f, .94f, aim);
            Vector3 hit = Vector3.zero;
            if (visible > 0 && aim < 1f)
            {
                Vector3 ray = inverse * Vector3.forward;
                Vector3 offset = inverse * V(pivot.x, pivot.y, 0);
                hit = ray * (offset.z / ray.z) - offset;
                float edge = Mathf.Max(Mathf.Abs(hit.x), 1.25f * Mathf.Abs(hit.y));
                visible *= 1f - Ease(.014f, .020f, edge);
            }
            if (gun.lit != (visible > .08f))
            {
                gun.lit = visible > .08f;
                gun.dot.gameObject.SetActive(gun.lit);
            }
            if (gun.lit && (aim < 1f || gun.lastAim < 1f))
            {
                gun.dot.localPosition = hit;
                gun.dot.localScale = Vector3.one * visible;
            }
            gun.lastAim = aim;
        }

        Vector3 leftWrist;
        void ReloadHand(Rig gun, float t, Vector3 slide, float seat)
        {
            float grasp = Ease(.04f, .235f, t) * (1f - Ease(.72f, .93f, t));
            float pull = Ease(.235f, .395f, t) * (1f - Ease(.56f, .7f, t));
            float low = Ease(.33f, .465f, t) * (1f - Ease(.475f, .615f, t));
            float approach = 4f * grasp * (1f - grasp);
            Vector3 mag = gun.magSocket + M(-12, -126, 18) * pull
                        + M(28, -196, -36) * low + M(0, 2, 0) * seat;
            Quaternion tilt = Quaternion.Euler(-8f * pull, 9f * pull, -6f * pull);
            gun.magazine.SetLocalPositionAndRotation(mag, tilt);
            Vector3 grip = mag + tilt * gun.magGrip;
            Vector3 hand = Vector3.Lerp(gun.support + slide, grip, grasp) + M(-40, -34, 1) * approach;
            Quaternion turn = Quaternion.Slerp(Quaternion.identity, tilt * Quaternion.Euler(5,-11,-24), grasp);
            supportHand.SetLocalPositionAndRotation(hand, turn);
            leftWrist = hand + turn * M(-75,-50,-63);
        }

        static void FitSleeve(Transform arm, Vector3 wrist, Vector3 elbow)
        {
            Vector3 axis = elbow - wrist;
            arm.SetLocalPositionAndRotation(wrist, Quaternion.LookRotation(axis, Vector3.up));
            arm.localScale = V(1, 1, axis.magnitude / .36f);
        }

        void OnDestroy()
        {
            foreach (Object asset in owned)
                if (asset != null) Destroy(asset);
            owned.Clear();
            skinMap = null;
            ownedSkinMap = null;
        }

        // A single opaque palette for the solid parts. The reticle and short flame each have
        // one dedicated unlit draw, independent of lighting, with no HDR multiplier.
        enum Ink
        {
            Void, Gasket, Navy, Blue, Steel, Nickel, Cream, White,
            Rust, Orange, Sun, Gold, Weave, Glove, Pad, Seam,
            Cyan, Red, Hot, Lemon, Fire, Lens, Glint,
            Tide, Jade, Mint, Sand, Brass, Walnut, Flax, Basalt, Olive
        }

        static Texture2D CopySafeMips(Texture2D source)
        {
            const int levels = GunFinish.SafeMipCount;
            if (source.mipmapCount <= levels ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0 ||
                source.activeMipmapLimit != 0) return null;

            // The smaller mips blend adjacent inks. Keep the original BC7 blocks
            // through 32 x 32 and share one GPU copy across all four weapons.
            var safe = new Texture2D(source.width, source.height, source.format, levels, false)
            {
                name = source.name, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 1
            };
            safe.Apply(false, true);
            for (int i = 0; i < levels; ++i)
                Graphics.CopyTexture(source, 0, i, safe, 0, i);
            return safe;
        }

        static string SkinAtlasOf(string key) => key;

        void ApplySkinFinish(string key)
        {
            if (metal == null || alloy == null) return;
            float mSmooth = .36f, mMetal = .20f, aSmooth = .54f, aMetal = .58f;
            switch (key)
            {
                case "GunFinish_ForgeSignal":
                    mSmooth = .38f; mMetal = .24f; aSmooth = .58f; aMetal = .62f; break;
                case "GunFinish_Saltline":
                    mSmooth = .48f; mMetal = .14f; aSmooth = .60f; aMetal = .52f; break;
                case "GunFinish_Nightfall":
                    mSmooth = .34f; mMetal = .28f; aSmooth = .56f; aMetal = .64f; break;
                case "GunFinish_Skybreak":
                    mSmooth = .50f; mMetal = .32f; aSmooth = .68f; aMetal = .70f; break;
                case "GunFinish_ObsidianGold":
                    mSmooth = .58f; mMetal = .48f; aSmooth = .80f; aMetal = .88f; break;
                case "GunFinish_ArcticCyan":
                    mSmooth = .56f; mMetal = .22f; aSmooth = .72f; aMetal = .64f; break;
                case "GunFinish_CrimsonCarbon":
                    mSmooth = .46f; mMetal = .36f; aSmooth = .68f; aMetal = .74f; break;
            }
            metal.SetColor("_BaseColor", Color.white);
            metal.SetFloat("_Smoothness", mSmooth);
            metal.SetFloat("_Metallic", mMetal);
            alloy.SetColor("_BaseColor", Color.white);
            alloy.SetFloat("_Smoothness", aSmooth);
            alloy.SetFloat("_Metallic", aMetal);
        }

        bool TryLoadGunFinish(string key, out Texture2D map, out Texture2D ownedCopy, out string loadedKey)
        {
            string requested = Relay.NormalizeWeaponSkinKey(key);
            string atlas = SkinAtlasOf(requested);
            loadedKey = requested;
            Texture2D source = null;
            try
            {
                source = RuntimeAssetCache.Required<Texture2D>(atlas, "view gun");
            }
            catch (System.InvalidOperationException) when (atlas != Relay.DefaultWeaponSkin)
            {
                Debug.LogWarning($"[Skybreak] Missing weapon skin '{atlas}', falling back to '{Relay.DefaultWeaponSkin}'.");
                loadedKey = Relay.DefaultWeaponSkin;
                atlas = Relay.DefaultWeaponSkin;
                try
                {
                    source = RuntimeAssetCache.Required<Texture2D>(atlas, "view gun");
                }
                catch (System.InvalidOperationException)
                {
                    source = null;
                }
            }
            catch (System.InvalidOperationException)
            {
                source = null;
            }
            if (!source)
            {
                map = null;
                ownedCopy = null;
                return false;
            }
            ownedCopy = CopySafeMips(source);
            if (ownedCopy != null)
            {
                map = ownedCopy;
                // Only this view model loads the source. Keep editor asset references intact.
                if (!Application.isEditor)
                {
                    RuntimeAssetCache.Forget<Texture2D>(atlas);
                    Resources.UnloadAsset(source);
                }
            }
            else
            {
                map = source;
            }
            return true;
        }

        Texture2D LoadGunFinish(string key, out Texture2D ownedCopy, out string loadedKey)
        {
            if (!TryLoadGunFinish(key, out Texture2D map, out ownedCopy, out loadedKey))
                throw new System.InvalidOperationException("Missing GunFinish atlas");
            return map;
        }

        public void SetSkin(string key)
        {
            string target = Relay.NormalizeWeaponSkinKey(key);
            if (metal == null)
            {
                skinKey = target;
                return;
            }
            if (target == skinKey && skinMap != null) return;
            if (SkinAtlasOf(target) == SkinAtlasOf(skinKey) && skinMap != null)
            {
                skinKey = target;
                ApplySkinFinish(skinKey);
                return;
            }
            if (!TryLoadGunFinish(target, out Texture2D nextMap, out Texture2D nextOwned, out string loadedKey))
                return;
            if (loadedKey == skinKey && skinMap != null)
            {
                if (nextOwned != null) Destroy(nextOwned);
                return;
            }
            metal.SetTexture("_BaseMap", nextMap);
            alloy.SetTexture("_BaseMap", nextMap);
            fabric.SetTexture("_BaseMap", nextMap);
            dotInk.SetTexture("_BaseMap", nextMap);
            flameInk.SetTexture("_BaseMap", nextMap);
            if (ownedSkinMap != null)
            {
                owned.Remove(ownedSkinMap);
                Destroy(ownedSkinMap);
            }
            if (nextOwned != null) owned.Add(nextOwned);
            skinMap = nextMap;
            ownedSkinMap = nextOwned;
            skinKey = loadedKey;
            ApplySkinFinish(skinKey);
        }

        void BuildMaterials()
        {
            var map = LoadGunFinish(skinKey, out Texture2D ownedCopy, out string loadedKey);
            skinMap = map;
            ownedSkinMap = ownedCopy;
            skinKey = loadedKey;
            if (ownedCopy != null) owned.Add(ownedCopy);
            Shader lit = RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Lit", "view gun");
            Shader unlit = RuntimeAssetCache.RequiredShader("Universal Render Pipeline/Unlit", "view gun");
            Material Surface(string label, Shader shader, float smoothness = 0f, float metallic = .07f)
            {
                var material = new Material(shader) { name = "Relay / " + label };
                material.SetTexture("_BaseMap", map);
                if (shader == lit)
                {
                    material.SetFloat("_Metallic", metallic);
                    material.SetFloat("_Smoothness", smoothness);
                    material.SetFloat("_ReceiveShadows", 0f);
                    material.EnableKeyword("_RECEIVE_SHADOWS_OFF");
                    material.SetFloat("_EnvironmentReflections", 0f);
                    material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                }
                owned.Add(material);
                return material;
            }
            metal = Surface("satin alloy", lit, .36f, .20f);
            alloy = Surface("machined alloy", lit, .54f, .58f);
            fabric = Surface("ripstop", lit, .10f, .05f);
            dotInk = Surface("collimator", unlit);
            flameInk = Surface("amber", unlit);
            ApplySkinFinish(skinKey);
            ApplyFlashColor();
        }

        void ApplyFlashColor()
        {
            float intensity = .22f + .68f * flash;
            flameInk.SetColor("_BaseColor", new Color(intensity, intensity, intensity, 1f));
        }

        static Transform Node(Transform parent, string label)
        {
            GameObject child = new GameObject(label) { layer = GunLayer };
            child.transform.SetParent(parent, false);
            return child.transform;
        }

        Mesh BakeMesh(Part part, string label)
        {
            var mesh = new Mesh { name = label };
            owned.Add(mesh);
            mesh.SetVertices(part.vertices);
            mesh.SetNormals(part.normals);
            GunFinish.Remap(part.vertices, part.normals, part.uv, part.indices);
            mesh.SetUVs(0, part.uv);
            mesh.SetTriangles(part.indices, 0, true);
            mesh.UploadMeshData(true);
            return mesh;
        }

        readonly struct OpticPalette
        {
            public readonly Ink body, shell, trim, accent, glow;
            public OpticPalette(Ink body, Ink shell, Ink trim, Ink accent, Ink glow)
            { this.body = body; this.shell = shell; this.trim = trim; this.accent = accent; this.glow = glow; }
        }

        static OpticPalette OpticPaletteOf(int weapon) => weapon switch
        {
            0 => new OpticPalette(Ink.Navy, Ink.Cream, Ink.Blue, Ink.Orange, Ink.Cyan),
            1 => new OpticPalette(Ink.Basalt, Ink.Navy, Ink.Rust, Ink.Red, Ink.Cream),
            2 => new OpticPalette(Ink.Navy, Ink.Jade, Ink.Tide, Ink.Mint, Ink.Orange),
            3 => new OpticPalette(Ink.Walnut, Ink.Sand, Ink.Brass, Ink.Orange, Ink.Flax),
            _ => new OpticPalette(Ink.Basalt, Ink.Navy, Ink.Blue, Ink.Steel, Ink.Orange)
        };

        // 1× 全息红点：宽视野方形装甲护罩（EOTech 风格）+ 底部快速锁紧导轨座 + 侧面亮度键（随枪械涂装协调配色）。
        static void Holo1xOptic(Part p, OpticPalette pal)
        {
            p.Box(Ink.Basalt,0,-34,2,58,16,86,4,2);
            p.Box(pal.body,0,-27,6,64,12,52,3,2);
            p.Box(Ink.Gasket,0,-21,28,54,18,32,4,2);
            p.Box(Ink.Steel,-31,-27,6,4,8,22,1,1);
            p.Box(pal.accent,0,-21,45,36,8,3,1,1);
            Vector3[] Win(float e, float z) => Part.Section(0,0,z,54+2*e,38+2*e,6+e*.5f);
            Vector3[] r = Win(0,-10);
            void Rim(Ink c, float e, float z){ var n=Win(e,z); p.Band(c,r,n); r=n; }
            Rim(Ink.Lens,1.2f,-11);
            Rim(Ink.Void,3.2f,-11);
            Rim(pal.body,7.5f,-9);
            Rim(pal.shell,8.2f,6);
            Rim(pal.glow,7.8f,10);
            Rim(pal.trim,7.5f,22);
            Rim(Ink.Steel,2.5f,24);
            Rim(Ink.Gasket,0,22);
            Rim(Ink.Gasket,0,-10);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(pal.body,s*33,-8,4,8,24,38,3,1);
                p.Box(pal.accent,s*37.5f,-12,-6,1.5f,5,8);
            }
        }

        // 2× 战术镜：紧凑棱镜式镜筒（ACOG 风格）+ 顶部导光光纤条 + 倾斜悬臂导轨座（随枪械涂装协调配色）。
        static void Tactical2xOptic(Part p, OpticPalette pal)
        {
            p.Box(Ink.Basalt,0,-36,4,52,14,96,4,2);
            p.Box(pal.body,0,-25,2,42,16,66,3,2);
            p.Box(Ink.Steel,-25,-34,-18,6,8,16,2,1);
            p.Box(Ink.Steel,-25,-34,26,6,8,16,2,1);
            Vector3[] rim = Part.Circle(V(0,0,-34),Vector3.forward,26,32);
            void Ring(Ink ink, float rad, float z){ var n=Part.Circle(V(0,0,z),Vector3.forward,rad,32); p.Band(ink,rim,n); rim=n; }
            Ring(Ink.Lens,27,-35);
            Ring(pal.body,32,-35);
            Ring(pal.shell,35,-24);
            Ring(pal.body,32,-10);
            Ring(pal.trim,32,26);
            Ring(pal.body,38,40);
            Ring(pal.shell,39,58);
            Ring(pal.body,38,68);
            Ring(Ink.Void,32,68);
            Ring(Ink.Lens,30,64);
            Ring(Ink.Void,28,12);
            Ring(Ink.Gasket,26,-34);
            // 顶部导光光纤与风偏旋钮
            p.Box(pal.body,0,34,12,12,8,54,2,1);
            p.Box(pal.accent,0,39,12,5,4,46,1.5f,1);
            p.Rod(Ink.Steel,V(31,0,10),V(39,0,10),7.5f,10);
            p.Rod(Ink.Gasket,V(0,31,-14),V(0,39,-14),7f,10);
        }

        Transform Bake(Part part, Transform parent, string label, Material surface = null)
        {
            return Attach(BakeMesh(part, label), parent, label, surface == null ? metal : surface);
        }

        static Transform Attach(Mesh mesh, Transform parent, string label, Material surface)
        {
            Transform child = Node(parent,label);
            child.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = surface;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            return child;
        }

        // Flat faces share indices within a planar cap only. Compute unit normals before
        // converting to metres, so tiny lettering and fasteners don't lose their normals.
        sealed class Part
        {
            public readonly List<Vector3> vertices, normals;
            public readonly List<Vector2> uv;
            public readonly List<int> indices;

            public Part(int capacity = 1024)
            {
                vertices = new List<Vector3>(capacity);
                normals = new List<Vector3>(capacity);
                uv = new List<Vector2>(capacity);
                indices = new List<int>(capacity * 2);
            }

            void Point(Vector3 p, Ink color, Vector3 normal)
            {
                vertices.Add(p * Mm);
                normals.Add(normal);
                uv.Add(new Vector2(((int)color + .5f) / 32f, .5f));
            }

            void Triangle(int a, int b, int c)
            {
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }

            public void Face(Ink color, Vector3 a, Vector3 b, Vector3 c, Vector3? d = null)
            {
                int k = vertices.Count;
                Vector3 n = Vector3.Cross(b-a,c-a);
                if (d.HasValue) n += Vector3.Cross(c-a,d.Value-a);
                n = n.normalized;
                Point(a,color,n); Point(b,color,n); Point(c,color,n);
                Triangle(k,k+1,k+2);
                if (d.HasValue)
                {
                    Point(d.Value,color,n);
                    Triangle(k,k+2,k+3);
                }
            }

            // 独立顶点索引 + 解析平滑法线：100% 兼容 GunFinish.Remap 逐面 UV 映射，同时获得真正顺滑的 PBR 高光过渡。
            public void SmoothQuad(Ink color, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                                   Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
            {
                int k = vertices.Count;
                Point(a, color, na.normalized);
                Point(b, color, nb.normalized);
                Point(c, color, nc.normalized);
                Point(d, color, nd.normalized);
                Triangle(k, k + 1, k + 2);
                Triangle(k, k + 2, k + 3);
            }

            public void SmoothBand(Ink color, Vector3[] a, Vector3[] b, Vector3[] na, Vector3[] nb)
            {
                for (int i = 0; i < a.Length; i++)
                {
                    int j = (i + 1) % a.Length;
                    SmoothQuad(color, a[i], a[j], b[j], b[i], na[i], na[j], nb[j], nb[i]);
                }
            }

            public void SmoothLoft(Ink color, Vector3[][] rings, Vector3[][] ringNormals = null, bool closedCaps = true)
            {
                int count = rings.Length;
                if (count < 2) return;
                if (ringNormals == null)
                {
                    ringNormals = new Vector3[count][];
                    for (int r = 0; r < count; r++)
                    {
                        var ring = rings[r];
                        var norms = new Vector3[ring.Length];
                        Vector3 center = Vector3.zero;
                        for (int i = 0; i < ring.Length; i++) center += ring[i];
                        center *= 1f / ring.Length;
                        Vector3 axis = r == 0 ? (rings[1][0] - ring[0])
                            : r == count - 1 ? (rings[r][0] - rings[r - 1][0])
                            : (rings[r + 1][0] - rings[r - 1][0]);
                        Vector3 prevC = Vector3.zero, nextC = Vector3.zero;
                        for (int i = 0; i < ring.Length; i++)
                        {
                            prevC += rings[Mathf.Max(0, r - 1)][i];
                            nextC += rings[Mathf.Min(count - 1, r + 1)][i];
                        }
                        axis = (nextC - prevC) * (1f / ring.Length);
                        if (axis.sqrMagnitude < 1e-6f) axis = Vector3.forward;
                        axis.Normalize();
                        for (int i = 0; i < ring.Length; i++)
                        {
                            Vector3 d = ring[i] - center;
                            Vector3 rad = d - axis * Vector3.Dot(d, axis);
                            norms[i] = rad.sqrMagnitude > 1e-6f ? rad.normalized : axis;
                        }
                        ringNormals[r] = norms;
                    }
                }
                if (closedCaps) Cap(color, rings[0], true);
                for (int r = 1; r < count; r++)
                    SmoothBand(color, rings[r - 1], rings[r], ringNormals[r - 1], ringNormals[r]);
                if (closedCaps) Cap(color, rings[count - 1], false);
            }

            // 平滑旋转体（手雷卵体、狙击镜钟罩、消音器端盖等）
            public void SmoothLathe(Ink color, Vector3 origin, Vector3 axis, int sides,
                                    params (float along, float radius)[] profile)
            {
                axis = axis.normalized;
                Vector3 guide = Mathf.Abs(axis.y) < .92f ? Vector3.up : Vector3.forward;
                Vector3 u = Vector3.Cross(guide, axis).normalized;
                Vector3 v = Vector3.Cross(axis, u).normalized;
                int rows = profile.Length;
                var rings = new Vector3[rows][];
                var norms = new Vector3[rows][];
                for (int r = 0; r < rows; r++)
                {
                    float y = profile[r].along, rad = Mathf.Max(.05f, profile[r].radius);
                    float y0 = profile[Mathf.Max(0, r - 1)].along, r0 = profile[Mathf.Max(0, r - 1)].radius;
                    float y1 = profile[Mathf.Min(rows - 1, r + 1)].along, r1 = profile[Mathf.Min(rows - 1, r + 1)].radius;
                    float dy = y1 - y0, dr = r1 - r0;
                    float len = Mathf.Sqrt(dy * dy + dr * dr);
                    float nr = len > 1e-5f ? dy / len : 1f;
                    float na = len > 1e-5f ? -dr / len : 0f;
                    rings[r] = new Vector3[sides];
                    norms[r] = new Vector3[sides];
                    for (int i = 0; i < sides; i++)
                    {
                        float a = i * 2f * Mathf.PI / sides;
                        Vector3 radial = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                        rings[r][i] = origin + axis * y + radial * rad;
                        norms[r][i] = (radial * nr + axis * na).normalized;
                    }
                }
                SmoothLoft(color, rings, norms, true);
            }

            // 平滑环体（手雷拉环、护圈、光学镜环）
            public void SmoothTorus(Ink color, Vector3 center, Vector3 normal, float majorR, float minorR,
                                    int majorSegs = 20, int minorSegs = 8)
            {
                normal = normal.normalized;
                Vector3 guide = Mathf.Abs(normal.y) < .92f ? Vector3.up : Vector3.forward;
                Vector3 u = Vector3.Cross(guide, normal).normalized;
                Vector3 v = Vector3.Cross(normal, u).normalized;
                var rings = new Vector3[majorSegs][];
                var norms = new Vector3[majorSegs][];
                for (int i = 0; i < majorSegs; i++)
                {
                    float a = i * 2f * Mathf.PI / majorSegs;
                    Vector3 dir = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    Vector3 c = center + dir * majorR;
                    rings[i] = new Vector3[minorSegs];
                    norms[i] = new Vector3[minorSegs];
                    for (int j = 0; j < minorSegs; j++)
                    {
                        float b = j * 2f * Mathf.PI / minorSegs;
                        Vector3 n = (dir * Mathf.Cos(b) + normal * Mathf.Sin(b)).normalized;
                        rings[i][j] = c + n * minorR;
                        norms[i][j] = n;
                    }
                }
                for (int i = 0; i < majorSegs; i++)
                    SmoothBand(color, rings[i], rings[(i + 1) % majorSegs], norms[i], norms[(i + 1) % majorSegs]);
            }

            // 带平滑 CNC 倒角法线的工业盒体（8 边形截面自动对斜角高光做平滑插值）
            public void BevelBox(Ink color, float x, float y, float z, float w, float h, float length,
                                 float bevel, float end = 0f)
            {
                bevel = Mathf.Max(Mathf.Min(bevel, Mathf.Min(w, h) * .42f), Mathf.Min(w, h) * .06f);
                float e = end > 0f ? Mathf.Min(end, .42f * Mathf.Min(w, Mathf.Min(h, length))) : Mathf.Min(bevel * .72f, length * .22f);
                float l = z - length * .5f, r = z + length * .5f;
                Vector3[] s0 = Section(x, y, l, w - 2f * e, h - 2f * e, bevel * .68f);
                Vector3[] s1 = Section(x, y, l + e, w, h, bevel);
                Vector3[] s2 = Section(x, y, r - e, w, h, bevel);
                Vector3[] s3 = Section(x, y, r, w - 2f * e, h - 2f * e, bevel * .68f);
                Vector3[] nMid = BevelNormals(0f);
                Vector3[] nBack = BevelNormals(-0.55f);
                Vector3[] nFront = BevelNormals(0.55f);
                Cap(color, s0, true);
                SmoothBand(color, s0, s1, nBack, nMid);
                SmoothBand(color, s1, s2, nMid, nMid);
                SmoothBand(color, s2, s3, nMid, nFront);
                Cap(color, s3, false);
            }

            static Vector3[] BevelNormals(float zTilt)
            {
                // Section(8): 0-1 bottom, 2-3 right, 4-5 top, 6-7 left
                Vector3[] baseN = {
                    V(-.38f,-.92f,zTilt), V(.38f,-.92f,zTilt),
                    V(.92f,-.38f,zTilt), V(.92f,.38f,zTilt),
                    V(.38f,.92f,zTilt), V(-.38f,.92f,zTilt),
                    V(-.92f,.38f,zTilt), V(-.92f,-.38f,zTilt)
                };
                for (int i = 0; i < baseN.Length; i++) baseN[i].Normalize();
                return baseN;
            }

            public void Band(Ink color, Vector3[] a, Vector3[] b)
            {
                for (int i = 0; i < a.Length; i++)
                {
                    int j = (i + 1) % a.Length;
                    Face(color, a[i], a[j], b[j], b[i]);
                }
            }

            public void Cap(Ink color, Vector3[] ring, bool back)
            {
                int k = vertices.Count;
                Vector3 n = Vector3.Cross(ring[1]-ring[0], ring[2]-ring[0]).normalized * (back ? -1f : 1f);
                for (int i = 0; i < ring.Length; ++i) Point(ring[i], color, n);
                for (int i = 2; i < ring.Length; ++i)
                    Triangle(k, k + (back ? i : i-1), k + (back ? i-1 : i));
            }

            public void Loft(Ink color, params Vector3[][] rings)
            {
                Cap(color, rings[0], true);
                for (int i = 1; i < rings.Length; ++i) Band(color, rings[i - 1], rings[i]);
                Cap(color, rings[rings.Length - 1], false);
            }

            public static Vector3[] Section(float x, float y, float z, float w, float h, float bevel)
            {
                float l = x - w * .5f, r = x + w * .5f, b = y - h * .5f, t = y + h * .5f;
                float e = Mathf.Min(bevel, Mathf.Min(w, h) * .46f);
                if (e <= 0) return new[] { V(l,b,z), V(r,b,z), V(r,t,z), V(l,t,z) };
                return new[] { V(l+e,b,z), V(r-e,b,z), V(r,b+e,z), V(r,t-e,z),
                               V(r-e,t,z), V(l+e,t,z), V(l,t-e,z), V(l,b+e,z) };
            }

            public void Box(Ink color, float x, float y, float z, float w, float h, float length,
                            float bevel = 0, float end = 0)
            {
                // 当零件具备倒角时自动启用平滑 CNC 倒角法线，消除硬边方块堆砌感。
                if (bevel >= .8f && Mathf.Min(w, h) >= 3f && length >= 3f)
                {
                    BevelBox(color, x, y, z, w, h, length, bevel, end);
                    return;
                }
                float l = z - length * .5f, r = z + length * .5f;
                if (end <= 0)
                {
                    Loft(color, Section(x,y,l,w,h,bevel), Section(x,y,r,w,h,bevel));
                    return;
                }
                float e = Mathf.Min(end, .44f * Mathf.Min(w, Mathf.Min(h, length)));
                Loft(color, Section(x,y,l,w-2*e,h-2*e,bevel*.72f), Section(x,y,l+e,w,h,bevel),
                            Section(x,y,r-e,w,h,bevel), Section(x,y,r,w-2*e,h-2*e,bevel*.72f));
            }

            // Side profiles use pairs of (z,y), ordered counterclockwise in that plane.
            public void Side(Ink color, float x, float width, params float[] zy)
            {
                int count = zy.Length / 2;
                var a = new Vector3[count];
                var b = new Vector3[count];
                for (int i = 0; i < count; ++i)
                {
                    a[i] = V(x + width * .5f, zy[2*i+1], zy[2*i]);
                    b[i] = V(x - width * .5f, zy[2*i+1], zy[2*i]);
                }
                Loft(color, a, b);
            }

            public void Stripe(Ink color, float x, float y, float z,
                               float depth, float h, float w, float rake)
            {
                Side(color, x, depth, z-w*.5f-rake*.5f,y-h*.5f, z+w*.5f-rake*.5f,y-h*.5f,
                                      z+w*.5f+rake*.5f,y+h*.5f, z-w*.5f+rake*.5f,y+h*.5f);
            }

            public static Vector3[] Circle(Vector3 center, Vector3 axis, float radius,
                                           int n, float oval = 1f, float phase = 0f)
            {
                Vector3 guide = Mathf.Abs(axis.y) < .92f ? Vector3.up : Vector3.forward;
                Vector3 u = Vector3.Cross(guide, axis).normalized;
                Vector3 v = Vector3.Cross(axis, u).normalized;
                var ring = new Vector3[n];
                for (int i = 0; i < n; ++i)
                {
                    float a = (i + phase) * 2f * Mathf.PI / n;
                    ring[i] = center + (u * Mathf.Cos(a) + v * (Mathf.Sin(a) * oval)) * radius;
                }
                return ring;
            }

            public void Rod(Ink color, Vector3 a, Vector3 b, float radius, int n = 10,
                            float tip = -1f, float oval = 1f)
            {
                Vector3 axis = (b - a).normalized;
                float r2 = tip > 0 ? tip : radius;
                var ra = Circle(a, axis, radius, n, oval, .5f);
                var rb = Circle(b, axis, r2, n, oval, .5f);
                if (n >= 8)
                {
                    var na = new Vector3[n];
                    var nb = new Vector3[n];
                    for (int i = 0; i < n; i++)
                    {
                        Vector3 d = (ra[i] - a).normalized;
                        na[i] = nb[i] = d;
                    }
                    SmoothLoft(color, new[] { ra, rb }, new[] { na, nb }, true);
                }
                else
                {
                    Loft(color, ra, rb);
                }
            }

            public void Barrel(Ink color, float y, float start, float end, float radius, int sides = 12)
                => Rod(color, V(0,y,start), V(0,y,end), radius, sides);

            public void Fastener(float x, float y, float z, float r)
            {
                float s = Mathf.Sign(x);
                Rod(Ink.Gasket, V(x-s,y,z), V(x+s*.7f,y,z), r, 10);
                Rod(Ink.Steel, V(x+s*.68f,y,z), V(x+s*1.15f,y,z), r*.73f, 6);
                Rod(Ink.Void, V(x+s*1.12f,y,z), V(x+s*1.4f,y,z), r*.34f, 6);
            }

            // Inlaid segmented type, no font dependency. On the left flank, the eye looks along +X and right is -Z.
            public void Number(int value, Vector3 center, float h, Ink color, bool flank)
            {
                const int mask0 = 63, mask1 = 6, mask2 = 91, mask4 = 102, mask5 = 109, mask9 = 111;
                for (int index = 0; index < 2; index++)
                {
                    int digit = index == 0 ? value / 10 : value % 10;
                    int bits = digit == 0 ? mask0 : digit == 1 ? mask1 : digit == 2 ? mask2 :
                               digit == 4 ? mask4 : digit == 5 ? mask5 : mask9;
                    for (int k = 0; k < 7; ++k)
                    {
                        if ((bits & (1 << k)) == 0) continue;
                        bool flat = k == 0 || k == 3 || k == 6;
                        float u = (index - .5f) * .78f + (flat ? 0f : k < 3 ? .25f : -.25f);
                        float v = k == 6 ? 0f : k == 0 ? .44f : k == 3 ? -.44f : k == 1 || k == 5 ? .22f : -.22f;
                        float w = (flat ? .36f : .13f) * h, height = (flat ? .12f : .355f) * h;
                        Vector3 p = center + V(flank ? 0 : u*h, v*h, flank ? -u*h : 0);
                        // Print one outward face. Back walls and micro-bevels alias during motion.
                        Vector3 right = flank ? V(0,0,-w*.5f) : V(w*.5f,0,0);
                        Vector3 top = V(0,height*.5f,0);
                        p += flank ? V(-.31f,0,0) : V(0,0,-.31f);
                        Face(color,p-right-top,p-right+top,p+right+top,p+right-top);
                    }
                }
            }
        }

        Rig BuildGun(int weapon)
        {
            bool scatter = weapon == 1;
            string name = weapon == 2 ? "VX-45" : weapon == 3 ? "MR-12" : weapon == 4 ? "SR-9" : weapon == 5 ? "P-19" : weapon == 6 ? "BF-1" : weapon == 7 ? "HE-1" : scatter ? "Aster 12" : "Kite 09";
            var gun = new Rig { root = Node(mount,name) };
            if (weapon == 5) return BuildPistol(gun);
            if (weapon == 6) return BuildButterfly(gun);
            if (weapon == 7) return BuildGrenade(gun);
            var frame = new Part(weapon == 2 ? 9300 : 18000);
            Vector3 port;
            if (weapon == 2)
            {
                gun.hip = M(146,-77,374);
                gun.angles = V(-4.6f,-15.4f,-8.5f);
                gun.eye = 289;
                gun.rate = 41;
                gun.kick = .75f;
                gun.flame = .87f;
                gun.magSocket = M(0,-98,74);
                gun.magGrip = M(-2,-86,28);
                gun.support = M(0,-79,172);
                port = M(0,-66,317);
                Compact(frame);
                gun.magazine = ArcMagazine(gun.root);
                gun.bolt = SideBolt(gun.root,true);
            }
            else if (weapon == 3 || weapon == 4)
            {
                bool sniper = weapon == 4;
                gun.isSniper = sniper;
                gun.hip = sniper ? M(176,-112,396) : M(171,-108,390);
                gun.angles = sniper ? V(-2.2f,-9.8f,-2.0f) : V(-2.5f,-10.2f,-2.4f);
                gun.eye = sniper ? 392 : 380;
                gun.rate = sniper ? 20 : 27;
                gun.kick = sniper ? 1.48f : 1.18f;
                gun.flame = sniper ? 1.12f : .36f;
                gun.magSocket = M(0,-116-Riser,102);
                gun.magGrip = M(0,-67,5);
                gun.support = M(0,-100-Riser,sniper ? 326 : 312);
                gun.wrist -= M(0,Riser,0);
                port = M(0,-87-Riser,sniper ? 885 : 727);
                if (sniper)
                {
                    gun.boltHome = M(0,-85-Riser,0);
                    SniperChassis(frame);
                    gun.magazine = SniperMagazine(gun.root);
                    gun.bolt = SniperBolt(gun.root);
                }
                else
                {
                    Precision(frame);
                    gun.magazine = MatchMagazine(gun.root);
                    gun.bolt = SideBolt(gun.root,false);
                }
            }
            else
            {
                gun.hip = scatter ? M(163,-101,368) : M(154,-96,349);
                gun.angles = V(-3.4f,-10.6f,-5.5f);
                gun.eye = scatter ? 355 : 331;
                gun.rate = scatter ? 24 : 32;
                gun.kick = scatter ? 1.2f : 1f;
                gun.flame = 1f;
                gun.magSocket = M(0,-105,scatter ? 105 : 99);
                gun.magGrip = scatter ? M(-14,-71,13) : M(0,-89,13);
                gun.support = M(0,scatter ? -98 : -86,scatter ? 267 : 261);
                port = M(0,-76,scatter ? 444 : 524);
                Receiver(frame,scatter);
                if (scatter) Scattergun(frame,gun);
                else Carbine(frame);
                if (scatter)
                {
                    var slideMesh = rigs[0].bolt.GetComponent<MeshFilter>().sharedMesh;
                    gun.bolt = Attach(slideMesh,gun.root,"Reciprocating latch",alloy);
                }
                else gun.bolt = Latch(gun.root);
                gun.magazine = Magazine(gun.root,scatter);
            }
            var grip = new Part(1800);
            AddGlove(grip,false);
            if (weapon == 3 || weapon == 4)
            {
                LowerAction(frame);
                LowerAction(grip);
            }
            Bake(frame,gun.root,"Receiver");
            var pal = OpticPaletteOf(weapon);
            gun.opticModels = new Transform[5];
            var defOptic = new Part(3600);
            if (weapon == 2) CompactSight(defOptic);
            else if (weapon == 3) Scope(defOptic, pal);
            else if (weapon == 4) SniperScope(defOptic, pal);
            else Optic(defOptic, scatter);
            gun.opticModels[0] = Bake(defOptic, gun.root, "Optic / Default");
            for (int oi = 0; oi < 4; oi++)
            {
                var cp = new Part(oi < 2 ? 3200 : 5200);
                if (oi == 0) Holo1xOptic(cp, pal);
                else if (oi == 1) Tactical2xOptic(cp, pal);
                else if (oi == 2) { Scope(cp, pal); cp.Box(pal.accent,0,46,16,14,10,14,2,1); cp.Box(Ink.Steel,46,0,16,10,14,14,2,1); }
                else SniperScope(cp, pal);
                var opt = Bake(cp, gun.root, "Optic / Custom " + (oi + 1));
                opt.gameObject.SetActive(false);
                gun.opticModels[oi + 1] = opt;
            }
            gun.activeOptic = 0;
            gun.gripHand = Bake(grip,gun.root,"Right / trigger hand",fabric);
            gun.muzzle = Node(gun.root,"Port");
            gun.muzzle.localPosition = port;
            if (weapon < 2) gun.flash = BuildFlash(gun.muzzle,scatter);
            else
            {
                var jet = rigs[0].flash.GetComponent<MeshFilter>().sharedMesh;
                gun.flash = Attach(jet,gun.muzzle,"Gas / release",flameInk);
                gun.flash.gameObject.SetActive(false);
            }
            gun.dot = Reticle(gun.root,weapon);
            return gun;
        }

        // SR-9 独立栓动狙击枪底盘：镂空重托+可调腮托、厚重机匣+长皮卡汀尼导轨、通风护木+折叠两脚架、凹槽重管+三室制退器。
        static void SniperChassis(Part p)
        {
            TriggerGroup(p);
            // 1. 重型镂空枪托与可调腮托（z ∈ [-275, -145]）
            p.Box(Ink.Basalt,0,-102,-206,52,62,126,9,4);
            p.Box(Ink.Navy,0,-96,-206,56,48,118,8,3);
            p.Box(Ink.Blue,0,-108,-206,46,24,110,6,2);
            p.Box(Ink.Void,0,-108,-208,58,18,62,4,1);
            p.Box(Ink.Gasket,0,-106,-270,58,74,14,10,3);
            p.Box(Ink.Navy,0,-106,-262,56,68,8,8,2);
            p.Box(Ink.Steel,0,-142,-234,20,26,22,4,1);
            p.Rod(Ink.Steel,V(0,-152,-234),V(0,-166,-234),6,8);
            p.Rod(Ink.Gasket,V(0,-164,-234),V(0,-172,-234),10,10,8);
            // 可调抬高式腮托
            p.Box(Ink.Navy,0,-69,-197,46,24,72,7,2);
            p.Box(Ink.Gasket,0,-58,-197,48,10,70,4,2);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Cream,s*24,-69,-197,4,14,62,1.5f,1);
                p.Box(Ink.Orange,s*26.3f,-69,-184,1.2f,6,14);
                p.Fastener(s*25,-71,-214,4.2f);
            }

            // 2. 厚重机匣、右侧拉栓槽与左侧番号（z ∈ [-145, +155]）
            p.Box(Ink.Basalt,0,-90,-2,68,70,308,11,5);
            p.Box(Ink.Navy,0,-77,1,72,46,294,9,4);
            p.Box(Ink.Blue,0,-66,1,74,26,286,7,3);
            p.Box(Ink.Cream,0,-61,-42,76,12,186,3,2);
            p.Box(Ink.Cream,0,-61,108,76,12,86,3,2);
            p.Box(Ink.Void,0,-85,-149,60,48,10,8,2);
            p.Box(Ink.Navy,0,-85,-154,54,42,8,7,2);
            p.Number(9,V(0,-84,-158.6f),12,Ink.Cream,false);
            p.Box(Ink.Orange,0,-96,-158.7f,16,2,1);
            // 弹匣井
            p.Box(Ink.Navy,0,-118,102,72,50,108,6,3);
            p.Box(Ink.Gasket,0,-140,102,76,16,112,3,2);
            p.Box(Ink.Orange,0,-137,102,77,5,104,1);
            // 右侧（+X）清晰拉栓滑动导槽与抛壳窗
            p.Box(Ink.Void,33.5f,-85,12,8,22,128,3,1);
            p.Box(Ink.Void,34.5f,-85,-32,8,16,42,2,1);
            p.Box(Ink.Steel,35,-96,12,4,5,128,1);
            for (int s = -1; s <= 1; s += 2)
            {
                if (s < 0)
                {
                    p.Box(Ink.Void,-34,-86,0,8,18,154,3,1);
                    p.Number(9,V(-38.6f,-61,-96),11,Ink.Gasket,true);
                }
                p.Side(Ink.Blue,s*34,6,-132,-112,-72,-112,-58,-96,-74,-76,-132,-76);
                p.Side(Ink.Navy,s*35,4,48,-126,134,-126,146,-102,66,-102);
                p.Stripe(Ink.Orange,s*38,-62,-56,1.6f,10,6,6);
                p.Stripe(Ink.Orange,s*38,-62,-68,1.6f,10,6,6);
                p.Fastener(s*37,-98,-118,4.8f);
                p.Fastener(s*37,-89,128,4.8f);
            }

            // 3. 贯通式长皮卡汀尼导轨（z ∈ [-130, +468]）
            p.Box(Ink.Basalt,0,-52,169,36,8,598,2);
            for (int i = 0; i < 32; ++i)
                p.Box(Ink.Steel,0,-47,-121+i*18.8f,38,6,10,1.2f,1);

            // 4. 通风八角重型护木（z ∈ [155, 480]）
            p.Box(Ink.Basalt,0,-88,318,62,64,324,11,4);
            p.Box(Ink.Navy,0,-89,318,68,58,316,12,4);
            p.Box(Ink.Blue,0,-65,318,52,22,312,6,3);
            p.Box(Ink.Gasket,0,-116,318,54,14,306,4,2);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Cream,s*33,-71,318,7,14,296,2.5f,1);
                p.Box(Ink.Cream,s*33,-104,318,7,12,286,2.5f,1);
                for (int i = 0; i < 6; ++i)
                {
                    float z = 196+i*48;
                    p.Stripe(Ink.Void,s*34.5f,-88,z,4,18,22,12);
                    p.Stripe(Ink.Steel,s*35.5f,-88,z+14,2,18,5,10);
                }
                p.Fastener(s*35,-71,180,3.8f);
                p.Fastener(s*35,-71,458,3.8f);
            }
            p.Box(Ink.Orange,0,-89,472,72,62,18,12,2);
            p.Box(Ink.Navy,0,-89,486,64,58,14,11,2);

            // 向前折叠双腿两脚架（避开左手托握区 z = 326）
            p.Box(Ink.Basalt,0,-126,445,46,16,34,3,2);
            p.Box(Ink.Steel,0,-131,445,56,10,24,2,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Rod(Ink.Steel,V(s*24,-128,445),V(s*32,-122,526),5.5f,8);
                p.Rod(Ink.Gasket,V(s*29,-124,492),V(s*32,-122,582),8.2f,10);
                p.Rod(Ink.Nickel,V(s*29,-124,490),V(s*29.5f,-123.5f,499),9.2f,10);
                p.Rod(Ink.Nickel,V(s*32,-122,580),V(s*32,-122,587),9.4f,10);
                p.Rod(Ink.Void,V(s*32,-122,586),V(s*32,-122,602),9.8f,10,8.5f);
                p.Rod(Ink.Steel,V(s*19,-134,448),V(s*24,-130,486),2.6f,6);
            }

            // 5. 外露凹槽重枪管（z ∈ [480, 822]）
            p.Barrel(Ink.Basalt,-87,138,822,16,14);
            for (int i = 0; i < 6; ++i)
            {
                float a = i*Mathf.PI/3f;
                Vector3 off = V(Mathf.Cos(a)*15.6f,-87+Mathf.Sin(a)*15.6f,0);
                p.Rod(Ink.Steel,off+V(0,0,502),off+V(0,0,792),2.9f,6);
            }
            p.Barrel(Ink.Nickel,-87,642,654,19.2f,14);
            p.Barrel(Ink.Orange,-87,654,660,18.6f,14);
            p.Barrel(Ink.Steel,-87,794,818,19.5f,14);

            // 6. 大型三室斜掠制退器（z ∈ [814, 888]，平滑 CNC 倒角）
            p.BevelBox(Ink.Navy,0,-87,851,48,32,74,8.5f,4f);
            for (int i = 0; i < 3; ++i)
            {
                float z = 829+i*20;
                p.Box(Ink.Void,0,-87,z,50,15,11,1);
                p.Box(Ink.Void,0,-72,z,20,6,10,1);
                p.BevelBox(Ink.Steel,0,-87,z+10,49.5f,30.5f,4.5f,2.2f,1f);
            }
            p.BevelBox(Ink.Orange,0,-69.5f,851,14,3.8f,56,1.2f,.6f);
            p.SmoothLathe(Ink.Gasket,V(0,-87,882),Vector3.forward,18,(0f,16.5f),(8f,17.2f),(10f,15.2f));
        }

        // 高倍率战术狙击镜（SmoothLathe 平滑镜筒与扩口物镜遮光筒，光学中心 (0,0,z)，内腔通透半径 >= 32mm）
        static void SniperScope(Part p, OpticPalette pal)
        {
            Vector3[] rim = Part.Circle(V(0,0,-66),Vector3.forward,32,40);
            Vector3[] rimN = new Vector3[40];
            for (int i = 0; i < 40; i++) rimN[i] = (rim[i] - V(0,0,-66)).normalized;
            void Ring(Ink ink, float r, float z, float zTilt = 0f)
            {
                var next = Part.Circle(V(0,0,z),Vector3.forward,r,40);
                var nextN = new Vector3[40];
                for (int i = 0; i < 40; i++)
                {
                    Vector3 rad = (next[i] - V(0,0,z)).normalized;
                    nextN[i] = (rad + Vector3.forward * zTilt).normalized;
                }
                p.SmoothBand(ink,rim,next,rimN,nextN);
                rim = next;
                rimN = nextN;
            }
            // 尾部护目橡胶圈（平滑折叠褶皱）
            Ring(Ink.Void,33.5f,-65,-.2f);
            Ring(Ink.Gasket,38,-65,.1f);
            Ring(Ink.Gasket,40.2f,-59,0f);
            Ring(Ink.Void,37,-55,0f);
            Ring(Ink.Gasket,41.2f,-51,.1f);
            Ring(Ink.Gasket,39,-44,0f);
            // 目镜与快速变倍拨杆
            Ring(pal.body,44,-43,.15f);
            Ring(pal.shell,45,-36,0f);
            Ring(pal.body,47,-34,.1f);
            Ring(pal.trim,47,-18,0f);
            Ring(pal.accent,42,-15,-.25f);
            // 34mm 修长镜筒
            Ring(pal.body,38,-12,0f);
            Ring(pal.shell,38,84,0f);
            // 56mm 大口径平滑喇叭口物镜钟罩 + 遮光筒
            Ring(pal.body,43,98,.28f);
            Ring(pal.shell,48,112,.22f);
            Ring(pal.trim,51.5f,122,.12f);
            Ring(Ink.Steel,52.2f,128,0f);
            Ring(pal.accent,52.8f,132,0f);
            Ring(pal.body,52.2f,184,0f);
            Ring(Ink.Gasket,48,186,-.3f);
            Ring(Ink.Void,45,180,0f);
            Ring(Ink.Lens,44,122,0f);
            Ring(Ink.Glint,43,124,0f);
            Ring(Ink.Void,34,12,0f);
            Ring(Ink.Gasket,32,-66,0f);

            // 快速变倍拨杆（抛物拨片）
            p.Rod(Ink.Steel,V(31,32,-26),V(52,50,-26),4.2f,8);
            p.Rod(pal.accent,V(50,48,-26),V(56,54,-26),5.2f,8,4.2f);
            // 目镜刻度线
            for (int i = 0; i < 24; ++i)
            {
                float a = i*Mathf.PI/12;
                bool cardinal = i%6 == 0;
                Vector3 up = V(Mathf.Sin(a),Mathf.Cos(a),0);
                Vector3 right = V(up.y,-up.x,0) * (cardinal ? 1.4f : .65f);
                Vector3 pos = V(0,0,-44.2f) + up*43f;
                Vector3 low = pos - up*(cardinal ? 3.8f : 2f);
                p.Face(i == 0 ? pal.accent : cardinal ? pal.glow : Ink.Steel,
                       low-right,pos-right,pos+right,low+right);
            }
            // 双高刚性一体化镜环支架与水平仪
            p.Box(Ink.Basalt,0,-49,33,56,14,136,4,2);
            p.Box(Ink.Basalt,0,-49-Riser,33,50,13,128,3,2);
            p.Box(pal.trim,0,-52.5f-Riser,33,53,9,116,2,1);
            for (int i = 0; i < 2; ++i)
            {
                float z = -6+78*i;
                p.Box(pal.body,0,-43,z,64,15,28,3,2);
                p.Box(pal.trim,0,-49,z,70,13,32,2,1);
                p.Fastener(-35,-49,z,5);
                p.Box(pal.body,0,-49-Riser*.5f,z,42,Riser,22,3,1);
                p.Box(pal.shell,0,-49-Riser*.5f,z,46,Riser-13,24,4,1);
                p.Fastener(-23,-49-Riser*.5f,z,4);
                p.Box(i == 0 ? pal.accent : pal.glow,0,-48-Riser*.5f,z-12.5f,12,2.2f,1);
            }
            p.Box(Ink.Gasket,-28,-43,-6,12,6,18,1);
            p.Box(pal.glow,-29,-40,-6,8,2.2f,10);

            // 三向弹道调节塔（高仰角 / 左视差 / 右风偏）
            p.Rod(pal.body,V(0,36,30),V(0,48,30),17,14);
            p.Rod(Ink.Nickel,V(0,47,30),V(0,52,30),18.5f,14);
            p.Rod(pal.body,V(0,51,30),V(0,69,30),20,16);
            p.Rod(pal.trim,V(0,68,30),V(0,73,30),18,16,15);
            p.Box(pal.accent,0,60,9.5f,3.2f,10,2);

            p.Rod(pal.body,V(-36,0,30),V(-49,0,30),16,14);
            p.Rod(Ink.Nickel,V(-48,0,30),V(-53,0,30),17.5f,14);
            p.Rod(pal.body,V(-52,0,30),V(-66,0,30),18.5f,14);
            p.Rod(pal.accent,V(-65,0,30),V(-68,0,30),16,14,13);
            p.Box(pal.glow,-59,0,11.3f,8,2.2f,2);

            p.Rod(pal.body,V(36,0,30),V(49,0,30),16,14);
            p.Rod(Ink.Nickel,V(48,0,30),V(53,0,30),17.5f,14);
            p.Rod(pal.body,V(52,0,30),V(66,0,30),18.5f,14);
            p.Rod(pal.trim,V(65,0,30),V(69,0,30),16,14,13);
        }

        // SR-9 直插 5 发重狙弹匣
        Transform SniperMagazine(Transform parent)
        {
            var p = new Part(920);
            p.Box(Ink.Navy,0,-48,0,50,104,90,5,2);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Cream,s*25.2f,-50,0,3,68,72,1);
                p.Box(Ink.Steel,s*26.6f,-50,-16,2,58,8,1);
                p.Box(Ink.Steel,s*26.6f,-50,16,2,58,8,1);
                p.Box(Ink.Void,s*26.4f,-50,0,2,40,8,1);
            }
            p.Box(Ink.Orange,0,-96,2,56,14,96,3,1);
            p.Box(Ink.Gasket,0,-107,3,58,12,102,4,2);
            p.Box(Ink.Steel,0,1,0,44,14,84,3,1);
            p.Rod(Ink.Gold,V(0,8,-38),V(0,8,20),8.5f,10);
            p.Rod(Ink.Rust,V(0,8,20),V(0,8,44),7.5f,10,1.2f);
            return Bake(p,parent,"SR / 5-round box");
        }

        // 局部原点严格位于枪膛中心轴线 (0, -85-Riser, 0)，确保拉栓上抬 62° 绕真轴旋转不甩飞。
        Transform SniperBolt(Transform parent)
        {
            var p = new Part(560);
            p.Barrel(Ink.Nickel,0,-58,52,13.5f,14);
            for (int i = 0; i < 4; ++i)
            {
                float a = i*Mathf.PI*.5f;
                Vector3 off = V(Mathf.Cos(a)*13.2f,Mathf.Sin(a)*13.2f,0);
                p.Rod(Ink.Steel,off+V(0,0,-40),off+V(0,0,44),2.4f,6);
            }
            p.Barrel(Ink.Basalt,0,-72,-54,15.5f,12);
            p.Barrel(Ink.Red,0,-76,-71,6,8);
            // 向右后掠的折弯拉栓臂与泪滴形滚花战术握把
            p.Rod(Ink.Steel,V(12,0,-20),V(48,-6,-30),5.2f,8);
            p.Rod(Ink.Steel,V(45,-6,-29),V(68,-14,-42),5.8f,8);
            p.Rod(Ink.Basalt,V(64,-12,-40),V(82,-20,-48),12.5f,12,11);
            p.Rod(Ink.Orange,V(70,-15,-43),V(75,-17,-45),13.1f,12);
            p.Rod(Ink.Nickel,V(80,-19,-47),V(86,-22,-50),10.5f,12,6);
            Transform t = Bake(p,parent,"SR / bolt handle",alloy);
            t.localPosition = M(0,-85-Riser,0);
            return t;
        }

        // P-19 战术半自动手枪（索引 5）：一体化 CNC 倒角斜切套筒、人体工学多截面握把（海狸尾）、弧形护弓与三点夜光准星。
        Rig BuildPistol(Rig gun)
        {
            gun.isPistol = true;
            gun.hip = M(128, -96, 305);
            gun.angles = V(-3.2f, -9.5f, -4.2f);
            gun.eye = 252;
            gun.rate = 38;
            gun.kick = .68f;
            gun.flame = .52f;
            gun.magSocket = M(0, -118, -24);
            gun.magGrip = M(0, -68, -6);
            gun.support = M(0, -110, 40);
            gun.wrist = M(24, -172, -108);
            gun.boltHome = Vector3.zero;

            var frame = new Part(4800);
            // 聚合物下套身（CNC 平滑倒角防尘罩）
            frame.BevelBox(Ink.Navy, 0, -76, 18, 30.5f, 24, 156, 6.5f, 3.2f);
            frame.BevelBox(Ink.Basalt, 0, -83, 58, 28, 15, 80, 4.5f, 2.2f);
            // 海狸尾延伸护手（防止套筒咬手）
            Vector3[] bw0 = Part.Section(0, -76, -54, 28, 20, 6);
            Vector3[] bw1 = Part.Section(0, -72, -74, 22, 13, 5);
            Vector3[] bw2 = Part.Section(0, -70, -86, 15, 8, 3.5f);
            frame.SmoothLoft(Ink.Navy, new[] { bw0, bw1, bw2 });
            // 底部 3 槽皮卡汀尼战术导轨
            for (int i = 0; i < 3; i++)
                frame.BevelBox(Ink.Steel, 0, -92.5f, 44 + i * 16, 24, 4.5f, 8.5f, 1.2f, .8f);
            // 人体工学多截面握把（指槽弧度 +  palm swell）
            Vector3[] g0 = Part.Section(0, -86, -18, 29, 44, 7.5f);
            Vector3[] g1 = Part.Section(0, -108, -23, 30.5f, 44, 8.2f);
            Vector3[] g2 = Part.Section(0, -132, -29, 30, 43, 8f);
            Vector3[] g3 = Part.Section(0, -156, -34, 29, 42, 7.5f);
            Vector3[] g4 = Part.Section(0, -168, -36, 27, 40, 6.5f);
            frame.SmoothLoft(Ink.Basalt, new[] { g0, g1, g2, g3, g4 });
            // 握把侧防滑陶瓷贴片（平滑倒角）
            for (int s = -1; s <= 1; s += 2)
            {
                frame.BevelBox(Ink.Cream, s * 15.2f, -126, -28, 2.4f, 46, 24, 1.1f, .7f);
                frame.BevelBox(Ink.Gasket, s * 16.0f, -126, -28, 1.4f, 34, 16, .6f, .4f);
                frame.Fastener(s * 16f, -104, -32, 2.6f);
                frame.BevelBox(Ink.Orange, s * 15.6f, -73, 18, 2.0f, 4.8f, 30, .9f, .5f);
                // 分段式空仓挂机杆
                frame.BevelBox(Ink.Steel, s * 16.2f, -70, -18, 2.4f, 6, 18, 1.0f, .5f);
            }
            // 平滑弧形扳机护弓（多段扫掠）
            Vector3[] tg = {
                V(0, -88, 20), V(0, -102, 16), V(0, -109, 6), V(0, -109, -12), V(0, -102, -20)
            };
            for (int i = 0; i < tg.Length - 1; i++)
                frame.Rod(Ink.Basalt, tg[i], tg[i + 1], 4.2f, 10, 4.2f, 1.35f);
            // 弯曲安全扳机
            frame.Rod(Ink.Orange, V(0, -84, -4), V(0, -96, -8), 2.8f, 10, 2.4f);
            frame.Rod(Ink.Orange, V(0, -96, -8), V(0, -103, -6), 2.4f, 10, 1.8f);
            // 精密平滑枪管 + 内凹膛口冠面
            frame.SmoothLathe(Ink.Steel, V(0, -56, -24), Vector3.forward, 20,
                (0f, 7.2f), (124f, 7.4f), (130f, 8.2f), (134f, 7.8f), (135f, 5.2f));
            frame.Barrel(Ink.Void, -56, 106, 112, 5.1f, 16);
            // 后方击锤护罩与平滑圆帽
            frame.BevelBox(Ink.Gasket, 0, -64, -64, 21, 16, 14, 4.5f, 2f);
            Bake(frame, gun.root, "P-19 / frame");

            // 一体化 CNC 斜切倒角套筒（顶部圆弧倒角 + 前部削尖 + 前/后防滑拉槽 + 三点夜光准星）
            var slide = new Part(3200);
            Vector3[] slBack = Part.Section(0, -55, -62, 30.5f, 28, 7.2f);
            Vector3[] slMid = Part.Section(0, -55, 68, 30.5f, 28, 7.2f);
            Vector3[] slNose = Part.Section(0, -56, 105, 27.5f, 25.5f, 7.8f);
            slide.SmoothLoft(Ink.Navy, new[] { slBack, slMid, slNose });
            // 顶部双斜面减重脊盖
            slide.BevelBox(Ink.Blue, 0, -43.5f, 22, 24, 9, 158, 4.2f, 2.2f);
            slide.BevelBox(Ink.Cream, 0, -56, 62, 31.8f, 14, 54, 3.6f, 1.8f);
            // 右侧真实抛壳窗凹槽与镀镍枪机面
            slide.BevelBox(Ink.Void, 13.8f, -52, 8, 5, 13.5f, 34, 1.6f, .8f);
            slide.BevelBox(Ink.Nickel, 11.4f, -52, 8, 4.2f, 10.5f, 28, 1.4f, .7f);
            // 前/后防滑 CNC 斜向切削拉槽
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 6; i++)
                    slide.Stripe(Ink.Void, s * 15.6f, -55.5f, -50 + i * 7.2f, 1.8f, 15.5f, 2.8f, 4.2f);
                for (int i = 0; i < 4; i++)
                    slide.Stripe(Ink.Void, s * 15.2f, -55.5f, 66 + i * 7.2f, 1.6f, 13.5f, 2.6f, 3.6f);
            }
            // 前准星与 U 型后照门（三点夜光）
            slide.BevelBox(Ink.Basalt, 0, -37.5f, 94, 5.2f, 7.6f, 9, 1.5f, .8f);
            slide.Rod(Ink.Mint, V(0, -36.5f, 89.2f), V(0, -36.5f, 90.2f), 1.6f, 10);
            slide.BevelBox(Ink.Basalt, 0, -37.5f, -50, 22, 7.8f, 11, 1.8f, .9f);
            slide.Box(Ink.Void, 0, -36, -50, 6.8f, 7.6f, 12.5f, .6f);
            slide.Rod(Ink.Mint, V(-6.8f, -36.5f, -55.8f), V(-6.8f, -36.5f, -54.8f), 1.4f, 10);
            slide.Rod(Ink.Mint, V(6.8f, -36.5f, -55.8f), V(6.8f, -36.5f, -54.8f), 1.4f, 10);
            gun.bolt = Bake(slide, gun.root, "P-19 / slide", alloy);

            // 弹匣（平滑倒角底座）
            var mag = new Part(640);
            mag.BevelBox(Ink.Gasket, 0, -24, 0, 23, 76, 34, 4.5f, 2f);
            mag.BevelBox(Ink.Orange, 0, -60, 2, 26.5f, 8.5f, 41, 2.8f, 1.4f);
            mag.BevelBox(Ink.Steel, 0, 14, 0, 21, 8, 30, 2f, 1f);
            gun.magazine = Bake(mag, gun.root, "P-19 / magazine");
            gun.magazine.localPosition = gun.magSocket;

            var grip = new Part(1800);
            AddGlove(grip, false);
            gun.gripHand = Bake(grip, gun.root, "P-19 / grip hand", fabric);
            gun.muzzle = Node(gun.root, "Port");
            gun.muzzle.localPosition = M(0, -56, 112);
            var jet = rigs[0].flash.GetComponent<MeshFilter>().sharedMesh;
            gun.flash = Attach(jet, gun.muzzle, "Gas / release", flameInk);
            gun.flash.gameObject.SetActive(false);
            gun.dot = Node(gun.root, "NoDot");
            gun.dot.gameObject.SetActive(false);
            return gun;
        }

        // BF-1 现代战术蝴蝶刀（索引 6）：10 段平滑流线曲刃（镜面高光坡面）+ 一体 CNC 倒角钛合金镂空骨架双柄
        Rig BuildButterfly(Rig gun)
        {
            gun.isMelee = true;
            gun.hip = M(118, -126, 296);
            gun.angles = V(-16f, -34f, 38f);
            gun.eye = 296;
            gun.rate = 34;
            gun.kick = .55f;
            gun.flame = 0f;
            gun.wrist = M(20, -148, -76);

            // 10 段平滑曲刃（长度 126mm：z 20..146，优雅上扬叶尖 + 丝滑法线过渡）
            var blade = new Part(4200);
            blade.BevelBox(Ink.Steel, 0, 0, 14, 3.6f, 18.2f, 18, 1.0f, .6f);
            const int segs = 10;
            Vector3[] topL = new Vector3[segs + 1], topR = new Vector3[segs + 1];
            Vector3[] midL = new Vector3[segs + 1], midR = new Vector3[segs + 1];
            Vector3[] edgL = new Vector3[segs + 1], edgR = new Vector3[segs + 1];
            Vector3[] nTopL = new Vector3[segs + 1], nTopR = new Vector3[segs + 1];
            Vector3[] nMidL = new Vector3[segs + 1], nMidR = new Vector3[segs + 1];
            Vector3[] nEdgL = new Vector3[segs + 1], nEdgR = new Vector3[segs + 1];
            for (int i = 0; i <= segs; i++)
            {
                float u = i / (float)segs;
                float z = Mathf.Lerp(22f, 146f, u);
                // 优雅微弯战术曲刃曲线
                float spineY = 8.4f + Mathf.Sin(u * Mathf.PI) * 1.4f - Mathf.Pow(u, 2.2f) * 6.8f;
                float ridgeY = 1.6f + Mathf.Sin(u * Mathf.PI) * 1.3f - u * .1f;
                float edgeY = -8.6f + Mathf.Pow(u, 1.65f) * 10.2f;
                float taper = Mathf.Pow(1f - u, .62f);
                float halfBack = Mathf.Max(.14f, 1.50f * taper);
                float halfMid = Mathf.Max(.16f, 1.85f * taper);
                float halfEdge = Mathf.Max(.06f, .20f * taper);
                topL[i] = V(-halfBack, spineY, z); topR[i] = V(halfBack, spineY, z);
                midL[i] = V(-halfMid, ridgeY, z); midR[i] = V(halfMid, ridgeY, z);
                edgL[i] = V(-halfEdge, edgeY, z); edgR[i] = V(halfEdge, edgeY, z);
                // 解析平滑倾斜法线（让高光沿曲刃如流水般滚动）
                nTopR[i] = V(.92f, .34f, .14f * u).normalized; nTopL[i] = V(-.92f, .34f, .14f * u).normalized;
                nMidR[i] = V(.98f, -.08f, .16f * u).normalized; nMidL[i] = V(-.98f, -.08f, .16f * u).normalized;
                nEdgR[i] = V(.86f, -.48f, .18f * u).normalized; nEdgL[i] = V(-.86f, -.48f, .18f * u).normalized;
            }
            for (int i = 0; i < segs; i++)
            {
                // 右侧上/下镜面坡面
                blade.SmoothQuad(Ink.Steel, topR[i], topR[i + 1], midR[i + 1], midR[i],
                    nTopR[i], nTopR[i + 1], nMidR[i + 1], nMidR[i]);
                blade.SmoothQuad(i >= 5 ? Ink.White : Ink.Nickel, midR[i], midR[i + 1], edgR[i + 1], edgR[i],
                    nMidR[i], nMidR[i + 1], nEdgR[i + 1], nEdgR[i]);
                // 左侧上/下镜面坡面
                blade.SmoothQuad(Ink.Steel, midL[i], midL[i + 1], topL[i + 1], topL[i],
                    nMidL[i], nMidL[i + 1], nTopL[i + 1], nTopL[i]);
                blade.SmoothQuad(i >= 5 ? Ink.White : Ink.Nickel, edgL[i], edgL[i + 1], midL[i + 1], midL[i],
                    nEdgL[i], nEdgL[i + 1], nMidL[i + 1], nMidL[i]);
                // 刀背圆弧脊线
                blade.SmoothQuad(Ink.Nickel, topL[i], topR[i], topR[i + 1], topL[i + 1],
                    V(-.3f, .95f, 0), V(.3f, .95f, 0), V(.3f, .95f, 0), V(-.3f, .95f, 0));
            }
            // 细长弧面血槽（两侧）
            for (int s = -1; s <= 1; s += 2)
                blade.Rod(Ink.Void, V(s * 1.65f, 4.6f, 34f), V(s * 1.48f, 5.1f, 92f), .75f, 8, .55f);
            // 防夹手挡销与精密转轴销钉（SmoothTorus + SmoothRod）
            blade.Rod(Ink.Steel, V(-5.3f, 0f, 20f), V(5.3f, 0f, 20f), 1.35f, 12);
            void PivotPin(float y, Ink ringColor)
            {
                blade.Rod(Ink.Steel, V(-5.4f, y, 14), V(5.4f, y, 14), 2.5f, 16);
                blade.SmoothTorus(ringColor, V(-5.45f, y, 14), Vector3.right, 2.75f, .55f, 16, 8);
                blade.SmoothTorus(ringColor, V(5.45f, y, 14), Vector3.right, 2.75f, .55f, 16, 8);
                blade.Rod(Ink.Nickel, V(-6.1f, y, 14), V(-5.5f, y, 14), 1.75f, 10);
                blade.Rod(Ink.Nickel, V(5.5f, y, 14), V(6.1f, y, 14), 1.75f, 10);
            }
            PivotPin(7.2f, Ink.Cyan);
            PivotPin(-7.2f, Ink.Orange);
            Bake(blade, gun.root, "BF-1 / blade", alloy);

            var grip = new Part(1800);
            AddGlove(grip, false);
            gun.gripHand = Bake(grip, gun.root, "BF-1 / grip hand", fabric);

            // 一体成型流线 CNC 倒角钛合金骨架双柄（单柄宽 11mm、厚 9mm，内净宽 5.0mm 零穿模）
            Transform MakeHandle(string label, float offsetY, Ink shell, Ink accent, bool hasLatch)
            {
                Transform pivot = Node(gun.root, label);
                pivot.localPosition = M(0, offsetY, 14);
                var hp = new Part(1400);
                float outerDir = offsetY > 0 ? 1f : -1f;
                for (int s = -1; s <= 1; s += 2)
                {
                    float x = s * 3.6f;
                    // 流线收腰骨架侧片（SmoothLoft）
                    Vector3[] h0 = Part.Section(x, 0, 2, 2.3f, 8.8f, .9f);
                    Vector3[] h1 = Part.Section(x, 0, -28, 2.3f, 9.2f, 1.0f);
                    Vector3[] h2 = Part.Section(x, 0, -76, 2.4f, 9.8f, 1.05f);
                    Vector3[] h3 = Part.Section(x, 0, -118, 2.6f, 10.6f, 1.1f);
                    hp.SmoothLoft(Ink.Navy, new[] { h0, h1, h2, h3 });
                    hp.BevelBox(shell, x + s * .55f, 0, -58, 1.3f, 5.8f, 102, .5f, .4f);
                    hp.BevelBox(accent, x + s * 1.18f, 0, -94, .8f, 2.0f, 30, .3f, .2f);
                    // 4 枚斜向减重窗
                    for (int i = 0; i < 4; i++)
                        hp.Stripe(Ink.Void, x + s * .95f, 0, -22 - i * 19, 1.2f, 3.6f, 9.2f, 3.2f);
                    hp.Rod(Ink.Nickel, V(x - 1.1f, 0, -114), V(x + 1.1f, 0, -114), 1.4f, 10);
                }
                // 外脊窄梁与圆润尾端
                hp.BevelBox(Ink.Basalt, 0, outerDir * 3.9f, -58, 9.4f, 1.9f, 120, .8f, .6f);
                hp.BevelBox(accent, 0, outerDir * 4.95f, -88, 4.4f, .85f, 32, .3f, .2f);
                if (hasLatch)
                {
                    hp.Rod(Ink.Steel, V(-4.9f, 0, -116), V(4.9f, 0, -116), 1.4f, 12);
                    hp.BevelBox(Ink.Steel, 0, -outerDir * 3.0f, -120, 3.4f, 10.5f, 6.2f, 1.0f, .5f);
                    hp.SmoothLathe(Ink.Orange, V(0, -outerDir * 7.8f, -122), Vector3.back, 12,
                        (0f, 2.4f), (3.5f, 2.6f), (6f, 1.8f));
                }
                else
                {
                    hp.BevelBox(Ink.Steel, 0, -outerDir * 1.6f, -116, 5.2f, 3.2f, 5.0f, .9f, .5f);
                }
                Bake(hp, pivot, label + " mesh");
                return pivot;
            }
            gun.safeHandle = MakeHandle("SafeHandle", 7.2f, Ink.Cream, Ink.Cyan, false);
            gun.biteHandle = MakeHandle("BiteHandle", -7.2f, Ink.Blue, Ink.Orange, true);
            gun.bolt = Node(gun.root, "MeleeDummyBolt");
            gun.magazine = Node(gun.root, "MeleeDummyMag");
            gun.muzzle = Node(gun.root, "Tip");
            gun.muzzle.localPosition = M(0, 1.5f, 146);
            gun.flash = Node(gun.muzzle, "NoFlash");
            gun.flash.gameObject.SetActive(false);
            gun.dot = Node(gun.root, "NoDot");
            gun.dot.gameObject.SetActive(false);
            return gun;
        }

        // HE-1 战术破片手雷（索引 7）：24 段平滑卵形雷体（SmoothLathe）+ 立体破片带 + 弧形保险握片 + 20×8 段平滑金属拉环（SmoothTorus）
        Rig BuildGrenade(Rig gun)
        {
            gun.isGrenade = true;
            gun.hip = M(116, -118, 290);
            gun.angles = V(-8f, -22f, 14f);
            gun.eye = 280;
            gun.rate = 30;
            gun.kick = .35f;
            gun.flame = 0f;
            gun.wrist = M(22, -162, -78);

            var body = new Part(3800);
            // 24 段平滑旋转卵形破片雷体
            body.SmoothLathe(Ink.Basalt, Vector3.zero, Vector3.up, 24,
                (-54f, 8f), (-50f, 19f), (-42f, 28f), (-30f, 34f), (-16f, 37.5f),
                (0f, 38.2f), (16f, 36.2f), (30f, 29f), (40f, 20f), (46f, 14f));
            // 醒目高亮警示环与陶瓷涂装带（平滑嵌合雷体曲率）
            body.SmoothLathe(Ink.Orange, Vector3.zero, Vector3.up, 24,
                (-7f, 38.8f), (-4f, 39.2f), (2f, 39.2f), (5f, 38.6f));
            body.SmoothLathe(Ink.Cream, Vector3.zero, Vector3.up, 24,
                (11f, 37.6f), (15f, 37.0f), (19f, 35.8f));
            // 精密纵向防滑破片棱条（平滑圆柱嵌入）
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                Vector3 d = V(Mathf.Cos(a) * 35.2f, 0, Mathf.Sin(a) * 35.2f);
                body.Rod(Ink.Olive, d + V(0, -24, 0), d + V(0, 18, 0), 3.4f, 10, 3.0f);
            }
            // 顶部平滑阶梯金属引信座
            body.SmoothLathe(Ink.Steel, Vector3.zero, Vector3.up, 20,
                (44f, 14.5f), (50f, 15.2f), (58f, 14.5f), (62f, 12.2f));
            body.SmoothLathe(Ink.Basalt, Vector3.zero, Vector3.up, 18,
                (61f, 11.5f), (68f, 11.5f), (72f, 9.2f));
            // 贴合雷体曲率的弧形安全保险握片（Spoon）
            Vector3[] sp = {
                V(0, 69, -4), V(0, 66, -24), V(0, 52, -36),
                V(0, 30, -40), V(0, 4, -41.5f), V(0, -18, -39f)
            };
            for (int i = 0; i < sp.Length - 1; i++)
                body.Rod(Ink.Navy, sp[i], sp[i + 1], 4.2f, 10, 4.2f, 2.1f);
            body.BevelBox(Ink.Orange, 0, 40, -39.5f, 13.5f, 16, 2.4f, .8f, .5f);
            // 20x8 段平滑金属拉环（SmoothTorus）
            body.SmoothTorus(Ink.Nickel, V(17, 62, 4), V(0, 0, 1), 13.5f, 2.1f, 20, 8);
            body.Rod(Ink.Nickel, V(6, 62, 0), V(16, 62, 4), 2.1f, 10);
            Bake(body, gun.root, "HE-1 / grenade");

            var grip = new Part(1800);
            AddGlove(grip, false);
            gun.gripHand = Bake(grip, gun.root, "HE-1 / grip hand", fabric);
            gun.bolt = Node(gun.root, "GrenadeDummyBolt");
            gun.magazine = Node(gun.root, "GrenadeDummyMag");
            gun.muzzle = Node(gun.root, "ThrowOrigin");
            gun.muzzle.localPosition = M(0, 68, 20);
            gun.flash = Node(gun.muzzle, "NoFlash");
            gun.flash.gameObject.SetActive(false);
            gun.dot = Node(gun.root, "NoDot");
            gun.dot.gameObject.SetActive(false);
            return gun;
        }

        // VX-45. The slide, sight shoe and sight posts sit low on a single swept shell.
        static void Compact(Part p)
        {
            TriggerGroup(p);
            p.Box(Ink.Basalt,0,-76,-3,61,73,224,11,5);
            p.Box(Ink.Tide,0,-63,-8,68,55,211,12,5);
            p.Box(Ink.Jade,0,-50,-18,70,40,179,10,4);
            p.Box(Ink.Gasket,0,-32,-21,43,9,156,3,2);
            p.Box(Ink.Blue,0,-29,-73,30,6,46,2,1);
            p.Box(Ink.Gasket,0,-65,-114,60,61,19,11,3);
            p.Box(Ink.Jade,0,-65,-123,55,53,8,10,1);
            p.Box(Ink.Void,0,-61,-127,49,39,7,9,2);
            p.Box(Ink.Tide,0,-62,-130,41,32,5,6,1);
            p.Number(45,V(0,-60,-132.7f),13,Ink.Mint,false);
            p.Box(Ink.Orange,0,-73,-132.8f,13,1.9f,1);
            p.Box(Ink.Navy,0,-99,-130,42,33,45,7,3);
            p.Box(Ink.Gasket,0,-105,-155,44,32,12,6,2);
            // Twin telescoping rails and a diagonal lock, visible along the near shoulder.
            for (int s = -1; s <= 1; s += 2)
            {
                p.Rod(Ink.Steel,V(s*20,-93,-167),V(s*20,-93,-75),6,8);
                p.Box(Ink.Tide,s*21,-93,-160,15,20,25,4,2);
                p.Side(Ink.Jade,s*30,8,-107,-104,-51,-104,-33,-87,-97,-87);
                p.Stripe(Ink.Orange,s*34,-96,-77,1.5f,13,4,9);
                p.Fastener(s*34,-96,-94,4);
                p.Box(Ink.Void,s*33,-74,1,6,16,123,3,1);
                p.Box(Ink.Basalt,s*31,-95,1,6,16,67,2,1);
                p.Box(Ink.Mint,s*34.2f,-95,3,1.4f,2,47);
                p.Side(Ink.Mint,s*35,2,-96,-55,-54,-55,-45,-40,-96,-40);
                p.Fastener(s*35,-51,54,4.2f);
                for (int i = 0; i < 4; ++i)
                    p.Stripe(i == 0 ? Ink.Orange : Ink.Tide,s*35,-50,-31+i*15,1.6f,19,7,10);
            }
            p.Number(45,V(-36.15f,-47.4f,-73),10,Ink.Tide,true);
            p.Box(Ink.Gasket,0,-105,73,58,39,78,7,2);
            p.Box(Ink.Tide,0,-111,73,64,21,81,4,2);
            p.Box(Ink.Jade,0,-121,73,66,9,83,3,1);
            p.Box(Ink.Orange,-33,-110,56,8,9,18,2,1);
            // Short shroud with a vented, stepped muzzle jacket.
            p.Barrel(Ink.Basalt,-66,89,308,18);
            p.Box(Ink.Tide,0,-69,149,53,68,127,11,4);
            p.Box(Ink.Jade,0,-53,156,58,41,123,9,3);
            p.Box(Ink.Navy,0,-93,169,56,42,106,10,4);
            for (int i = 0; i < 5; i++)
            {
                p.Box(Ink.Steel,0,-33,112+i*19,25,5,12,1);
                p.Box(Ink.Gasket,0,-97,131+i*19,61,31,8,7,1);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Basalt,s*29,-51,151,2,11,98,1);
                p.Box(Ink.Cream,s*29.5f,-74,162,2.4f,8,86,1);
                for (int k = 0; k < 5; k++)
                    p.Stripe(Ink.Jade,s*30,-51,112+19*k,2,13,6,6);
            }
            p.Box(Ink.Jade,0,-67,221,63,62,19,12,2);
            p.Barrel(Ink.Navy,-66,229,245,27);
            p.Barrel(Ink.Orange,-66,240,248,27.7f);
            p.Barrel(Ink.Tide,-66,247,311,24,10);
            for (int i = 0; i < 3; i++) p.Barrel(i == 1 ? Ink.Nickel : Ink.Jade,-66,249+18*i,261+18*i,27,10);
            p.Barrel(Ink.Mint,-66,300,304,25,10);
            p.Barrel(Ink.Basalt,-66,309,317,25,10);
        }

        static void CompactSight(Part p)
        {
            Vector3[] WindowAt(float e,float z) => Part.Section(0,0,z,45+2*e,30+2*e,5+e*.60f);
            Vector3[] ring = WindowAt(0,-5);
            void Rim(Ink color,float e,float z)
            {
                Vector3[] next = WindowAt(e,z);
                p.Band(color,ring,next);
                ring = next;
            }
            Rim(Ink.Lens,.9f,-6);
            Rim(Ink.Basalt,3.4f,-6);
            Rim(Ink.Jade,5,-4);
            Rim(Ink.Jade,5,3);
            Rim(Ink.Tide,4,7);
            Rim(Ink.Navy,0,7);
            Rim(Ink.Gasket,0,-5);
            p.Box(Ink.Navy,0,-24,-1,51,15,69,4,2);
            p.Box(Ink.Gasket,0,-20.6f,0,58,10,30,3,1);
            p.Box(Ink.Tide,0,-23,-28,46,11,19,2,1);
            p.Box(Ink.Void,0,-23,-37,31,7,4,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Mint,s*9,-23,-39.3f,8,1.6f,.9f);
                p.Box(Ink.Tide,s*25,-14,0,10,18,21,3,1);
                p.Rod(Ink.Steel,V(s*25,-14,-10),V(s*25,-14,-11.3f),3.7f,8);
                p.Rod(Ink.Void,V(s*25,-14,-11.2f),V(s*25,-14,-11.8f),1.8f,6);
                p.Box(Ink.Mint,s*25,0,-6.3f,1.8f,1,.7f);
            }
            p.Box(Ink.Orange,-29,-22,1,8,8,22,2,1);
            p.Fastener(-33,-22,0,3);
        }

        Transform SideBolt(Transform parent,bool compact)
        {
            var p = new Part(420);
            if (compact)
            {
                p.Box(Ink.Steel,-35,-74,10,4,10,80,1.5f,1);
                p.Box(Ink.Tide,-40,-74,14,10,13,28,3,1);
                p.Box(Ink.Orange,-45,-74,14,4,12,18,1,1);
                for (int i = 0; i < 3; i++) p.Box(Ink.Gasket,-47,-74,9+i*5,1.2f,7,2);
            }
            else
            {
                p.Box(Ink.Basalt,-36.6f,-85,9,5,13,103,1.6f,1);
                p.Rod(Ink.Brass,V(-36,-85,3),V(-53,-85,-5),6,8);
                p.Rod(Ink.Basalt,V(-48,-85,-4),V(-60,-85,-10),10,10,11);
                p.Rod(Ink.Sand,V(-59,-85,-9.5f),V(-62,-85,-11),10,10,9);
                p.Rod(Ink.Walnut,V(-61,-85,-10.5f),V(-63,-85,-11.5f),6,8);
            }
            if (!compact) LowerAction(p);
            return Bake(p,parent,compact ? "VX / paddle" : "MR / charging stud",alloy);
        }

        Transform ArcMagazine(Transform parent)
        {
            var p = new Part(3600);
            // A circular centreline with radial end sections keeps the curved ribs parallel.
            Vector3[] Slice(float angle, float width, float depth, float x = 0, float rail = 0)
            {
                float s = Mathf.Sin(angle), c = Mathf.Cos(angle);
                Vector3 center = V(x,-185*s,185*(1-c));
                Vector3[] ring = Part.Section(0,rail,0,width,depth,Mathf.Min(5,width*.2f));
                for (int i = 0; i < ring.Length; i++)
                    ring[i] = center + V(ring[i].x,ring[i].y*s,ring[i].y*c);
                return ring;
            }
            void Bend(Ink color, float a, float b, int n, float width, float depth,
                      float x = 0, float z = 0)
            {
                var sections = new Vector3[n+1][];
                for (int i = 0; i <= n; ++i) sections[i] = Slice(a+(b-a)*i/n,width,depth,x,z);
                p.Loft(color,sections);
            }
            Bend(Ink.Basalt,0,1.13f,12,43,62);
            Bend(Ink.Tide,.135f,1.065f,10,46,60);
            for (int s = -1; s <= 1; s += 2)
            {
                Bend(Ink.Jade,.19f,1.03f,9,4,7,s*23,21);
                Bend(Ink.Jade,.19f,1.03f,9,4,7,s*23,-21);
                Bend(Ink.Void,.23f,.96f,9,3,15,s*23);
                for (int i = 0; i < 6; ++i)
                    Bend(i < 2 ? Ink.Orange : Ink.Mint,.28f+i*.109f,.315f+i*.109f,1,2,9,s*24.6f);
            }
            Bend(Ink.Orange,1.018f,1.078f,2,52,66);
            Bend(Ink.Gasket,1.078f,1.185f,2,54,72);
            Bend(Ink.Jade,1.185f,1.214f,1,53,68);
            p.Box(Ink.Steel,0,0,0,40,12,58,3,1);
            p.Rod(Ink.Gold,V(0,5,-20),V(0,5,17),7,10);
            return Bake(p,parent,"VX / curved magazine");
        }

        // Keep the optic and central ray at the origin while lowering the rest of the assembly.
        static void LowerAction(Part p)
        {
            Vector3 drop = M(0,Riser,0);
            for (int i = 0; i < p.vertices.Count; ++i) p.vertices[i] -= drop;
        }

        // MR-12. Bronze chassis with a suspended sand-coloured fore-end and a long, dark can.
        static void Precision(Part p)
        {
            TriggerGroup(p);
            p.Box(Ink.Basalt,0,-91.5f,-3,64,66,324,10.7f,5);
            p.Box(Ink.Walnut,0,-76.7f,0,67,42,304,9,4);
            p.Box(Ink.Sand,0,-67,1,71,26,298,7,3);
            p.Box(Ink.Olive,0,-87,-150,72,64,31,10,3);
            p.Box(Ink.Basalt,0,-84,-166,62,50,10,7,2);
            p.Box(Ink.Brass,0,-85,-172,49,39,9,6,2);
            p.Box(Ink.Walnut,0,-85,-176,42,31,5,5,1);
            p.Number(12,V(0,-83,-178.5f),12,Ink.Flax,false);
            p.Box(Ink.Orange,0,-94,-178.7f,14,2,1);
            p.Box(Ink.Walnut,0,-108.6f,-182,53,36,57,8,3);
            p.Box(Ink.Sand,0,-110,-211,55,35,16,9,2);
            p.Box(Ink.Basalt,0,-111,-220,49,32,9,6,2);
            p.Box(Ink.Brass,0,-118,104,71,49,111,6,3);
            p.Box(Ink.Walnut,0,-138,104,74,16,116,3,2);
            p.Box(Ink.Sand,0,-136,104,75,5,108,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Void,s*33,-85,3,8,18,150,3,1);
                p.Side(Ink.Brass,s*33,7, -133,-111,-76,-111,-63,-97,-78,-76,-133,-76);
                p.Side(Ink.Walnut,s*32,6,-69,-114,35,-114,56,-97,-55,-97);
                p.Side(Ink.Olive,s*35,4,50,-125,131,-125,145,-101,67,-101);
                p.Box(Ink.Flax,s*37,-114,99,1.4f,2,50);
                p.Fastener(s*36.5f,-98,-119,5);
                p.Fastener(s*35,-105,-53,4);
                p.Fastener(s*36,-89,126,5);
                p.Box(Ink.Gasket,s*36,-67,41,3,9,174,1);
                p.Box(Ink.Brass,s*37.3f,-67,23,1.5f,3,125);
                p.Stripe(Ink.Orange,s*35.5f,-67,-65,2,14,6,6);
                p.Stripe(Ink.Walnut,s*35.5f,-67,-76,2,14,6,6);
            }
            p.Number(12,V(-35.6f,-66,-106),12,Ink.Walnut,true);
            p.Box(Ink.Basalt,0,-55,8,36,8,281,2);
            for (int i = 0; i < 4; i++)
                p.Box(Ink.Steel,0,-51,-123+16*i,39,6,10,2,1);
            p.Barrel(Ink.Gasket,-87,135,536,17,14);
            p.Box(Ink.Walnut,0,-89,293,57,62,307,11,3);
            p.Box(Ink.Brass,0,-86,292,61,54,296,8,3);
            p.Box(Ink.Sand,0,-65,298,47,23,303,6,3);
            for (int k = 0; k < 3; ++k)
            {
                float z = 198+97*k;
                p.Box(Ink.Sand,0,-90,z,69,61,91,10,3);
                p.Box(Ink.Walnut,0,-115,z,49,15,83,4,2);
                for (int s = -1; s <= 1; s += 2)
                {
                    p.Fastener(s*34.5f,-101,z-31,3.8f);
                    p.Box(Ink.Cream,s*34.6f,-101,z+8,2,5,52,1);
                    for (int j = -1; j <= 1; ++j)
                    {
                        p.Stripe(Ink.Walnut,s*34.5f,-81,z+23*j,2,16,14,8);
                        p.Stripe(Ink.Void,s*35.5f,-81,z+23*j,1.3f,12,10,6);
                    }
                }
                for (int j = -1; j <= 1; ++j)
                    p.Box(Ink.Steel,0,-53,z+25*j,15,3,17,1);
            }
            p.Box(Ink.Olive,0,-88,449,68,73,20,14,2);
            p.Box(Ink.Orange,0,-86,458,62,64,7,11,1);
            p.Barrel(Ink.Brass,-87,461,475,24,12);
            p.Barrel(Ink.Steel,-87,473,518,18,14);
            p.Rod(Ink.Basalt,V(0,-87,508),V(0,-87,529),20,16,28);
            p.Barrel(Ink.Nickel,-87,527,549,30,16);
            p.Barrel(Ink.Sand,-87,532,543,31,16);
            p.Barrel(Ink.Basalt,-87,547,719,27,16);
            for (int i = 0; i < 3; i++)
            {
                float z = 553+51*i;
                p.Barrel(Ink.Olive,-87,z,z+45,28,16);
                p.Barrel(Ink.Gasket,-87,z+3,z+40,28.8f,16);
            }
            p.Barrel(Ink.Brass,-87,705,712,29,16);
            p.Barrel(Ink.Basalt,-87,715,727,26,16);
        }

        static void Scope(Part p, OpticPalette pal)
        {
            // A hollow optic. All glass is implied by the inner lip. No lens quad or second camera.
            Vector3[] rim = Part.Circle(V(0,0,-40),Vector3.forward,32,40);
            void Ring(Ink ink, float r, float z)
            {
                var next = Part.Circle(V(0,0,z),Vector3.forward,r,40);
                p.Band(ink,rim,next);
                rim = next;
            }
            Ring(Ink.Lens,33,-42);
            Ring(Ink.Glint,33.8f,-42);
            Ring(Ink.Basalt,35,-43);
            Ring(Ink.Void,38,-43);
            Ring(pal.trim,39,-44);
            Ring(pal.body,44,-44);
            Ring(pal.shell,45,-43);
            Ring(Ink.Basalt,47,-40);
            Ring(Ink.Basalt,47,-28);
            Ring(pal.trim,44,-24);
            Ring(Ink.Basalt,44,-13);
            Ring(pal.trim,41,-9);
            Ring(Ink.Gasket,41,44);
            Ring(pal.body,46,56);
            Ring(pal.shell,47,58);
            Ring(pal.shell,47,78);
            Ring(pal.trim,45,82);
            Ring(Ink.Void,37,82);
            Ring(Ink.Lens,36,79);
            Ring(Ink.Void,34,9);
            Ring(Ink.Gasket,32,-40);
            // Recessed scale and four index marks on the ocular ring.
            for (int i = 0; i < 24; ++i)
            {
                float a = i*Mathf.PI/12;
                bool cardinal = i%6 == 0;
                Vector3 up = V(Mathf.Sin(a),Mathf.Cos(a),0);
                Vector3 right = V(up.y,-up.x,0) * (cardinal ? 1.4f : .66f);
                Vector3 pos = V(0,0,-44.42f) + up*43.3f;
                Vector3 low = pos - up*(cardinal ? 3.6f : 1.8f);
                p.Face(i == 0 ? pal.accent : cardinal ? pal.glow : pal.shell,
                       low-right,pos-right,pos+right,low+right);
            }
            p.Box(Ink.Basalt,0,-50,16,55,15,124,4,2);
            p.Box(Ink.Basalt,0,-50-Riser,16,50,13,119,3,2);
            p.Box(pal.trim,0,-52.7f-Riser,16,53,9,105,2,1);
            for (int i = 0; i < 2; i++)
            {
                float z = -17+79*i;
                p.Box(pal.trim,0,-44.5f,z,62,14,26,3,2);
                p.Box(pal.body,0,-49.9f,z,69,13,31,2,1);
                p.Fastener(-34.5f,-49.9f,z,5);
                p.Box(pal.body,0,-50-Riser*.5f,z,41,Riser,21,3,1);
                p.Box(pal.shell,0,-49-Riser*.5f,z,45,Riser-13,23,4,1);
                p.Box(pal.body,0,-48-Riser*.5f,z-11.3f,29,7,3,1);
                p.Fastener(-22.5f,-50-Riser*.5f,z,4);
                for (int k = -1; k <= 1; k++)
                    p.Box(k == 0 ? pal.accent : pal.shell,8*k,-48-Riser*.5f,z-13,5,1.6f,.9f);
            }
            p.Rod(Ink.Walnut,V(0,36,17),V(0,48,17),17,14);
            p.Rod(Ink.Sand,V(0,47,17),V(0,53,17),18,14);
            p.Rod(Ink.Basalt,V(0,52,17),V(0,63,17),19,14);
            p.Rod(Ink.Olive,V(0,62,17),V(0,66,17),17,14,14);
            p.Box(Ink.Orange,0,57,-1.7f,3,8,2);
            p.Rod(Ink.Walnut,V(-36,0,18),V(-49,0,18),16,14);
            p.Rod(Ink.Brass,V(-48,0,18),V(-53,0,18),17,14);
            p.Rod(Ink.Basalt,V(-52,0,18),V(-64,0,18),18,14);
            p.Rod(Ink.Sand,V(-63,0,18),V(-66,0,18),15,14,13);
            p.Rod(Ink.Walnut,V(-65,0,18),V(-67,0,18),9,8);
            p.Box(Ink.Flax,-58,0,.3f,7,2,2);
        }

        Transform MatchMagazine(Transform parent)
        {
            var p = new Part(900);
            p.Loft(Ink.Olive,Part.Section(0,-43,-40,49,94,4),Part.Section(0,-49,43,49,108,4));
            p.Box(Ink.Brass,0,-48,1,54,74,86,6,2);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Walnut,s*27,-56,0,2,48,71,1);
                for (int k = -1; k <= 1; ++k)
                    p.Stripe(Ink.Sand,s*28,-56,k*21,3,43,12,5);
            }
            p.Box(Ink.Gasket,0,-94,4,58,19,96,5,2);
            p.Box(Ink.Brass,0,-103,6,59,7,98,2,1);
            p.Box(Ink.Steel,0,0,1,43,14,81,3,2);
            p.Rod(Ink.Gold,V(0,7,-35),V(0,7,18),7,10);
            p.Rod(Ink.Rust,V(0,7,18),V(0,7,40),6,10,1);
            return Bake(p,parent,"MR / short box");
        }

        Transform Latch(Transform parent)
        {
            var carrier = new Part(480);
            // Keep the ends inside the 160 mm recess throughout the 26 mm stroke.
            carrier.Box(Ink.Steel, -32, -74, 25, 9, 12, 112, 2, 1);
            carrier.Box(Ink.Gasket, -38, -74, 4, 11, 14, 25, 2, 2);
            carrier.Box(Ink.Navy, -46, -74, 4, 10, 17, 29, 3, 2);
            for (int i = 0; i < 4; i++)
                carrier.Box(i == 0 ? Ink.Orange : Ink.Blue, -51, -74, i * 5 - 4, 2, 12, 2);
            return Bake(carrier, parent, "Reciprocating latch", alloy);
        }

        static void TriggerGroup(Part p)
        {
            p.Side(Ink.Gasket,0,35, -99,-210, -93,-217, -61,-217, -53,-210, -25,-104, -70,-104);
            p.Side(Ink.Navy,0,37, -92,-198, -86,-204, -65,-204, -59,-199, -38,-129, -73,-129);
            p.Box(Ink.Blue,0,-213,-76, 42,13,51,4,3);
            p.Box(Ink.Gasket,0,-220,-76, 36,5,43,2,1);
            p.Stripe(Ink.Orange,-21,-213,-69,1.5f,3,17,1);
            for (int i = 0; i < 4; ++i)
                p.Stripe(Ink.Weave,-19,-196+13*i,-75+3*i,2,4,23,2);
            p.Box(Ink.Navy, 0,-113,0, 55,19,172,4,3);
            p.Box(Ink.Blue, 0,-126,41, 24,46,8,2);
            p.Box(Ink.Blue, 0,-149,0, 24,6,86,2);
            p.Rod(Ink.Orange,V(0,-120,4),V(0,-139,-6),4,8,2.5f);
        }

        static void Receiver(Part p, bool scatter)
        {
            Ink trim = scatter ? Ink.Orange : Ink.Cream;
            int id = scatter ? 12 : 9;
            // Recessed spine and stepped end cap, visible below the window in ADS.
            p.Box(Ink.Gasket, 0,-79,-4, 64,73,295,10,5);
            p.Box(Ink.Navy, 0,-78,-7, 69,65,263,11,4);
            p.Box(Ink.Blue, 0,-75,-139, 67,58,23,10,3);
            p.Box(Ink.Void, 0,-75,-151, 56,49,6,9,1);
            p.Box(Ink.Navy, 0,-74,-155, 51,44,6,8,1.6f);
            p.Box(Ink.Steel, 0,-56,-158.3f, 28,1.3f,1);
            p.Number(id, V(0,-66,-158.18f), 10, Ink.Cream, false);
            for (int i = -1; i <= 1; ++i)
                p.Box(i == -1 ? Ink.Orange : Ink.Steel, i*6,-76,-158.3f, 4,1.7f,1);

            // Stock attachment, grip, trigger guard and safety.
            p.Box(Ink.Gasket, 0,-98,-168, 50,39,39,8,2);
            p.Box(Ink.Navy, 0,-103,-196, 53,40,30,9,2);
            p.Box(trim, 0,-95,-180, 54,22,9,5,1);
            p.Box(Ink.Gasket,0,-103,-211, 43,30,4,7,1);
            p.Box(Ink.Blue,0,-103,-213, 36,24,3,5,1);
            p.Box(Ink.Void,0,-103,-215, 30,12,2,3);
            p.Box(trim,0,-103,-216, 17,2,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Fastener(s*26.5f,-103,-196,5);
                p.Rod(Ink.Gasket,V(18*s,-67,-158),V(18*s,-67,-158.8f),3.7f,10);
                p.Rod(Ink.Steel,V(18*s,-67,-158.7f),V(18*s,-67,-159.1f),2.3f,6);
                p.Box(Ink.Void,18*s,-67,-159.3f,2.6f,.6f,.55f);
            }
            TriggerGroup(p);

            // Ceramic skins, narrow undercuts and the factory stripe wrap over both shoulders.
            p.Box(Ink.Void,0,-54,0, 63,20,270,5,3);
            p.Box(trim,0,-54,-72, 70,24,111,6,3);
            p.Box(trim,0,-54,72, 70,24,144,6,3);
            p.Box(Ink.Blue,0,-54,-8, 70,24,15,5,2);
            p.Box(Ink.Orange,0,-54,-23, 71,25,5,6,1);
            p.Box(Ink.Gasket,0,-44,22, 34,8,298,2);
            for (int i = 0; i < 20; ++i)
            {
                float z = -120 + i * 14;
                if (z < -40 || z > 53) p.Box(Ink.Blue,0,-39,z, 37,7,9,1.4f,1);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Void,s*34,-74,5, 4,16,160,3,1);
                p.Box(Ink.Gasket,s*34,-96,-45, 5,23,183,4,2);
                p.Side(trim,s*35,5, -122,-103, -69,-103, -56,-92, -64,-84, -122,-84);
                p.Side(Ink.Blue,s*35,5, -51,-104, 39,-104, 49,-86, -51,-86);
                p.Box(Ink.Navy,s*35,-94,1, 6,13,57,2);
                p.Box(Ink.Cyan,s*38,-94,-2, 1,2.1f,43);
                p.Fastener(s*37.5f,-94,-111,4.6f);
                p.Fastener(s*37.5f,-94,34,4.6f);
                p.Fastener(s*35,-54,-115,3.8f);
                p.Fastener(s*35,-54,126,3.8f);
                for (int k = 0; k < 3; k++)
                    p.Stripe(k == 2 ? Ink.Navy : scatter ? Ink.White : Ink.Orange, s*35,-54,-47-k*9,1,12,5,7);
                p.Box(Ink.Gasket,s*35,-54,61, 1,5,112);
                p.Box(Ink.Cyan,s*35.6f,-54,46, 1,1.7f,72);
            }
            p.Number(id,V(-35.27f,-54,-85),11,Ink.Gasket,true);
            p.Box(Ink.Navy,0,-111,99, 70,37,97,8,3);
            p.Box(Ink.Gasket,0,-129,99, 76,10,103,3,2);
            p.Box(trim,0,-118,99, 74,10,100,3,1);
            p.Fastener(-35,-101,125,5);
        }

        // The two window profiles share a stepped, hollow bezel. Nothing spans the sight line.
        static Vector3[] Window(bool scatter, float margin, float z)
        {
            if (!scatter) return Part.Section(0,1,z,56+2*margin,45+2*margin,7+margin*.52f);
            float r = 30f + margin, bottom = -22f - margin;
            var ring = new Vector3[13];
            ring[0] = V(-r+6,bottom,z);
            ring[1] = V(r-6,bottom,z);
            ring[2] = V(r,bottom+6,z);
            for (int i = 0; i <= 8; ++i)
            {
                float a = Mathf.PI * i / 8;
                ring[i+3] = V(r*Mathf.Cos(a), 2 + (25 + margin)*Mathf.Sin(a), z);
            }
            ring[12] = V(-r,bottom+6,z);
            return ring;
        }

        static void Optic(Part p, bool scatter)
        {
            Ink shell = scatter ? Ink.Navy : Ink.Cream;
            Ink mark = scatter ? Ink.Cream : Ink.Orange;
            p.Box(Ink.Gasket,0,-34,4, 60,16,82,4,3);
            p.Box(Ink.Blue,0,-31,1, 65,14,63,4,2);
            p.Box(Ink.Navy,0,-28,0, 71,11.4f,42,4,2);
            p.Box(Ink.Void,0,-32,-38, 50,10,5,2,1);
            for (int i = -2; i <= 2; ++i)
                p.Box(i == 2 ? Ink.Orange : Ink.Cyan,5*i,-32,-40.7f, 3.1f,1.6f,1);
            p.Box(Ink.Steel,0,-28,-26, 30,1,6);
            p.Box(Ink.Gasket,0,-22.5f,-19, 19,3,9,1);
            p.Box(Ink.Rust,0,-21.1f,-18,4,1,3);

            Vector3[] rim = Window(scatter,0,-8);
            void Step(Ink color, float margin, float z)
            {
                Vector3[] next = Window(scatter,margin,z);
                p.Band(color,rim,next);
                rim = next;
            }
            Step(Ink.Blue,1,-10.2f);
            Step(Ink.Void,2.5f,-10.2f);
            Step(Ink.Steel,3,-10.8f);
            Step(Ink.Navy,5.9f,-10.8f);
            Step(shell,7.9f,-8);
            Step(shell,7.9f,-1);
            Step(Ink.Gasket,7.5f,0);
            Step(mark,7.5f,3);
            Step(Ink.Gasket,7.5f,4);
            Step(Ink.Blue,7,11);
            Step(Ink.Navy,6,13);
            Step(Ink.Gasket,1.5f,13);
            Step(Ink.Blue,0,10);
            Step(Ink.Gasket,0,-8);
            // Opaque optical coating confined to the bevel. No overlapping glass or alpha pass.
            p.Band(Ink.Lens,Window(scatter,-.9f,5),Window(scatter,.1f,5));
            p.Band(Ink.Glint,Window(scatter,-1.25f,6),Window(scatter,-.9f,5));
            for (int s = -1; s <= 1; s += 2)
            {
                float edge = s * (scatter ? 34 : 32);
                p.Box(Ink.Gasket,edge,-16,1, 11,24,26,4,2);
                p.Box(shell,edge,-17,-2, 12,17,22,3,1);
                p.Rod(Ink.Navy,V(edge,-17,-12.8f),V(edge,-17,-13.7f),4.1f,10);
                p.Rod(Ink.Steel,V(edge,-17,-13.6f),V(edge,-17,-14.1f),2.6f,6);
                p.Box(Ink.Void,edge,-17,-14.24f,3,.8f,.45f);
                p.Box(Ink.Cyan,edge,0,-10.95f, 2,1.5f,.7f);
                p.Box(Ink.Gasket,s*32,-32,7, 8,12,48,2,1);
                for (int k = 0; k < 3; ++k) p.Stripe(Ink.Steel,s*36,-32,14-k*6,1,6,2,2);
            }
            p.Box(Ink.Orange,0,scatter ? 31.4f : 28,-10.9f, 8,1.7f,.65f);
            // Knurled windage drum with a copper index line.
            p.Rod(Ink.Navy,V(-33,-19,0),V(-44,-19,0),13,14);
            p.Rod(Ink.Orange,V(-43,-19,0),V(-46,-19,0),12,14);
            p.Rod(Ink.Gasket,V(-46,-19,0),V(-54,-19,0),12,16);
            for (int k = 0; k < 14; ++k)
            {
                float a = k * Mathf.PI / 7, y = -19 + 11.6f * Mathf.Cos(a), z = 11.6f * Mathf.Sin(a);
                p.Rod(Ink.Blue,V(-46.4f,y,z),V(-53,y,z),1.2f,5);
            }
            p.Fastener(-54,-19,0,8f);
        }

        Transform Reticle(Transform root, int weapon)
        {
            var p = new Part(120);
            float radius = weapon == 4 ? .62f : weapon == 3 ? .82f : weapon == 2 ? 1.02f : .91f;
            p.Cap(Ink.Red, Part.Circle(Vector3.zero, Vector3.forward, radius, 18), true);
            if (weapon == 3 || weapon == 4)
            {
                void Tick(float x, float y, float w, float h)
                {
                    Vector3 a = V(x,y,0), u = V(w*.5f,0,0), v = V(0,h*.5f,0);
                    p.Face(Ink.Red,a-u-v,a-u+v,a+u+v,a+u-v);
                }
                float span = weapon == 4 ? 11f : 5f;
                float offset = weapon == 4 ? 8.2f : 6.1f;
                Tick(-offset,0,span,weapon == 4 ? .48f : .68f);
                Tick( offset,0,span,weapon == 4 ? .48f : .68f);
                if (weapon == 4)
                {
                    Tick(0,8.2f,.48f,11f);
                    Tick(0,-8.2f,.48f,11f);
                }
                for (int i = 0; i < 3; i++) Tick(0,-4.1f-3*i,1.4f+i*1.2f,.64f);
            }
            if (weapon == 1)
            {
                for (int i = 0; i < 4; i++)
                {
                    Vector3 Tick(float angle, float radius)
                        => V(Mathf.Cos(angle)*radius, Mathf.Sin(angle)*radius, 0);
                    float a = (i * .5f + .15f) * Mathf.PI;
                    for (int k = 0; k < 5; k++, a += .125f)
                        p.Face(Ink.Red, Tick(a,4.8f), Tick(a+.125f,4.8f), Tick(a+.125f,5.18f), Tick(a,5.18f));
                }
            }
            Transform dot = Bake(p,root,"Collimator",dotInk);
            dot.gameObject.SetActive(false);
            return dot;
        }

        static void Carbine(Part p)
        {
            // Long vented handguard with exposed dark ribs in the gaps between ceramic ribs.
            p.Barrel(Ink.Gasket,-76,134,498,15);
            p.Box(Ink.Navy,0,-75,241, 51,62,211,10,4);
            p.Box(Ink.Blue,0,-53,241, 48,20,214,5,3);
            p.Box(Ink.Gasket,0,-74,240, 54,29,206,7,3);
            p.Box(Ink.Navy,0,-101,238, 54,20,181,6,2);
            for (int i = 0; i < 12; ++i)
                p.Box(Ink.Steel,0,-40,163+15*i, 34,7,10,2,1);
            for (int s = -1; s <= 1; s += 2)
            {
                p.Box(Ink.Cream,s*26,-54,238, 9,16,192,3,2);
                p.Box(Ink.Cream,s*26,-89,235, 9,13,185,3,2);
                for (int i = 0; i < 8; ++i)
                    p.Stripe(i < 2 ? Ink.Orange : Ink.Cream,s*26.8f,-71,155+i*24,8,25,10,11);
                p.Box(Ink.Cyan,s*30.5f,-53,229, 1.2f,2.2f,110);
                p.Fastener(s*30,-54,156,4);
                p.Fastener(s*30,-54,316,4);
            }
            p.Box(Ink.Orange,0,-75,340, 66,68,20,11,3);
            p.Box(Ink.Navy,0,-75,356, 57,66,16,11,2);
            p.Box(Ink.Blue,0,-55,381, 25,14,43,4,1);
            p.Barrel(Ink.Nickel,-76,358,414,19);
            p.Barrel(Ink.Orange,-76,398,405,20);
            p.Barrel(Ink.Blue,-76,415,468,14);
            for (int i = 0; i < 5; ++i) p.Barrel(Ink.Gasket,-76,419+8*i,423+8*i,16);
            p.Barrel(Ink.Steel,-76,460,469,19);
            p.Barrel(Ink.Navy,-76,469,520,22,10);
            for (int i = 0; i < 3; ++i)
            {
                p.Box(Ink.Void,0,-55,478+13*i,13,2,7);
                p.Box(Ink.Void,-21,-76,478+13*i,2,13,7);
            }
            p.Barrel(Ink.Gasket,-76,519,524,21,10);
        }

        void Scattergun(Part p, Rig gun)
        {
            p.Box(Ink.Navy,0,-80,145, 77,87,62,13,4);
            p.Box(Ink.Cream,0,-78,162, 79,84,13,12,2);
            p.Barrel(Ink.Gasket,-76,166,435,25,16);
            p.Barrel(Ink.Blue,-120,165,385,17);
            p.Barrel(Ink.Steel,-120,373,390,18);
            p.Barrel(Ink.Orange,-120,390,399,18);
            p.Barrel(Ink.Navy,-120,399,405,16);
            p.Box(Ink.Gasket,0,-50,264, 33,14,193,5,2);
            for (int i = 0; i < 11; i++)
                p.Box(Ink.Nickel,0,-43,180+16*i,29,4,5,1);
            p.Box(Ink.Orange,0,-93,362, 63,90,24,13,3);
            p.Box(Ink.Gasket,0,-93,376, 58,87,10,10,2);
            p.Fastener(-31,-85,362,6);
            p.Barrel(Ink.Blue,-76,381,436,31,12);
            p.Barrel(Ink.Orange,-76,391,398,32,12);
            for (int i = 0; i < 3; i++) p.Barrel(Ink.Gasket,-76,401+i*12,408+i*12,31.5f,12);
            p.Barrel(Ink.Steel,-76,436,444,31,12);

            // Three bright reserve capsules in the receiver saddle.
            p.Box(Ink.Gasket,-43,-88,87,14,38,81,4,2);
            for (int i = 0; i < 3; ++i)
            {
                float z = 62 + 25 * i;
                p.Rod(Ink.Rust,V(-50,-112,z),V(-50,-63,z),10);
                p.Rod(Ink.Orange,V(-50,-98,z),V(-50,-66,z),10.4f);
                p.Rod(Ink.Gold,V(-50,-67,z),V(-50,-57,z),10.6f);
                p.Rod(Ink.Nickel,V(-50,-59,z),V(-50,-56,z),11.2f);
                p.Rod(Ink.Gasket,V(-50,-56,z),V(-50,-55,z),4);
                p.Rod(Ink.Gold,V(-50,-55,z),V(-50,-54.6f,z),2.5f);
            }
            p.Box(Ink.Navy,-59,-91,87, 7,15,81,3,2);
            p.Box(Ink.Orange,-63,-91,87, 2,2,61);

            Part pump = new Part(1200);
            pump.Box(Ink.Gasket,0,-99,271, 63,71,144,10,5);
            pump.Box(Ink.Orange,0,-99,272, 66,67,126,11,3);
            pump.Box(Ink.Blue,0,-99,336, 74,74,18,13,2);
            for (int i = 0; i < 7; i++) pump.Box(Ink.Navy,0,-103,224+15*i, 73,64,8,11,2);
            for (int s = -1; s <= 1; s += 2)
            {
                pump.Box(Ink.Cream,s*35,-96,269, 4,14,104,1.5f,1);
                pump.Rod(Ink.Steel,V(s*27,-84,185),V(s*27,-84,218),3.4f,8);
                pump.Box(Ink.Cyan,s*32,-76,269, 3,2.2f,95);
            }
            gun.foreEnd = Bake(pump,gun.root,"Action slide");
        }

        Transform Magazine(Transform parent, bool scatter)
        {
            var p = new Part(scatter ? 2200 : 1024);
            if (scatter)
            {
                // Transverse drum with recessed end plates and a radial count wheel.
                p.Box(Ink.Steel,0,-26,0, 54,62,65,4,2);
                p.Box(Ink.Gasket,0,4,0,43,7,61,2,1);
                p.Rod(Ink.Orange,V(0,6,-23),V(0,6,21),10,10);
                p.Rod(Ink.Gold,V(0,6,-25),V(0,6,-18),10.5f,10);
                p.Rod(Ink.Navy,V(-51,-77,4),V(51,-77,4),58,16);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 Ax(float x) => V(s*x,-77,4);
                    p.Rod(Ink.Orange,Ax(44),Ax(53),59,16);
                    p.Rod(Ink.Gasket,Ax(53),Ax(56),52,16);
                    p.Rod(Ink.Blue,Ax(56),Ax(58),43,12);
                    p.Rod(Ink.Cream,Ax(58),Ax(60),29,12);
                    p.Rod(Ink.Steel,Ax(60),Ax(63),17,8);
                    p.Rod(Ink.Gasket,Ax(63),Ax(66),10,6);
                    for (int i = 0; i < 12; ++i)
                    {
                        float a = i * Mathf.PI / 6;
                        Vector3 off = V(0, 36*Mathf.Cos(a), 36*Mathf.Sin(a));
                        p.Rod(i < 3 ? Ink.Orange : Ink.Gasket, Ax(57)+off, Ax(60)+off, 4,6);
                    }
                }
            }
            else
            {
                p.Side(Ink.Navy,0,49, -23,-151, 52,-151, 40,-9, -35,-9);
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int i = 0; i < 3; ++i)
                        p.Stripe(Ink.Blue,s*24,-86,-14+i*20,5,93,9,-8);
                    p.Stripe(Ink.Cream,s*26,-77,6,2,57,5,-5);
                    p.Stripe(Ink.Steel,s*25,-117,10,6,5,36,0);
                    p.Stripe(Ink.Orange,s*25,-36,6,5,3,41,0);
                    for (int i = 0; i < 3; ++i)
                        p.Stripe(Ink.Gold,s*27,-62-i*11,5+i,1.4f,6,3,0);
                }
                p.Box(Ink.Orange,0,-135,13,55,15,77,3,1);
                p.Box(Ink.Gasket,0,-150,15,57,18,84,4,2);
                p.Box(Ink.Steel,0,-6,2,43,13,66,3,1);
                p.Box(Ink.Gasket,0,0,2,34,6,61,2,1);
                p.Rod(Ink.Gold,V(0,3,-23),V(0,3,16),8,10);
                p.Rod(Ink.Rust,V(0,3,16),V(0,3,28),8,10,1);
            }
            return Bake(p,parent,"Feed");
        }

        // Swept, tapered cross-sections keep the finger joints continuous as they curl.
        static void Seam(Part p, Ink color, Vector3 guide, float oval, params (Vector3 point, float r)[] path)
        {
            var rings = new Vector3[path.Length][];
            for (int i = 0; i < path.Length; ++i)
            {
                Vector3 a = path[i == 0 ? 0 : i-1].point;
                Vector3 b = path[i == path.Length-1 ? i : i+1].point;
                Vector3 axis = (b-a).normalized;
                Vector3 u = Vector3.Cross(guide,axis).normalized;
                Vector3 v = Vector3.Cross(axis,u);
                guide = v;
                rings[i] = new Vector3[8];
                for (int j = 0; j < 8; j++)
                {
                    float angle = (j + .5f) * Mathf.PI / 4f;
                    rings[i][j] = path[i].point + path[i].r *
                                  (u*Mathf.Cos(angle) + v*(Mathf.Sin(angle)*oval));
                }
            }
            p.Loft(color,rings);
        }

        static void AddGlove(Part p, bool support)
        {
            if (support)
            {
                Seam(p,Ink.Glove,Vector3.up,1.52f,
                    (V(-79,-52,-68),18), (V(-65,-37,-46),21), (V(-48,-20,-17),21),
                    (V(-40,-18,18),19), (V(-37,-23,38),16), (V(-32,-27,45),10));
                Seam(p,Ink.Pad,Vector3.up,1.59f,
                    (V(-77,-33,-46),7), (V(-70,-24,-29),11), (V(-64,-19,-6),10), (V(-56,-22,9),6));
                p.Side(Ink.Weave,-75,6, -40,-32, -22,-30, -18,-17, -33,-10, -40,-16);
                for (int i = 0; i < 3; i++) p.Stripe(i == 0 ? Ink.Orange : Ink.Seam,-78,-21,-35+i*5,1.7f,9,2,3);
                for (int i = 0; i < 4; ++i)
                {
                    float z = 32 - i * 19, curl = i == 3 ? -7 : 0;
                    Seam(p,Ink.Glove,Vector3.forward,.93f,
                        (V(-45,-27,z),11), (V(-30,-39,z),11), (V(6,-41,z),10.5f),
                        (V(29,-36,z),10), (V(39,-23,z),10), (V(38,-5+curl,z),9),
                        (V(32,3+curl,z),6));
                    p.Rod(Ink.Pad,V(-41,-33,z),V(-23,-43,z),9.8f,8,8.8f);
                    p.Rod(Ink.Pad,V(40,-26,z),V(41,-13+curl,z),9.7f,8,9.1f);
                    p.Rod(Ink.Weave,V(-54,-21,z),V(-53,-33,z),10,8,8);
                }
                // Thumb rides the left shoulder of the fore-end.
                Seam(p,Ink.Glove,Vector3.up,1.12f,
                    (V(-63,-24,-42),15), (V(-55,2,-21),16), (V(-48,17,-3),14),
                    (V(-44,26,18),12.7f), (V(-38,31,41),11), (V(-35,30,50),7));
                Seam(p,Ink.Pad,Vector3.up,.8f,
                    (V(-64,7,-19),8), (V(-57,21,-5),10), (V(-52,29,11),8));
                p.Rod(Ink.Seam,V(-45,25,14),V(-44,26,16),14,8);
                p.Rod(Ink.Weave,V(-44,31,24),V(-40,34,41),9,8,8);
            }
            else
            {
                Seam(p,Ink.Glove,Vector3.up,1.55f,
                    (V(51,-168,-116),18), (V(43,-163,-86),24), (V(32,-166,-57),26),
                    (V(28,-167,-32),21), (V(22,-162,-22),17));
                for (int i = 0; i < 3; ++i)
                {
                    float y = -158-i*19, z = -28-i*6;
                    Seam(p,Ink.Glove,Vector3.up,.94f,
                        (V(32,y,z-18),10.5f), (V(21,y,z+1),11), (V(2,y,z+3),10.5f),
                        (V(-18,y,z),10), (V(-26,y,z-14),10), (V(-23,y,z-31),7));
                    p.Rod(Ink.Pad,V(-22,y,z-1),V(-28,y,z-12),10,8,9);
                    p.Rod(Ink.Weave,V(-27,y,z-12),V(-26,y,z-29),9,8,8);
                    p.Rod(Ink.Seam,V(-27,y,z-14),V(-27,y,z-16),9.3f,8);
                }
                Seam(p,Ink.Pad,Vector3.up,1f,
                    (V(32,-151,-44),11), (V(29,-134,-19),10.5f), (V(18,-132,5),9),
                    (V(4,-134,12),9), (V(-7,-137,7),6));
                Seam(p,Ink.Glove,Vector3.up,1.17f,
                    (V(29,-152,-94),17), (V(2,-141,-92),16), (V(-21,-137,-84),14),
                    (V(-28,-129,-61),13), (V(-29,-128,-39),9));
                p.Rod(Ink.Pad,V(-31,-132,-75),V(-34,-127,-51),10,8,9);
            }
        }

        void BuildSleeves()
        {
            var p = new Part(1600);
            Vector3[] Fold(float x, float y, float z, float r, float twist)
                => Part.Circle(V(x,y,z),Vector3.forward,r,10,.88f,twist);
            p.Loft(Ink.Weave, Fold(0,0,14,36,.2f),Fold(0,0,37,43,.35f),Fold(2,-1,64,48,.04f),
                            Fold(-1,0,75,44,.15f),Fold(0,0,93,51,.32f),Fold(3,1,137,53,.15f),
                            Fold(0,-2,177,50,.32f),Fold(0,0,203,56,.02f),Fold(0,0,360,64,.2f));
            p.Rod(Ink.Glove,V(0,0,-18),V(0,0,23),32,12,38,.89f);
            p.Rod(Ink.Pad,V(0,0,-6),V(0,0,17),38,12,40,.89f);
            p.Rod(Ink.Gasket,V(0,0,13),V(0,0,27),42,12,44,.89f);
            p.Rod(Ink.Orange,V(0,0,27),V(0,0,40),45,12,48,.89f);
            p.Rod(Ink.Cream,V(0,0,42),V(0,0,46),49,12,50,.89f);
            p.Rod(Ink.Pad,V(0,0,77),V(0,0,83),48,10,49,.89f);
            // Tailored trim and raised stitching following the top of the cuff.
            p.Box(Ink.Pad,0,42,122, 28,11,70,4,4);
            p.Box(Ink.Glove,0,47,122, 20,4,60,1,1);
            for (int i = 0; i < 4; ++i)
                p.Box(i == 0 ? Ink.Sun : Ink.Seam,0,49,104+7*i, 11,1.3f,2);
            p.Box(Ink.Gasket,0,35,13, 45,13,42,5,3);
            p.Box(Ink.Blue,0,41,14, 36,8,35,3,2);
            p.Box(Ink.Void,0,45,13, 26,3,23,1,1);
            for (int s = -1; s <= 1; s += 2)
                p.Rod(Ink.Nickel,V(s*16,43,26),V(s*16,45.6f,26),1.3f,6);
            for (int i = 0; i < 3; ++i)
                p.Box(i == 2 ? Ink.Orange : Ink.Cream,-7+i*7,47,13,4,2,12);
            leftArm = Bake(p,mount,"Left / pressure cuff",fabric);
            Mesh sleeve = leftArm.GetComponent<MeshFilter>().sharedMesh;
            rightArm = Attach(sleeve,mount,"Right / pressure cuff",fabric);
        }

        Transform BuildFlash(Transform muzzle, bool scatter)
        {
            var p = new Part(256);
            float r = scatter ? 29f : 24f;
            p.Rod(Ink.Hot,V(0,0,-1),V(0,0,13),r*.52f,8,r*.96f);
            p.Rod(Ink.Lemon,V(0,0,13),V(0,0,79),r*.96f,8,1f);
            for (int i = 0; i < 5; ++i)
            {
                float a = i*2f*Mathf.PI/5 + .24f;
                Vector3 dir = V(Mathf.Cos(a),Mathf.Sin(a),0);
                Vector3 tip = dir*(r*(1.8f + (i % 3)*.18f)) + V(0,0,29+i*4);
                p.Rod(i == 1 || i == 3 ? Ink.Fire : Ink.Lemon,
                      dir*(r*.56f) + V(0,0,11),tip,r*.29f,5,.8f);
            }
            Transform result = Bake(p,muzzle,"Gas / release",flameInk);
            result.gameObject.SetActive(false);
            return result;
        }
    }
}
