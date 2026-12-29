// 由 Verify.ps1 编译运行，不进入 Unity 游戏工程 Assets。
using System;
using System.Linq;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static void RunFeelChecks()
        {
            Case("multi-kill labels match tier contract", () => {
                Check(CombatFeedback.MultiKillLabel(0) == "", "tier 0");
                Check(CombatFeedback.MultiKillLabel(1) == "", "tier 1");
                Check(CombatFeedback.MultiKillLabel(2) == "双杀", "tier 2");
                Check(CombatFeedback.MultiKillLabel(3) == "三杀", "tier 3");
                Check(CombatFeedback.MultiKillLabel(4) == "四杀", "tier 4");
                Check(CombatFeedback.MultiKillLabel(5) == "主宰战场", "tier 5");
                Check(CombatFeedback.MultiKillLabel(8) == "主宰战场", "tier 8");
            });

            Case("multi-kill cadence advances 2/3/4/5+ inside 6s window", () => {
                var fb = new CombatFeedback();
                fb.RegisterKill("A", false);
                Check(fb.Streak == 1 && fb.MultiKillCount == 1 && fb.Callout == "" && fb.CalloutTier == 0, "first kill");
                Check(Math.Abs(fb.MultiKillWindowRemaining - 6f) < 1e-4f, "window not set to 6s");

                fb.Tick(2.5f);
                fb.RegisterKill("B", true);
                Check(fb.Streak == 2 && fb.MultiKillCount == 2 && fb.Callout == "双杀" && fb.CalloutTier == 2, "double kill");
                Check(Math.Abs(fb.MultiKillWindowRemaining - 6f) < 1e-4f, "window not refreshed on double");

                fb.Tick(5.9f);
                fb.RegisterKill("C", false);
                Check(fb.Streak == 3 && fb.MultiKillCount == 3 && fb.Callout == "三杀" && fb.CalloutTier == 3, "triple kill");

                fb.Tick(1.0f);
                fb.RegisterKill("D", false);
                Check(fb.Streak == 4 && fb.MultiKillCount == 4 && fb.Callout == "四杀" && fb.CalloutTier == 4, "quad kill");

                fb.Tick(1.0f);
                fb.RegisterKill("E", true);
                Check(fb.Streak == 5 && fb.MultiKillCount == 5 && fb.Callout == "主宰战场" && fb.CalloutTier == 5, "dominating 5");

                fb.Tick(1.0f);
                fb.RegisterKill("F", false);
                Check(fb.Streak == 6 && fb.MultiKillCount == 6 && fb.Callout == "主宰战场" && fb.CalloutTier == 5, "dominating 6");
            });

            Case("6s multi-kill window expiry resets multi count but keeps life streak", () => {
                var fb = new CombatFeedback();
                fb.RegisterKill("A", false);
                fb.Tick(5.9f);
                fb.RegisterKill("B", false);
                Check(fb.MultiKillCount == 2 && fb.Callout == "双杀", "5.9s should still chain");

                fb.Tick(6.0f);
                Check(fb.MultiKillWindowRemaining == 0f && fb.MultiKillCount == 0 && fb.Streak == 2, "expiry state");
                Check(fb.Callout == "" && fb.CalloutTimer == 0f, "callout should decay after 6s");

                fb.RegisterKill("C", false);
                Check(fb.Streak == 3 && fb.MultiKillCount == 1 && fb.Callout == "", "new window restarts at 1");
            });

            Case("death clears streak, multi-kill and hit confirm while keeping damage arc", () => {
                var fb = new CombatFeedback();
                fb.RegisterKill("A", false);
                fb.RegisterKill("B", true);
                fb.RecordHit(HitKind.Kill, 108, true);
                fb.RegisterDamageFrom(0f, 0f, 0f, 5f, 0f, 56);
                fb.OnDeath();

                Check(fb.Streak == 0 && fb.MultiKillCount == 0 && fb.MultiKillWindowRemaining == 0f, "streak not cleared");
                Check(fb.Callout == "" && fb.CalloutTier == 0 && fb.CalloutTimer == 0f, "callout not cleared");
                Check(fb.ActiveHitKind == HitKind.None && fb.HitTimer == 0f, "hit confirm not cleared");
                Check(fb.ActiveDamageCount == 1, "fatal damage direction should remain visible until respawn");
            });

            Case("relative yaw computes 3D-to-2D bearing accurately across rotations", () => {
                Check(CombatFeedback.TryComputeRelativeYaw(0f, 0f, 0f, 0f, 5f, out float front) && Math.Abs(front) < 0.01f, "front");
                Check(CombatFeedback.TryComputeRelativeYaw(0f, 0f, 0f, 5f, 0f, out float right) && Math.Abs(right - 90f) < 0.01f, "right");
                Check(CombatFeedback.TryComputeRelativeYaw(0f, 0f, 0f, -5f, 0f, out float left) && Math.Abs(left + 90f) < 0.01f, "left");
                Check(CombatFeedback.TryComputeRelativeYaw(0f, 0f, 0f, 0f, -5f, out float back) && Math.Abs(Math.Abs(back) - 180f) < 0.01f, "back");
                Check(CombatFeedback.TryComputeRelativeYaw(2f, 3f, 90f, 7f, 3f, out float rotated) && Math.Abs(rotated) < 0.01f, "rotated facing +X");
                Check(CombatFeedback.TryComputeRelativeYaw(0f, 0f, 350f, 1f, 5f, out float wrap) && wrap > 10f && wrap < 30f, "wrap around 360");
            });

            Case("zero vector, NaN and Infinity bearings fall back safely", () => {
                Check(!CombatFeedback.TryComputeRelativeYaw(3f, 4f, 45f, 3f, 4f, out float zero) && zero == 0f, "zero vector");
                Check(!CombatFeedback.TryComputeRelativeYaw(float.NaN, 0f, 0f, 1f, 1f, out float nanX) && nanX == 0f, "NaN victim X");
                Check(!CombatFeedback.TryComputeRelativeYaw(0f, 0f, float.NaN, 1f, 1f, out float nanYaw) && nanYaw == 0f, "NaN yaw");
                Check(!CombatFeedback.TryComputeRelativeYaw(0f, 0f, 0f, float.PositiveInfinity, 1f, out float infX) && infX == 0f, "Inf attacker X");
                Check(!CombatFeedback.TryComputeRelativeYaw(0f, 0f, 0f, 1f, float.NegativeInfinity, out float infZ) && infZ == 0f, "Inf attacker Z");

                var fb = new CombatFeedback();
                int idx = fb.RegisterDamageFrom(0f, 0f, float.NaN, float.NaN, 0f, -5);
                var slot = fb.GetDamageSlot(idx);
                Check(slot.Active && !float.IsNaN(slot.Angle) && slot.Angle == 0f && !float.IsNaN(slot.Intensity), "fallback slot unsafe");
            });

            Case("four damage slots run concurrently and merge close angles", () => {
                var fb = new CombatFeedback();
                int s0 = fb.RegisterDamageAngle(0f, 24);
                int s1 = fb.RegisterDamageAngle(90f, 24);
                int s2 = fb.RegisterDamageAngle(180f, 24);
                int s3 = fb.RegisterDamageAngle(-90f, 24);
                Check(fb.ActiveDamageCount == 4, "expected 4 active slots");
                Check(s0 != s1 && s1 != s2 && s2 != s3 && s0 != s3, "slots should be distinct");

                fb.Tick(0.2f);
                int merged = fb.RegisterDamageAngle(8f, 56);
                Check(merged == s1 || merged == s0, "close angle should merge");
                Check(merged == s0 && fb.ActiveDamageCount == 4, "merge should reuse front slot");
                var front = fb.GetDamageSlot(s0);
                Check(front.Alpha == 1f && front.Intensity > 0.9f, "merged slot should refresh intensity and alpha");
            });

            Case("fifth distinct damage angle replaces shortest remaining slot", () => {
                var fb = new CombatFeedback();
                int s0 = fb.RegisterDamageAngle(0f, 20);
                fb.Tick(0.15f);
                fb.RegisterDamageAngle(90f, 20);
                fb.Tick(0.15f);
                fb.RegisterDamageAngle(180f, 20);
                fb.Tick(0.15f);
                fb.RegisterDamageAngle(-90f, 20);

                int replaced = fb.RegisterDamageAngle(45f, 24);
                Check(replaced == s0 && fb.ActiveDamageCount == 4, "oldest slot should be evicted");
                Check(Math.Abs(fb.GetDamageSlot(s0).Angle - 45f) < 0.01f, "replaced angle mismatch");
            });

            Case("damage slots decay smoothly and ignore non-positive or NaN dt", () => {
                var fb = new CombatFeedback();
                int idx = fb.RegisterDamageAngle(30f, 24);
                float prevAlpha = fb.GetDamageSlot(idx).Alpha;
                fb.Tick(0f);
                fb.Tick(-0.5f);
                fb.Tick(float.NaN);
                fb.Tick(float.PositiveInfinity);
                Check(fb.GetDamageSlot(idx).Alpha == prevAlpha, "invalid dt altered state");

                for (int i = 0; i < 6; i++) {
                    fb.Tick(0.1f);
                    var slot = fb.GetDamageSlot(idx);
                    Check(slot.Active && slot.Alpha < prevAlpha && slot.Alpha > 0f, "alpha not strictly decaying");
                    prevAlpha = slot.Alpha;
                }
                fb.Tick(0.5f);
                Check(fb.ActiveDamageCount == 0 && !fb.GetDamageSlot(idx).Active && fb.GetDamageSlot(idx).Alpha == 0f, "slot did not retire");
            });

            Case("four hit confirmation tiers have distinct visual parameters and priorities", () => {
                var shield = CombatFeedback.GetHitVisual(HitKind.Shielded);
                var normal = CombatFeedback.GetHitVisual(HitKind.Normal);
                var head = CombatFeedback.GetHitVisual(HitKind.Headshot);
                var kill = CombatFeedback.GetHitVisual(HitKind.Kill);

                Check(shield.Priority < normal.Priority && normal.Priority < head.Priority && head.Priority < kill.Priority, "priority order");
                Check(shield.Tone == FeedbackTone.Ice && !shield.ShowDamage && shield.Tag == "免疫", "shielded visual");
                Check(normal.Tone == FeedbackTone.Paper && normal.ShowDamage, "normal visual");
                Check(head.Tone == FeedbackTone.Acid && head.ShowDamage && head.Tag == "爆头", "headshot visual");
                Check(kill.Tone == FeedbackTone.Rust && kill.ShowDamage && kill.Tag == "击杀", "kill visual");
                Check(normal.Length < head.Length && head.Length < kill.Length, "marker size escalation");
                Check(normal.PopScale < head.PopScale && head.PopScale < kill.PopScale, "pop scale escalation");
            });

            Case("hit confirmation enforces priority anti-downgrade and allows upgrade", () => {
                var fb = new CombatFeedback();
                Check(fb.RecordHit(HitKind.Shielded, 0), "shield accepted");
                Check(fb.ActiveHitKind == HitKind.Shielded && fb.ActiveHitDamage == 0, "shield state");

                Check(fb.RecordHit(HitKind.Normal, 24), "normal upgrades shield");
                Check(!fb.RecordHit(HitKind.Shielded, 0), "shield cannot downgrade normal");
                Check(fb.ActiveHitKind == HitKind.Normal && fb.ActiveHitDamage == 24, "normal kept");

                Check(fb.RecordHit(HitKind.Headshot, 48, true), "headshot upgrades normal");
                Check(!fb.RecordHit(HitKind.Normal, 15), "normal cannot downgrade headshot");
                Check(fb.ActiveHitKind == HitKind.Headshot && fb.ActiveHitHead, "headshot kept");

                Check(fb.RecordHit(HitKind.Kill, 108, true), "kill upgrades headshot");
                Check(!fb.RecordHit(HitKind.Headshot, 48, true), "headshot cannot downgrade kill");
                Check(!fb.RecordHit(HitKind.Shielded, 0), "shield cannot downgrade kill");
                Check(fb.ActiveHitKind == HitKind.Kill && fb.ActiveHitHead && fb.ActiveHitDamage == 108, "kill keeps head flag");

                fb.Tick(1f);
                Check(fb.RecordHit(HitKind.Shielded, 0), "after expiry low tier accepted again");
            });

            Case("shooting spawn-shielded target triggers Shielded confirm with zero extra packets", () => {
                var h = Host();
                Attach(h);
                var target = h.ByPeer(1);
                h.me.Place(Vector3.zero);
                h.me.yaw = h.me.pitch = 0;
                target.Place(Vector3.forward * 5);
                Check(target.shield > 0f, "target should have spawn shield");

                h.wire.sent.Clear();
                h.Shoot(h.me);
                Check(target.hp == 100, "shielded target took damage");
                Check(h.combatFeedback.ActiveHitKind == HitKind.Shielded, "expected Shielded hit confirm");
                Check(h.wire.sent.All(frame => frame.data[0] != (byte)Msg.Damage), "shield hit emitted Damage packet");

                // 墙壁遮挡在护盾目标前方时不应误报护盾命中。
                h.combatFeedback.ResetAll();
                Physics.wall = 3f;
                h.Shoot(h.me);
                Check(h.combatFeedback.ActiveHitKind == HitKind.None, "wall-blocked shot triggered shield confirm");
            });

            Case("client ShowShot against shielded target triggers local Shielded confirm", () => {
                var h = Host();
                var c = Attach(h);
                var hostMe = c.ById(h.me.id);
                c.me.Place(Vector3.zero);
                c.me.yaw = c.me.pitch = 0;
                hostMe.Place(Vector3.forward * 5);
                hostMe.shield = 2f;

                c.ShowShot(c.me, Vector3.forward * 20f, Vector3.zero, false, true, c.me.gun, 0);
                Check(c.combatFeedback.ActiveHitKind == HitKind.Shielded, "client did not show shield feedback");
                Check(c.wire.sent.Count == 0, "client shield feedback emitted network traffic");
            });

            Case("Relay ShowHit drives streak, kill confirm, and resets on death/restart/home", () => {
                var h = Practice(2);
                var bots = h.roster.Where(p => p.bot).ToList();
                h.ShowHit(h.me, bots[0], 48, 0, HitZone.Head, true);
                h.ShowHit(h.me, bots[1], 108, 0, HitZone.Head, true);
                Check(h.combatFeedback.Streak == 2 && h.combatFeedback.MultiKillCount == 2, "relay streak not updated");
                Check(h.combatFeedback.Callout == "双杀" && h.combatFeedback.ActiveHitKind == HitKind.Kill, "relay kill callout missing");

                h.me.Place(Vector3.zero);
                h.me.yaw = 0;
                bots[0].Place(new Vector3(5f, 0f, 0f));
                h.ShowHit(bots[0], h.me, 100, 0, HitZone.Chest, true);
                Check(h.combatFeedback.Streak == 0 && h.combatFeedback.MultiKillCount == 0, "death did not reset streak");
                Check(h.combatFeedback.ActiveDamageCount == 1 && Math.Abs(h.combatFeedback.GetDamageSlot(0).Angle - 90f) < 0.1f, "death bearing missing");

                h.FreshLife(h.me);
                Check(h.combatFeedback.ActiveDamageCount == 0 && h.combatFeedback.ActiveHitKind == HitKind.None, "respawn did not reset feedback");

                h.ShowHit(h.me, bots[0], 48, 0, HitZone.Head, true);
                h.Restart();
                Check(h.combatFeedback.Streak == 0 && h.combatFeedback.MultiKillCount == 0 && h.combatFeedback.ActiveHitKind == HitKind.None, "restart did not reset feedback");

                h.ShowHit(h.me, bots[0], 48, 0, HitZone.Head, true);
                h.ShowHit(bots[0], h.me, 24, 0, HitZone.Chest, false);
                h.Home();
                Check(h.combatFeedback.Streak == 0 && h.combatFeedback.ActiveDamageCount == 0 && h.combatFeedback.ActiveHitKind == HitKind.None, "home did not reset feedback");
            });

            Case("CombatFeedback.Tick allocates zero managed heap bytes", () => {
                var fb = new CombatFeedback();
                fb.RegisterKill("A", false);
                fb.RegisterKill("B", true);
                fb.RecordHit(HitKind.Headshot, 48, true);
                fb.RegisterDamageAngle(0f, 24);
                fb.RegisterDamageAngle(90f, 24);
                fb.RegisterDamageAngle(180f, 24);
                fb.RegisterDamageAngle(-90f, 24);

                // 预热全部调用路径，避免 JIT 编译干扰分配统计。
                float warmSink = 0f;
                for (int i = 0; i < 10; i++) {
                    fb.Tick(1f / 60f);
                    for (int k = 0; k < CombatFeedback.MaxDamageSlots; k++) {
                        var s = fb.GetDamageSlot(k);
                        if (s.Active) warmSink += s.Alpha + s.PeakHit;
                    }
                    warmSink += fb.HitScale + fb.MultiKillProgress + fb.CalloutProgress;
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                long before = GC.GetTotalMemory(true);
                int gc0Before = GC.CollectionCount(0);
                int gc1Before = GC.CollectionCount(1);
                float sink = warmSink;
                for (int i = 0; i < 600; i++) {
                    fb.Tick(1f / 60f);
                    for (int k = 0; k < CombatFeedback.MaxDamageSlots; k++) {
                        var s = fb.GetDamageSlot(k);
                        if (s.Active) sink += s.Alpha + s.PeakHit;
                    }
                    sink += fb.HitScale + fb.MultiKillProgress + fb.CalloutProgress;
                }
                long after = GC.GetTotalMemory(false);
                int gc0After = GC.CollectionCount(0);
                int gc1After = GC.CollectionCount(1);
                Check(gc0After == gc0Before && gc1After == gc1Before && after <= before,
                    $"Tick loop allocated {after - before} bytes, GC delta=({gc0After - gc0Before},{gc1After - gc1Before}) sink={sink}");
            });

            Case("multi-kill and hit tags contain only non-empty safe strings", () => {
                for (int k = 2; k <= 6; k++) {
                    string label = CombatFeedback.MultiKillLabel(k);
                    Check(!string.IsNullOrEmpty(label), "empty callout for tier " + k);
                }
                foreach (HitKind kind in new[] { HitKind.Shielded, HitKind.Normal, HitKind.Headshot, HitKind.Kill }) {
                    var v = CombatFeedback.GetHitVisual(kind);
                    Check(v.Duration > 0f && v.Spread > 0f && v.Length > 0f && v.Thickness > 0f, "invalid visual for " + kind);
                    Check(v.Tag != null, "null tag for " + kind);
                }
            });

            Case("v0.5.0 per-weapon optics and Armory layout bounds stay valid", () => {
                Check(FeelSpring.WeaponZoomFactor(5, 4) > 0f, "P-19 pistol iron sight should zoom");
                Check(Math.Abs(FeelSpring.WeaponZoomFactor(6, 4)) < 0.0001f, "BF-1 melee must never zoom");
                Check(Math.Abs(FeelSpring.WeaponZoomFactor(7, 4)) < 0.0001f, "HE-1 grenade must never zoom");
                Check(FeelSpring.WeaponZoomFactor(0, 4) > FeelSpring.WeaponZoomFactor(0, 2), "8x optic must zoom more than 2x");
                Check(FeelSpring.WeaponZoomFactor(4, 0) >= 2.0f, "SR-9 default optic must be high magnification");
                Check(FeelSpring.AdsFov(72f, 15f, 1f, 0, 4) < FeelSpring.AdsFov(72f, 15f, 1f, 0, 1), "8x ADS FOV must be narrower than 1x");
                Check(MenuLayout.SettingsContentEnd(140f, 4, false) > 400f, "Armory tab content height invalid");
            });
        }
    }
}
