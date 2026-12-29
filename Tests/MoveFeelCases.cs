// 独立确定性手感测试套件：由 Verify.ps1 编译运行，绝不导入 Unity Assets。
using System;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static int feelRan, feelFailed;

        static void Assert(bool condition, string why)
        {
            if (!condition) throw new Exception(why);
        }

        static void FeelCase(string label, Action run)
        {
            feelRan++;
            Time.unscaledTime = 1f;
            Time.deltaTime = 1f / 60f;
            Physics.wall = float.PositiveInfinity;
            try
            {
                run();
                Console.WriteLine("PASS " + label);
            }
            catch (Exception e)
            {
                feelFailed++;
                Console.WriteLine("FAIL " + label + " | " + e.GetType().Name + " " + e.Message);
            }
        }

        static Relay CreateFeelRig()
        {
            var r = new GameObject("MOVEFEEL").AddComponent<Relay>();
            r.playerName = "TESTER";
            r.address = "127.0.0.1";
            r.rng = new System.Random(7);
            r.starts = new[] { new Vector3(0, 0, 10), new Vector3(0, 0, -10) };
            r.nav = new ArenaNav();
            r.view = r.gameObject.AddComponent<Camera>();
            r.gunCam = r.gameObject.AddComponent<Camera>();
            r.effects = r.gameObject.AddComponent<ImpactFX>();
            r.sound = r.gameObject.AddComponent<Soundscape>();
            r.gun = new GameObject("gun").AddComponent<ViewGun>();
            r.Bind();
            r.Home();
            r.botCount = 0;
            r.Begin(true);
            r.me.Place(Vector3.zero);
            r.me.grounded = true;
            r.me.move = Vector3.zero;
            r.me.fall = 0f;
            r.me.yaw = 0f;
            r.me.pitch = 0f;
            r.me.jump.Reset();
            r.feel.Reset();
            return r;
        }

        static float MeasurePeakPitch(int gun)
        {
            var s = new FeelSpring();
            s.PunchWeapon(gun, 0f);
            float peak = 0f;
            const float dt = 1f / 240f;
            for (int i = 0; i < 240; i++)
            {
                s.Step(dt);
                float mag = -s.PitchOffset(1f);
                if (mag > peak) peak = mag;
            }
            return peak;
        }

        static int Main()
        {
            FeelCase("jump buffer triggers on landing within 110ms window", () =>
            {
                var j = new JumpAssist();
                // 空中落地前 70ms 按下跳跃，未落地时不触发
                Assert(!j.Step(false, true, 0.01f), "jumped in mid-air without ground");
                Assert(j.BufferTimer > 0.10f, "buffer timer not armed");
                for (int i = 0; i < 6; i++)
                    Assert(!j.Step(false, false, 0.01f), "premature jump during fall");
                // 第 70ms 落地瞬间自动起跳，并清零双计时器
                Assert(j.Step(true, false, 0.01f), "buffered jump failed on touchdown");
                Assert(j.BufferTimer == 0f && j.CoyoteTimer == 0f, "timers not cleared after buffered jump");
            });

            FeelCase("jump buffer expires after 110ms window", () =>
            {
                var j = new JumpAssist();
                Assert(!j.Step(false, true, 0.01f), "jumped in mid-air");
                for (int i = 0; i < 12; i++)
                    Assert(!j.Step(false, false, 0.01f), "unexpected jump while airborne");
                Assert(j.BufferTimer == 0f, "buffer did not expire after 120ms");
                Assert(!j.Step(true, false, 0.01f), "expired jump buffer fired on landing");
            });

            FeelCase("coyote time allows jump within 100ms after walking off ledge", () =>
            {
                var j = new JumpAssist();
                // 站立在平台上建立土狼时间
                Assert(!j.Step(true, false, 0.016f), "unexpected jump without press");
                Assert(Math.Abs(j.CoyoteTimer - JumpAssist.CoyoteWindow) < 1e-6f, "coyote not armed on ground");
                // 自然走下边缘 80ms 内（4 * 20ms = 80ms < 100ms）按下跳跃仍可起跳
                for (int i = 0; i < 3; i++)
                    Assert(!j.Step(false, false, 0.02f), "jumped without input");
                Assert(j.Step(false, true, 0.02f), "coyote jump rejected at 80ms off ledge");
                Assert(j.CoyoteTimer == 0f && j.BufferTimer == 0f, "coyote not cleared after trigger");
            });

            FeelCase("coyote time expires after 100ms off ledge", () =>
            {
                var j = new JumpAssist();
                Assert(!j.Step(true, false, 0.016f), "unexpected jump on ground");
                for (int i = 0; i < 5; i++)
                    Assert(!j.Step(false, false, 0.022f), "unexpected jump off ledge");
                Assert(j.CoyoteTimer == 0f, "coyote did not expire after 110ms");
                Assert(!j.Step(false, true, 0.016f), "expired coyote allowed air jump");
            });

            FeelCase("coyote time cleared immediately after active jump prevents double jump", () =>
            {
                var j = new JumpAssist();
                Assert(j.Step(true, true, 0.016f), "initial grounded jump failed");
                Assert(j.CoyoteTimer == 0f && j.BufferTimer == 0f, "coyote survived active jump");
                // 起跳后 16ms、32ms、64ms 连按空格均严禁二段跳
                Assert(!j.Step(false, true, 0.016f), "double jump triggered at 16ms");
                Assert(!j.Step(false, true, 0.016f), "double jump triggered at 32ms");
                Assert(!j.Step(false, true, 0.032f), "double jump triggered at 64ms");
            });

            FeelCase("Relay.Move integrates jump buffer on touchdown and coyote time off ledge", () =>
            {
                // 场景 A：落地前 50ms 提前按空格，落地后自动起跳
                var r = CreateFeelRig();
                var p = r.me;
                p.Place(new Vector3(0, 0.30f, 0));
                p.grounded = false;
                p.fall = -6f;
                p.jump.Reset();
                float dt = 1f / 60f;
                bool pressed = false, bounced = false;
                for (int i = 0; i < 15; i++)
                {
                    bool trigger = !pressed && i == 1;
                    if (trigger) pressed = true;
                    r.Move(p, new Intent { jump = trigger }, dt);
                    if (p.fall > 5f) { bounced = true; break; }
                }
                Assert(bounced, "Relay.Move did not trigger buffered jump on landing");

                // 场景 B：自然走下边缘 60ms 内按空格可跳，起跳后连按绝不二段跳
                var r2 = CreateFeelRig();
                var p2 = r2.me;
                r2.Move(p2, default, dt); // 在地面建立 coyote
                p2.motor.testVoid = true;
                r2.Move(p2, default, dt); // 走下边缘，grounded 变为 false
                Assert(!p2.grounded, "pilot still grounded over void");
                r2.Move(p2, default, 0.03f);
                r2.Move(p2, default, 0.03f);
                r2.Move(p2, new Intent { jump = true }, 0.02f); // 80ms 内起跳
                Assert(p2.fall > 6f, "Relay.Move failed coyote jump within 100ms");
                float afterJumpFall = p2.fall;
                r2.Move(p2, new Intent { jump = true }, dt);
                Assert(p2.fall < afterJumpFall, "Relay.Move allowed double jump right after takeoff");
            });

            FeelCase("ADS sensitivity scale is identically 1.0 at hip (ad=0)", () =>
            {
                Assert(FeelSpring.AdsSensitivityScale(68f, 68f, 0.70f, 0f) == 1f, "hip scale != 1 at matching FOV");
                Assert(FeelSpring.AdsSensitivityScale(68f, 47.6f, 0.70f, 0f) == 1f, "hip scale != 1 at zoomed FOV");
                Assert(FeelSpring.AdsSensitivityScale(85f, 55f, 0.25f, -0.5f) == 1f, "negative ad did not clamp to 1");
                Assert(FeelSpring.AdsSensitivityScale(float.NaN, float.NaN, float.NaN, 0f) == 1f, "NaN hip failed");
            });

            FeelCase("ADS sensitivity scale matches focal-length tangent ratio and is monotonic", () =>
            {
                const float baseFov = 68f, zoom = 15f, adsMult = 0.70f;
                float fovVx = FeelSpring.AdsFov(baseFov, zoom, 1f, 2); // 0.78x -> 56.3
                float fovAx = FeelSpring.AdsFov(baseFov, zoom, 1f, 0); // 1.00x -> 53.0
                float fovSg = FeelSpring.AdsFov(baseFov, zoom, 1f, 1); // 1.00x -> 53.0
                float fovMr = FeelSpring.AdsFov(baseFov, zoom, 1f, 3); // 1.36x -> 47.6

                float sVx = FeelSpring.AdsSensitivityScale(baseFov, fovVx, adsMult, 1f);
                float sAx = FeelSpring.AdsSensitivityScale(baseFov, fovAx, adsMult, 1f);
                float sSg = FeelSpring.AdsSensitivityScale(baseFov, fovSg, adsMult, 1f);
                float sMr = FeelSpring.AdsSensitivityScale(baseFov, fovMr, adsMult, 1f);

                // 精确匹配 tan(currentFov/2) / tan(baseFov/2) * adsMultiplier
                double expectedMr = Math.Tan(fovMr * Math.PI / 360.0) / Math.Tan(baseFov * Math.PI / 360.0) * adsMult;
                Assert(Math.Abs(sMr - expectedMr) < 1e-5, $"MR-12 scale {sMr} != focal ratio {expectedMr}");
                Assert(Math.Abs(sAx - sSg) < 1e-6f, "AX-30 and SG-7 identical FOV produced different scales");
                // 倍率越高（FOV 越小），灵敏度越低：MR-12 < AX-30 < VX-45 < 1.0
                Assert(sMr < sAx && sAx < sVx && sVx < 1f, $"non-monotonic ADS scales MR={sMr} AX={sAx} VX={sVx}");

                // ad 从 0 -> 1 过程严格单调递减
                float prev = 1.01f;
                for (int i = 0; i <= 10; i++)
                {
                    float ad = i / 10f;
                    float curFov = FeelSpring.AdsFov(baseFov, zoom, ad, 3);
                    float scale = FeelSpring.AdsSensitivityScale(baseFov, curFov, adsMult, ad);
                    Assert(scale < prev, $"ADS transition not monotonic at ad={ad}");
                    prev = scale;
                }

                // 当 zoomAmount=0（极简动态关闭缩放）时，焦距比为 1，退化为平滑 adsMultiplier
                float noZoom = FeelSpring.AdsSensitivityScale(baseFov, baseFov, adsMult, 1f);
                Assert(Math.Abs(noZoom - adsMult) < 1e-6f, "zero zoom did not match adsMultiplier");
            });

            FeelCase("Hookean spring punch rises to peak then returns smoothly to zero without overshoot or NaN", () =>
            {
                var s = new FeelSpring();
                s.PunchWeapon(0, 0f);
                float peak = 0f;
                int peakFrame = -1;
                bool passedPeak = false;
                float prevMag = 0f;
                const float dt = 1f / 120f;
                for (int i = 1; i <= 180; i++)
                {
                    s.Step(dt);
                    float p = s.PitchOffset(1f);
                    float y = s.YawOffset(1f);
                    float h = s.HeightOffset(1f);
                    Assert(FeelSpring.Finite(p) && FeelSpring.Finite(y) && FeelSpring.Finite(h), "spring produced NaN/Inf");
                    Assert(p <= 1e-5f, $"critically damped pitch overshot past zero: {p}");
                    float mag = -p;
                    if (mag > peak)
                    {
                        Assert(!passedPeak, "spring oscillated back up after passing peak");
                        peak = mag;
                        peakFrame = i;
                    }
                    else if (peak > 0f && mag < prevMag)
                    {
                        passedPeak = true;
                    }
                    prevMag = mag;
                }
                Assert(peak > 0.5f && peakFrame > 1 && peakFrame < 25, $"unexpected peak {peak} at frame {peakFrame}");
                Assert(passedPeak, "spring never started recovering");
                Assert(Math.Abs(s.PitchOffset(1f)) < 1e-4f && Math.Abs(s.YawOffset(1f)) < 1e-4f, "spring failed to settle to zero");

                // 极端/非法输入不产生 NaN
                s.Step(float.NaN);
                s.Step(float.PositiveInfinity);
                s.Step(-1f);
                s.AddLanding(float.NaN);
                Assert(FeelSpring.Finite(s.PitchOffset(1f)) && FeelSpring.Finite(s.HeightOffset(1f)), "NaN leaked on bad input");
            });

            FeelCase("Hookean spring is frame-rate independent across 60Hz and 240Hz", () =>
            {
                var s60 = new FeelSpring();
                var s240 = new FeelSpring();
                s60.PunchWeapon(1, 0f);
                s240.PunchWeapon(1, 0f);
                s60.AddLanding(11f);
                s240.AddLanding(11f);

                for (int i = 0; i < 3; i++) s60.Step(1f / 60f);
                for (int i = 0; i < 12; i++) s240.Step(1f / 240f);
                Assert(Math.Abs(s60.PitchOffset(1f) - s240.PitchOffset(1f)) < 1e-4f, "pitch diverged between 60Hz and 240Hz");
                Assert(Math.Abs(s60.HeightOffset(1f) - s240.HeightOffset(1f)) < 1e-4f, "height diverged between 60Hz and 240Hz");

                for (int i = 0; i < 6; i++) s60.Step(1f / 60f);
                for (int i = 0; i < 24; i++) s240.Step(1f / 240f);
                Assert(Math.Abs(s60.PitchOffset(1f) - s240.PitchOffset(1f)) < 1e-4f, "pitch diverged at 150ms");
            });

            FeelCase("all four weapons have distinct view punch signatures", () =>
            {
                float vx = MeasurePeakPitch(2);
                float ax = MeasurePeakPitch(0);
                float mr = MeasurePeakPitch(3);
                float sg = MeasurePeakPitch(1);
                Assert(vx > 0.25f && vx < ax && ax < mr && mr < sg,
                    $"weapon punch hierarchy broken: VX={vx:F3} AX={ax:F3} MR={mr:F3} SG={sg:F3}");

                // 连射水平微侧偏交替左右，避免单边飘移
                var s = new FeelSpring();
                s.PunchWeapon(0);
                s.Step(0.02f);
                float firstYaw = s.YawOffset(1f);
                for (int i = 0; i < 40; i++) s.Step(0.02f);
                s.PunchWeapon(0);
                s.Step(0.02f);
                float secondYaw = s.YawOffset(1f);
                Assert(firstYaw > 0f && secondYaw < 0f, $"yaw kick did not alternate: first={firstYaw} second={secondYaw}");
            });

            FeelCase("minimal motion (weaponMotion=0) strictly zeroes view punch and landing dip", () =>
            {
                var s = new FeelSpring();
                s.PunchWeapon(1, 0f);
                s.AddLanding(14f);
                s.Step(0.04f);
                Assert(s.PitchOffset(1f) < -1f && s.HeightOffset(1f) < -0.05f, "raw spring not active");
                Assert(s.PitchOffset(0f) == 0f && s.YawOffset(0f) == 0f && s.HeightOffset(0f) == 0f,
                    "minimal motion failed to zero FeelSpring outputs");

                // 端到端验证 Relay.Present 在 weaponMotion=0 时相机零偏移
                var r = CreateFeelRig();
                r.weaponMotion = 0f;
                r.me.gun = 1;
                r.me.pitch = 7f;
                r.me.yaw = 35f;
                r.Kick(r.me);
                r.feel.AddLanding(13f);
                r.Present(1f / 60f);
                Assert(Vector3.Distance(r.view.transform.position, r.me.Eye) == 0f, "camera position moved under minimal motion");
                Assert(r.view.transform.rotation.eulerAngles.x == 7f && r.view.transform.rotation.eulerAngles.y == 35f,
                    "camera rotation moved under minimal motion");
            });

            FeelCase("landing dip threshold ignores low drops and triggers on high-platform impact", () =>
            {
                var s = new FeelSpring();
                Assert(!s.AddLanding(0f), "zero speed triggered landing");
                Assert(!s.AddLanding(2.6f), "ground rest fall triggered landing");
                Assert(!s.AddLanding(FeelSpring.LandingSpeedThreshold), "exact threshold triggered landing");
                s.Step(0.04f);
                Assert(s.HeightOffset(1f) == 0f, "sub-threshold landing moved height spring");

                var low = new FeelSpring();
                var high = new FeelSpring();
                Assert(low.AddLanding(8.0f), "8 m/s impact did not trigger landing dip");
                Assert(high.AddLanding(13.0f), "13 m/s impact did not trigger landing dip");
                low.Step(0.05f);
                high.Step(0.05f);
                float dipLow = -low.HeightOffset(1f);
                float dipHigh = -high.HeightOffset(1f);
                Assert(dipLow > 0.01f && dipHigh > dipLow, $"landing dip did not scale: low={dipLow} high={dipHigh}");

                for (int i = 0; i < 60; i++) high.Step(1f / 60f);
                Assert(Math.Abs(high.HeightOffset(1f)) < 1e-4f, "landing dip did not recover to zero");
            });

            FeelCase("Relay.Kick and Relay.Present apply visual view punch without mutating me.pitch or me.yaw", () =>
            {
                var r = CreateFeelRig();
                r.weaponMotion = 0.65f;
                r.me.gun = 1; // SG-7
                r.me.pitch = 4.5f;
                r.me.yaw = 120f;
                r.Kick(r.me);
                r.Present(1f / 60f);
                Assert(r.me.pitch == 4.5f && r.me.yaw == 120f, "view punch mutated logical me.pitch/me.yaw");
                float visualPitch = r.view.transform.rotation.eulerAngles.x;
                Assert(visualPitch < 4.5f - 0.5f, $"visual pitch did not kick upward: {visualPitch}");
                // 持续回正后视觉视角回到逻辑视角
                for (int i = 0; i < 90; i++) r.Present(1f / 60f);
                Assert(Math.Abs(r.view.transform.rotation.eulerAngles.x - 4.5f) < 1e-3f, "visual pitch failed to settle back");
                Assert(r.me.pitch == 4.5f && r.me.yaw == 120f, "logical aim drifted during recovery");
            });

            FeelCase("Relay.Move high-platform landing dips camera height then smoothly recovers", () =>
            {
                var r = CreateFeelRig();
                r.weaponMotion = 0.8f;
                var p = r.me;
                p.Place(new Vector3(0, 3.0f, 0));
                p.grounded = false;
                p.fall = 0f;
                float dt = 1f / 60f;
                bool touched = false;
                for (int i = 0; i < 60; i++)
                {
                    r.Move(p, default, dt);
                    if (p.grounded) { touched = true; break; }
                }
                Assert(touched, "pilot did not land from 3m platform");
                r.Present(dt);
                float dippedY = r.view.transform.position.y;
                Assert(dippedY < p.Eye.y - 0.01f, $"camera did not dip on 3m landing: cam={dippedY} eye={p.Eye.y}");
                for (int i = 0; i < 60; i++) r.Present(dt);
                Assert(Math.Abs(r.view.transform.position.y - p.Eye.y) < 1e-3f, "camera height dip did not recover");
            });

            FeelCase("FreshLife resets JumpAssist timers and FeelSpring offsets", () =>
            {
                var r = CreateFeelRig();
                r.weaponMotion = 1f;
                r.me.jump.Step(false, true, 0.01f);
                r.Kick(r.me);
                r.feel.AddLanding(12f);
                r.feel.Step(0.04f);
                Assert(r.me.jump.BufferTimer > 0f && r.feel.PitchOffset(1f) < 0f && r.feel.HeightOffset(1f) < 0f,
                    "pre-respawn state not armed");
                r.FreshLife(r.me);
                Assert(r.me.jump.BufferTimer == 0f && r.me.jump.CoyoteTimer == 0f, "FreshLife left JumpAssist timers");
                Assert(r.feel.PitchOffset(1f) == 0f && r.feel.YawOffset(1f) == 0f && r.feel.HeightOffset(1f) == 0f,
                    "FreshLife left FeelSpring offsets");
            });

            FeelCase("HE-1 explosion shake attenuates by distance and zeroes at weaponMotion=0", () =>
            {
                var far = new FeelSpring();
                Assert(!far.AddExplosionShake(FeelSpring.ExplosionShakeRadius), "exact radius should not trigger shake");
                Assert(!far.AddExplosionShake(20f), "outside radius should not trigger shake");
                Assert(!far.AddExplosionShake(float.NaN), "NaN distance should not trigger shake");

                var near = new FeelSpring();
                var mid = new FeelSpring();
                Assert(near.AddExplosionShake(2f), "near explosion should trigger shake");
                Assert(mid.AddExplosionShake(8f), "mid explosion should trigger shake");
                near.Step(0.05f);
                mid.Step(0.05f);
                Assert(Math.Abs(near.PitchOffset(1f)) > Math.Abs(mid.PitchOffset(1f)),
                    "near explosion shake should exceed mid distance shake");
                Assert(near.PitchOffset(0f) == 0f && near.YawOffset(0f) == 0f && near.HeightOffset(0f) == 0f,
                    "weaponMotion=0 must zero out explosion shake completely");
                for (int i = 0; i < 60; i++) near.Step(1f / 60f);
                Assert(Math.Abs(near.PitchOffset(1f)) < 0.01f && Math.Abs(near.HeightOffset(1f)) < 0.002f,
                    "explosion shake did not settle cleanly");
            });

            FeelCase("slide triggers from sprint crouch and decays smoothly", () =>
            {
                SlideAssist s = default;
                bool started = s.Step(true, true, false, 0f, 8.5f, 0.016f, out float v0);
                Assert(started && s.Active && v0 > 10.5f && v0 <= SlideAssist.StartSpeed + 1e-4f,
                    "slide did not start with burst speed, v0=" + v0);
                float prev = v0;
                for (int i = 0; i < 20; i++)
                {
                    s.Step(true, true, false, 0f, prev, 0.016f, out float v);
                    Assert(v <= prev + 1e-4f, "slide speed did not decay monotonically");
                    prev = v;
                }
                for (int i = 0; i < 20; i++) s.Step(true, true, false, 0f, prev, 0.016f, out _);
                Assert(!s.Active, "slide did not finish after duration");
            });

            FeelCase("slide respects cooldown and cancels cleanly on jump", () =>
            {
                SlideAssist s = default;
                Assert(s.Step(true, true, false, 8.5f, 0f, 0.016f, out _), "initial slide should trigger");
                Assert(s.Active, "slide should be active");
                s.Step(true, true, true, 8.5f, 0f, 0.016f, out float afterJump);
                Assert(!s.Active && afterJump == 0f, "jump should cancel active slide immediately");
                s.Step(true, false, false, 8.5f, 0f, 0.016f, out _);
                bool duringCooldown = s.Step(true, true, false, 8.5f, 0f, 0.016f, out _);
                Assert(!duringCooldown && !s.Active, "slide should not re-trigger during cooldown");
                for (int i = 0; i < 80; i++) s.Step(true, false, false, 8.5f, 0f, 0.02f, out _);
                Assert(s.Step(true, true, false, 8.5f, 0f, 0.016f, out _), "slide should trigger again after cooldown");
            });

            FeelCase("slide kick respects zero weaponMotion accessibility", () =>
            {
                var spring = new FeelSpring();
                spring.AddSlideKick();
                spring.Step(0.03f);
                Assert(spring.HeightOffset(1f) < -0.01f && spring.PitchOffset(1f) > 0.1f,
                    "slide kick should produce subtle dip and pitch tilt at full motion");
                Assert(spring.HeightOffset(0f) == 0f && spring.PitchOffset(0f) == 0f,
                    "slide kick must zero out when weaponMotion == 0");
            });

            FeelCase("slide jump grants 1.14x momentum carry clamped to max", () =>
            {
                SlideAssist s = default;
                Assert(s.Step(true, true, false, 8.5f, 0f, 0.016f, out _), "slide should start");
                s.Step(true, true, true, 8.5f, 0f, 0.016f, out float afterJump);
                Assert(!s.Active && afterJump == 0f && s.JustSlideJumped, "jump should trigger slide-jump state");
                Assert(s.JumpBoostSpeed > SlideAssist.StartSpeed && s.JumpBoostSpeed <= SlideAssist.MaxJumpBoostSpeed + 1e-4f,
                    "slide-jump speed should carry 1.14x momentum clamped to MaxJumpBoostSpeed, got=" + s.JumpBoostSpeed);
            });

            FeelCase("slide tolerates brief micro-airborne slope bump within grace window", () =>
            {
                SlideAssist s = default;
                Assert(s.Step(true, true, false, 0f, 8.5f, 0.016f, out _), "slide should start");
                s.Step(false, true, false, 0f, 10f, 0.03f, out float v1);
                Assert(s.Active && v1 > SlideAssist.EndSpeed, "brief 30ms airborne bump must not cancel slide");
                s.Step(true, true, false, 0f, 9f, 0.016f, out _);
                Assert(s.Active, "re-grounding resets grace window and keeps slide alive");
                s.Step(false, true, false, 0f, 9f, 0.10f, out float v2);
                Assert(!s.Active && v2 == 0f, "sustained airborne > 80ms should end slide");
            });

            FeelCase("slide visuals zero out under ADS or zero weaponMotion", () =>
            {
                var spring = new FeelSpring();
                for (int i = 0; i < 10; i++) spring.StepSlideVisuals(true, 1.2f, 0.016f);
                Assert(spring.SlideBlend > 0.8f, "slideBlend should ramp quickly");
                Assert(spring.SlideFovOffset(1f, 0f) > 3.0f && spring.SlideRollOffset(1f, 0f) > 2.0f,
                    "hip-fire slide should produce positive FOV boost and camera roll");
                Assert(spring.SlideFovOffset(1f, 1f) == 0f && spring.SlideRollOffset(1f, 1f) == 0f,
                    "full ADS must zero out slide FOV boost and roll");
                Assert(spring.SlideFovOffset(0f, 0f) == 0f && spring.SlideRollOffset(0f, 0f) == 0f,
                    "weaponMotion == 0 must zero out slide FOV boost and roll");
            });

            FeelCase("Slide 2.0 slide-jump applies 1.14x boost clamped to 12.2 max and clears flag next step", () =>
            {
                SlideAssist s = default;
                Assert(s.Step(true, true, false, 0f, 8.5f, 0.016f, out _), "slide failed to start");
                s.Step(true, true, true, 0f, 11f, 0f, out float vImmediate);
                Assert(!s.Active && vImmediate == 0f && s.JustSlideJumped, "immediate slide-jump did not end slide cleanly");
                Assert(Math.Abs(s.JumpBoostSpeed - SlideAssist.MaxJumpBoostSpeed) < 1e-4f,
                    "expected 12.2 cap on early slide-jump, got " + s.JumpBoostSpeed);

                SlideAssist mid = default;
                Assert(mid.Step(true, true, false, 0f, 8.5f, 0.016f, out _), "mid slide failed to start");
                for (int i = 0; i < 6; i++)
                    mid.Step(true, true, false, 0f, 9.5f, 0.01f, out _);
                float t = Math.Max(0f, Math.Min(1f, mid.Remaining / SlideAssist.Duration));
                float curExpected = SlideAssist.EndSpeed + (SlideAssist.StartSpeed - SlideAssist.EndSpeed) * (t * t);
                Assert(curExpected > 8.5f && curExpected * SlideAssist.JumpBoostFactor < SlideAssist.MaxJumpBoostSpeed,
                    "test setup did not land below boost cap: cur=" + curExpected);
                Assert(!mid.Step(true, true, true, 0f, curExpected, 0.016f, out float outSpeed) && outSpeed == 0f,
                    "mid slide-jump returned active slide speed");
                float expectedBoost = Math.Min(curExpected * SlideAssist.JumpBoostFactor, SlideAssist.MaxJumpBoostSpeed);
                Assert(mid.JustSlideJumped && !mid.Active && Math.Abs(mid.JumpBoostSpeed - expectedBoost) < 1e-3f,
                    $"expected boost {expectedBoost}, got {mid.JumpBoostSpeed}");
                mid.Step(false, false, false, 0f, expectedBoost, 0.016f, out _);
                Assert(!mid.JustSlideJumped && mid.JumpBoostSpeed == 0f, "slide-jump flag/speed leaked into next frame");
            });

            FeelCase("Slide 2.0 FOV/Roll/Kick and Relay camera strictly zero under weaponMotion=0 and full ADS", () =>
            {
                var s = new FeelSpring();
                for (int i = 0; i < 12; i++) s.StepSlideVisuals(true, 1.2f, 1f / 60f);
                s.AddSlideKick();
                s.Step(0.04f);
                Assert(s.SlideBlend > 0.8f && s.SlideFovOffset(1f, 0f) > 3f && s.SlideRollOffset(1f, 0f) != 0f,
                    "slide visual offsets should be non-zero at full motion");
                Assert(s.SlideFovOffset(0f, 0f) == 0f && s.SlideRollOffset(0f, 0f) == 0f,
                    "slide FOV/Roll must be exactly 0 when weaponMotion == 0");
                Assert(s.PitchOffset(0f) == 0f && s.HeightOffset(0f) == 0f,
                    "slide kick pitch/height must be exactly 0 when weaponMotion == 0");
                Assert(s.SlideFovOffset(1f, 1f) == 0f && s.SlideRollOffset(1f, 1f) == 0f,
                    "slide FOV/Roll must be exactly 0 at full ADS");

                var r = CreateFeelRig();
                r.weaponMotion = 0f;
                r.me.gun = 0;
                r.me.pitch = 0f;
                r.me.yaw = 0f;
                r.me.slide.Step(true, true, false, 0f, 8.5f, 0.016f, out _);
                Assert(r.me.slide.Active, "rig slide did not activate");
                for (int i = 0; i < 10; i++)
                {
                    r.Present(1f / 60f);
                    float baseAds = FeelSpring.AdsFov(r.baseFov, r.zoomAmount, r.ad, r.me.gun, r.WeaponOpticOf(r.me.gun));
                    Assert(Math.Abs(r.view.fieldOfView - Mathf.Clamp(baseAds, 18f, 120f)) < 1e-4f,
                        $"camera FOV changed under weaponMotion=0: {r.view.fieldOfView} vs {baseAds}");
                    Assert(r.view.transform.rotation.eulerAngles.z == 0f,
                        "camera roll non-zero under weaponMotion=0: " + r.view.transform.rotation.eulerAngles.z);
                    Assert(Math.Abs(r.view.transform.position.y - r.me.Eye.y) < 1e-4f,
                        "camera height dipped under weaponMotion=0");
                }
            });

            FeelCase("Slide 2.0 SlideAssist and FeelSpring survive zero, huge, negative, NaN and Inf dt", () =>
            {
                float[] badDts = { 0f, 1e-5f, 0.25f, 5f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
                SlideAssist s = default;
                Assert(s.Step(true, true, false, 0f, 8.5f, 0.016f, out _), "dt test slide failed to start");
                for (int round = 0; round < 50; round++)
                {
                    foreach (float dt in badDts)
                    {
                        s.Step(round % 7 != 0, true, false, 0f, 8.5f, dt, out float v);
                        Assert(FeelSpring.Finite(v) && v >= 0f && v <= SlideAssist.StartSpeed + 1e-3f,
                            "slide speed invalid at dt=" + dt + ": " + v);
                        Assert(FeelSpring.Finite(s.Remaining) && s.Remaining >= 0f && s.Remaining <= SlideAssist.Duration + 1e-5f,
                            "slide Remaining invalid at dt=" + dt + ": " + s.Remaining);
                        Assert(FeelSpring.Finite(s.Cooldown) && s.Cooldown >= 0f && s.Cooldown <= SlideAssist.CooldownDuration + 1e-5f,
                            "slide Cooldown invalid at dt=" + dt + ": " + s.Cooldown);
                    }
                }

                SlideAssist cd = default;
                cd.Step(true, true, false, 0f, 8.5f, 0.016f, out _);
                cd.Step(true, true, true, 0f, 10f, 0.016f, out _);
                for (int i = 0; i < 1000; i++)
                    cd.Step(true, false, false, 0f, 8.5f, i % 2 == 0 ? float.NaN : float.PositiveInfinity, out _);
                for (int i = 0; i < 5; i++) cd.Step(true, false, false, 0f, 8.5f, 0.25f, out _);
                Assert(cd.Cooldown == 0f, "cooldown deadlocked or failed to finish after normal dt steps");

                var fs = new FeelSpring();
                fs.AddSlideKick();
                fs.StepSlideVisuals(true, 1f, 0.25f);
                foreach (float dt in badDts)
                {
                    fs.Step(dt);
                    fs.StepSlideVisuals(false, 0f, dt);
                    Assert(FeelSpring.Finite(fs.PitchOffset(1f)) && FeelSpring.Finite(fs.HeightOffset(1f)) &&
                           FeelSpring.Finite(fs.SlideBlend) && FeelSpring.Finite(fs.SlideFovOffset(1f, 0f)) &&
                           FeelSpring.Finite(fs.SlideRollOffset(1f, 0f)),
                        "FeelSpring produced NaN/Inf for dt=" + dt);
                }
            });

            FeelCase("crosshair geometry is strictly pixel-symmetric and style 3 is upright T", () =>
            {
                float[] scales = { 0.5f, 2f / 3f, 0.8889f, 1.0f, 1.3333f, 1.5f };
                float[] sizes = { 0.65f, 1.0f, 1.35f, 1.8f };
                foreach (float sc in scales)
                {
                    foreach (float sz in sizes)
                    {
                        for (int style = 0; style < 5; style++)
                        {
                            var g = HudSizing.ComputeCrosshairGeometry(720.3f, 450.7f, 6f * sz, sz, sc, style);
                            if (g.HasLeft && g.HasRight)
                            {
                                float lCy = g.Left.Y + g.Left.H * 0.5f;
                                float rCy = g.Right.Y + g.Right.H * 0.5f;
                                Assert(Math.Abs(lCy - g.Cy) < 5e-4f && Math.Abs(rCy - g.Cy) < 5e-4f,
                                    $"L/R vertical misalignment at sc={sc} sz={sz} style={style}: lCy={lCy} rCy={rCy} cy={g.Cy}");
                                float lGap = g.Cx - (g.Left.X + g.Left.W);
                                float rGap = g.Right.X - g.Cx;
                                Assert(Math.Abs(lGap - rGap) < 5e-4f,
                                    $"L/R gap asymmetry at sc={sc} sz={sz} style={style}: lGap={lGap} rGap={rGap}");
                            }
                            if (g.HasTop && g.HasBottom)
                            {
                                float tCx = g.Top.X + g.Top.W * 0.5f;
                                float bCx = g.Bottom.X + g.Bottom.W * 0.5f;
                                Assert(Math.Abs(tCx - g.Cx) < 5e-4f && Math.Abs(bCx - g.Cx) < 5e-4f,
                                    $"T/B horizontal misalignment at sc={sc} sz={sz} style={style}: tCx={tCx} bCx={bCx} cx={g.Cx}");
                                float tGap = g.Cy - (g.Top.Y + g.Top.H);
                                float bGap = g.Bottom.Y - g.Cy;
                                Assert(Math.Abs(tGap - bGap) < 5e-4f,
                                    $"T/B gap asymmetry at sc={sc} sz={sz} style={style}: tGap={tGap} bGap={bGap}");
                            }
                            if (g.HasDot)
                            {
                                float dCx = g.Dot.X + g.Dot.W * 0.5f;
                                float dCy = g.Dot.Y + g.Dot.H * 0.5f;
                                Assert(Math.Abs(dCx - g.Cx) < 5e-4f && Math.Abs(dCy - g.Cy) < 5e-4f,
                                    $"dot center misaligned at sc={sc} sz={sz} style={style}: ({dCx},{dCy}) vs ({g.Cx},{g.Cy})");
                            }
                            if (style == 3)
                            {
                                Assert(g.HasLeft && g.HasRight && !g.HasTop && g.HasBottom,
                                    "style 3 must be upright T (left/right/bottom only, no top arm)");
                                float bCx = g.Bottom.X + g.Bottom.W * 0.5f;
                                Assert(Math.Abs(bCx - g.Cx) < 5e-4f && g.Bottom.Y > g.Cy,
                                    "T crosshair stem must be centered below cy");
                            }
                            if (style == 1)
                                Assert(!g.HasLeft && !g.HasRight && !g.HasTop && !g.HasBottom && !g.HasRing && g.HasDot,
                                    "style 1 must be dot only");
                            if (style == 2)
                                Assert(g.HasLeft && g.HasRight && g.HasTop && g.HasBottom && !g.HasDot,
                                    "style 2 must be hollow cross");
                            if (style == 4)
                                Assert(g.HasRing && g.HasDot && !g.HasLeft && !g.HasRight && !g.HasTop && !g.HasBottom,
                                    "style 4 must be ring + dot");
                        }
                    }
                }
            });

            FeelCase("per-weapon ballistics differentiate recoil, spread, air penalty and recovery", () =>
            {
                // 全部 6 把热兵器首发固定偏移恒为 0；MR-12 / SR-9 开镜静止首发零散布
                for (int w = 0; w < 6; w++)
                {
                    FeelSpring.ComputeShotPattern(w, 0, 0f, true, false, true, 0f, out float sp, out float rp, out float ry);
                    Assert(rp == 0f && ry == 0f, $"weapon {w} first shot had non-zero recoil offset ({rp},{ry})");
                    if (w == 3 || w == 4)
                        Assert(sp == 0f, $"precision weapon {w} ADS grounded first shot spread must be 0, got {sp}");
                }

                // 满热连射特性对比：AX-30 垂直爬升 > VX-45；VX-45 水平横摆 > AX-30；MR-12 垂直上飘 > AX-30
                FeelSpring.ComputeShotPattern(0, 6, 1f, false, false, true, 0f, out float axSp, out float axP, out float axY);
                FeelSpring.ComputeShotPattern(2, 6, 1f, false, false, true, 0f, out float vxSp, out float vxP, out float vxY);
                FeelSpring.ComputeShotPattern(3, 4, 1f, false, false, true, 0f, out _, out float mrP, out _);
                Assert(axP < vxP, $"AX-30 vertical climb ({axP}) must exceed VX-45 ({vxP})");
                Assert(Math.Abs(vxY) > Math.Abs(axY), $"VX-45 horizontal sway ({vxY}) must exceed AX-30 ({axY})");
                Assert(mrP < axP, $"MR-12 rapid fire climb ({mrP}) must exceed AX-30 ({axP})");
                Assert(vxSp > axSp, $"VX-45 full-heat spread ({vxSp}) must exceed AX-30 ({axSp})");

                // 移动与跳跃惩罚差异：VX-45 < AX-30 < SR-9
                var bVx = FeelSpring.GetBallistics(2);
                var bAx = FeelSpring.GetBallistics(0);
                var bMr = FeelSpring.GetBallistics(3);
                var bSr = FeelSpring.GetBallistics(4);
                Assert(bVx.MoveSpread < bAx.MoveSpread && bAx.MoveSpread < bSr.MoveSpread, "move spread hierarchy broken");
                Assert(bVx.AirSpread < bAx.AirSpread && bAx.AirSpread < bMr.AirSpread && bMr.AirSpread < bSr.AirSpread, "air spread hierarchy broken");

                // 开镜与下蹲严格减后坐与减散布
                FeelSpring.ComputeShotPattern(0, 5, 0.8f, true, false, true, 0f, out float adsSp, out float adsP, out float adsY);
                FeelSpring.ComputeShotPattern(0, 5, 0.8f, false, false, true, 0f, out float hipSp, out float hipP, out float hipY);
                FeelSpring.ComputeShotPattern(0, 5, 0.8f, false, true, true, 0f, out float crSp, out float crP, out float crY);
                Assert(adsSp < hipSp && Math.Abs(adsP) < Math.Abs(hipP) && Math.Abs(adsY) < Math.Abs(hipY), "ADS must reduce spread and recoil");
                Assert(crSp < hipSp && Math.Abs(crP) < Math.Abs(hipP) && Math.Abs(crY) < Math.Abs(hipY), "crouch must reduce spread and recoil");
                Assert(bAx.HeatDecayPerSec > 0f && FeelSpring.GetBallistics(5).HeatDecayPerSec > bAx.HeatDecayPerSec,
                    "pistol must recover faster than rifle");

                // 连射视觉冲量严格随热度递增，且 heat=0 保持基准
                var s0 = new FeelSpring(); s0.PunchWeapon(2, 0f, 0f, 0f);
                var s1 = new FeelSpring(); s1.PunchWeapon(2, 0f, 0f, 1f);
                s0.Step(0.02f); s1.Step(0.02f);
                Assert(Math.Abs(s1.YawOffset(1f)) > Math.Abs(s0.YawOffset(1f)), "VX-45 visual yaw kick must intensify with heat");
            });

            Console.WriteLine("MOVEFEEL CASES " + feelRan + " PASS " + (feelRan - feelFailed) + " FAIL " + feelFailed);
            return feelFailed == 0 ? 0 : 1;
        }
    }
}
