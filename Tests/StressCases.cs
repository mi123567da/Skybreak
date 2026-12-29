// Compiled by RunStress.ps1 alongside unmodified source copies and Fixture.cs.
// Never import this file into Game/Assets.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        static int stressRan, stressFailed;

        static readonly Vector3[] StressSpawns =
        {
            new Vector3(0, 0, 12),
            new Vector3(0, 0, -12),
            new Vector3(12, 0, 0),
            new Vector3(-12, 0, 0),
            new Vector3(9, 0, 9),
            new Vector3(-9, 0, 9),
            new Vector3(9, 0, -9),
            new Vector3(-9, 0, -9)
        };

        static void StressCheck(bool condition, string why)
        {
            if (!condition) throw new Exception(why);
        }

        static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        static void StressCase(string label, Action run)
        {
            stressRan++;
            Time.unscaledTime = 1f;
            Time.deltaTime = 1f / 60f;
            Physics.wall = float.PositiveInfinity;
            UnityEngine.Random.testSpread = Vector2.zero;
            try
            {
                run();
                Console.WriteLine("PASS " + label);
            }
            catch (Exception e)
            {
                stressFailed++;
                Console.WriteLine("FAIL " + label + " | " + e.GetType().Name + " " + e.Message);
            }
        }

        static Relay StressCreate(string name, int seed = 42)
        {
            var r = new GameObject(name).AddComponent<Relay>();
            r.playerName = name;
            r.address = "127.0.0.1";
            r.rng = new System.Random(seed);
            r.starts = (Vector3[])StressSpawns.Clone();
            r.nav = new ArenaNav();
            r.view = r.gameObject.AddComponent<Camera>();
            r.gunCam = r.gameObject.AddComponent<Camera>();
            r.effects = r.gameObject.AddComponent<ImpactFX>();
            r.sound = r.gameObject.AddComponent<Soundscape>();
            r.gun = new GameObject("gun").AddComponent<ViewGun>();
            r.Bind();
            r.Home();
            return r;
        }

        static Relay StressHost(int bots = 0, int goal = 12, int seed = 42)
        {
            var h = StressCreate("HOST", seed);
            h.botCount = bots;
            h.Begin(true,goal);
            return h;
        }

        static void FlushClientToHost(Relay c, Relay h, int peer)
        {
            foreach (var frame in c.wire.sent)
                h.wire.incoming.Enqueue((peer, frame.data));
            c.wire.sent.Clear();
        }

        static void FlushHostToClients(Relay h, IEnumerable<(int peer, Relay client)> clients)
        {
            var map = new Dictionary<int, Relay>();
            foreach (var pair in clients) map[pair.peer] = pair.client;
            foreach (var frame in h.wire.sent)
            {
                if (map.TryGetValue(frame.peer, out var target) && target.wire != null)
                    target.wire.incoming.Enqueue((0, frame.data));
            }
            h.wire.sent.Clear();
        }

        static void DeliverClient(Relay h, Relay c, int peer)
        {
            foreach (var frame in h.wire.sent)
                if (frame.peer == peer) c.wire.incoming.Enqueue((0, frame.data));
            h.wire.sent.RemoveAll(frame => frame.peer == peer);
            c.NetworkTick();
        }

        static void DeliverHost(Relay c, Relay h, int peer)
        {
            FlushClientToHost(c, h, peer);
            h.NetworkTick();
        }

        static Relay StressAttach(Relay h, int peer, string name = null, int seed = 100, Relay existing = null)
        {
            var c = existing ?? StressCreate(name ?? ("GUEST" + peer), seed + peer);
            if (existing != null) c.playerName = name ?? c.playerName;
            c.Join();
            c.wire.incoming.Enqueue((0, Array.Empty<byte>()));
            c.NetworkTick();
            DeliverHost(c, h, peer);
            DeliverClient(h, c, peer);
            StressCheck(c.client && c.me != null && h.ByPeer(peer) != null && c.me.id == h.ByPeer(peer).id,
                $"attach failed for peer {peer}");
            return c;
        }

        static void AssertRelayInvariants(Relay r, string ctx, bool requireFull = false)
        {
            StressCheck(r != null, ctx + ": relay null");
            StressCheck(IsFinite(r.remaining) && r.remaining >= 0, ctx + ": invalid remaining=" + r.remaining);
            StressCheck(IsFinite(r.ad) && IsFinite(r.swapDelay) && IsFinite(r.packetTimer), ctx + ": non-finite timer");
            StressCheck(IsFinite(r.focusPhase) && IsFinite(r.respawnFade) && IsFinite(r.damageFx) &&
                        IsFinite(r.fragFx) && IsFinite(r.hitFx) && IsFinite(r.hurtAngle) &&
                        IsFinite(r.readyNotice) && IsFinite(r.predictedShot) && IsFinite(r.aimBloom),
                ctx + ": non-finite fx/recoil state");
            StressCheck(IsFinite(r.view.fieldOfView) && IsFinite(r.gunCam.fieldOfView) &&
                        IsFinite(r.view.transform.position), ctx + ": non-finite camera");
            StressCheck(r.roster.Count <= Capacity, ctx + ": roster overflow " + r.roster.Count);
            if (requireFull)
                StressCheck(r.roster.Count == Capacity, ctx + ": expected 8 seats, got " + r.roster.Count);

            if (r.playing)
                StressCheck(r.me != null && r.roster.Contains(r.me), ctx + ": missing local pilot me");

            var ids = new HashSet<int>();
            var names = new HashSet<string>();
            foreach (var p in r.roster)
            {
                StressCheck(p != null && p.body != null && !p.body.gameObject.removed, ctx + ": removed pilot in roster");
                StressCheck(ids.Add(p.id), ctx + ": duplicate pilot id " + p.id);
                StressCheck(names.Add(p.name), ctx + ": duplicate pilot name " + p.name);

                StressCheck(IsFinite(p.Pos) && IsFinite(p.targetPos) && IsFinite(p.move) && IsFinite(p.correction),
                    ctx + $": non-finite vector on pilot {p.id}");
                StressCheck(IsFinite(p.yaw) && IsFinite(p.pitch) && IsFinite(p.targetYaw) && IsFinite(p.targetPitch) &&
                            IsFinite(p.fall) && IsFinite(p.cool) && IsFinite(p.shield) && IsFinite(p.respawn) &&
                            IsFinite(p.reload) && IsFinite(p.sinceHurt) && IsFinite(p.pace) && IsFinite(p.steps) &&
                            IsFinite(p.lastPacket),
                    ctx + $": non-finite scalar on pilot {p.id}");

                StressCheck(p.hp >= 0 && p.hp <= 100, ctx + $": hp out of range {p.hp} on pilot {p.id}");
                StressCheck(p.kills >= 0 && p.deaths >= 0 && p.streak >= 0 && p.life >= 1,
                    ctx + $": invalid score/life on pilot {p.id} k={p.kills} d={p.deaths} life={p.life}");
                StressCheck(p.gun >= 0 && p.gun < Weapons, ctx + $": invalid gun {p.gun} on pilot {p.id}");
                for (int w = 0; w < Weapons; w++)
                {
                    StressCheck(p.clip[w] >= 0 && p.clip[w] <= Mag[w],
                        ctx + $": clip[{w}]={p.clip[w]} out of [0,{Mag[w]}] on pilot {p.id}");
                    StressCheck(p.stock[w] >= 0 && p.stock[w] <= 5 * Mag[w],
                        ctx + $": stock[{w}]={p.stock[w]} out of [0,{5 * Mag[w]}] on pilot {p.id}");
                }

                if (p.brain != null && p.brain.target != null)
                {
                    StressCheck(r.roster.Contains(p.brain.target),
                        ctx + $": orphan brain.target {p.brain.target.id} on pilot {p.id}");
                    StressCheck(!p.brain.target.body.gameObject.removed,
                        ctx + $": removed brain.target body on pilot {p.id}");
                }

                if (p == r.me)
                {
                    StressCheck(p.rig == null, ctx + ": local me should not have third-person rig");
                    if (r.playing)
                        StressCheck(p.motor.enabled == p.Alive, ctx + ": local motor/alive mismatch");
                }
                else
                {
                    StressCheck(p.rig != null, ctx + $": remote/bot pilot {p.id} missing rig");
                    if (r.hosting && r.playing)
                        StressCheck(p.motor.enabled == p.Alive, ctx + $": host pilot {p.id} motor/alive mismatch");
                    if (r.client && r.playing)
                        StressCheck(!p.motor.enabled, ctx + $": client remote pilot {p.id} motor enabled");
                }
            }
        }

        static Intent BuildChaoticIntent(Relay r, int tick, int slotSeed)
        {
            var mePilot = r.me;
            int phaseStep = (tick + slotSeed * 13);
            int gun = (phaseStep / 37) % Weapons;
            // Periodic rapid multi-weapon swap chaos window
            if (tick >= 600 && tick < 640) gun = (tick + slotSeed) % Weapons;

            float yaw = (phaseStep * 17f) % 360f;
            float pitch = Mathf.Sin(phaseStep * 0.19f) * 35f;

            // Aim directly at an alive rival on most frames so real hits, kills, and respawns happen.
            Pilot target = null;
            float bestDist = float.MaxValue;
            foreach (var other in r.roster)
            {
                if (other == mePilot || !other.Alive) continue;
                float d = (other.Pos - mePilot.Pos).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    target = other;
                }
            }
            if (target != null && (phaseStep % 11) != 0)
            {
                Vector3 aimDir = (target.Eye - Vector3.up * 0.25f) - mePilot.Eye;
                if (aimDir.sqrMagnitude > 0.01f)
                {
                    var angles = Quaternion.LookRotation(aimDir).eulerAngles;
                    yaw = angles.y;
                    pitch = Mathf.Clamp(Mathf.DeltaAngle(0, angles.x), -85f, 85f);
                }
            }

            float moveAng = (phaseStep * 0.13f);
            Vector2 axis = new Vector2(Mathf.Cos(moveAng), Mathf.Sin(moveAng));
            if (phaseStep % 29 < 10) axis = new Vector2(0, 1);
            if (phaseStep % 41 == 0) axis = Vector2.zero;
            axis = Vector2.ClampMagnitude(axis, 1f);

            bool focus = (phaseStep % 19) < 6;
            bool sprint = axis.y > 0.1f && !focus && (phaseStep % 17) < 9;
            bool jump = (phaseStep % 43) == 0;
            bool reload = (phaseStep % 53) == 0 ||
                          (mePilot.clip[gun] > 0 && mePilot.clip[gun] <= Mag[gun] / 3 && (phaseStep % 23) == 0);
            bool attack = gun == 3
                ? (tick % 2) == 0 // MR-12 semi-auto rapid tap
                : (phaseStep % 27) < 22;

            return new Intent
            {
                axis = axis,
                yaw = yaw,
                pitch = pitch,
                gun = gun,
                sprint = sprint,
                focus = focus,
                jump = jump,
                attack = attack,
                reload = reload
            };
        }

        // Mirrors Relay.Update() for a connected client while injecting deterministic high-intensity Intent.
        static void StepClientWithIntent(Relay c, Intent input, float dt)
        {
            if (c.phase != Phase.Match)
            {
                c.Update();
                return;
            }
            c.NetworkTick();
            if (c.phase != Phase.Match || !c.client || c.me == null) return;

            c.respawnFade = Mathf.Max(0, c.respawnFade - dt);
            c.swapDelay -= dt;
            c.aimBloom = Mathf.Max(0, c.aimBloom - dt * 3);
            c.damageFx -= dt;
            c.fragFx -= dt;
            c.hitFx -= dt;
            c.readyNotice -= dt;
            c.remaining = Mathf.Max(0, c.remaining - Time.deltaTime);

            if (c.me.Alive)
            {
                c.Move(c.me, input, dt);
                input = c.PredictEffects(c.me, input, dt);
            }
            c.Submit(input);
            foreach (var p in c.roster)
            {
                if (p == c.me) continue;
                p.body.position = Vector3.Lerp(p.Pos, p.targetPos, 1 - Mathf.Exp(-dt * 21));
                p.yaw = Mathf.LerpAngle(p.yaw, p.targetYaw, 1 - Mathf.Exp(-dt * 21));
                p.pitch = Mathf.LerpAngle(p.pitch, p.targetPitch, 1 - Mathf.Exp(-dt * 21));
            }
            c.Present(dt);
        }

        // Mirrors Relay.Update() for the listen-server host while injecting deterministic host Intent.
        static void StepHostWithIntent(Relay h, Intent hostInput, float dt)
        {
            if (h.phase != Phase.Match)
            {
                h.Update();
                return;
            }
            h.NetworkTick();
            if (h.phase != Phase.Match) return;

            h.respawnFade = Mathf.Max(0, h.respawnFade - dt);
            h.swapDelay -= dt;
            h.aimBloom = Mathf.Max(0, h.aimBloom - dt * 3);
            h.damageFx -= dt;
            h.fragFx -= dt;
            h.hitFx -= dt;
            h.readyNotice -= dt;
            h.remaining = Mathf.Max(0, h.remaining - Time.deltaTime);

            h.me.command = hostInput;
            foreach (var p in h.roster)
            {
                if (!p.Alive)
                {
                    p.respawn -= dt;
                    if (p.respawn <= 0) h.Respawn(p);
                    continue;
                }
                if (p.bot) p.command = h.Think(p, dt);
                if (p.peer >= 0 && Time.unscaledTime - p.lastPacket > .32f)
                    p.command = new Intent { yaw = p.yaw, pitch = p.pitch, gun = p.gun };
                var active = p.command;
                int life = p.life;
                h.Move(p, active, dt);
                if (life != p.life) continue;
                active.attack |= p.tap && p.press.gun == active.gun;
                h.Simulate(p, active, dt);
                p.tap = false;
                p.command.jump = false;
                p.command.reload = false;
                if (h.phase != Phase.Match) break;
            }
            if (h.phase == Phase.Match && h.remaining <= 0) h.Finish();
            if (h.hosting && h.phase == Phase.Match && (h.packetTimer -= dt) <= .000001f)
            {
                h.packetTimer += MatchSnapshotPeriod;
                if (h.packetTimer <= 0) h.packetTimer = MatchSnapshotPeriod;
                h.SendSnapshot();
            }
            h.Present(dt);
        }

        // Scenario 1: 8-seat full room (1 host + 7 clients) for 1800 consecutive ticks.
        static void Stress1_FullRoom1800Ticks()
        {
            var h = StressHost(bots: 7, goal: 100, seed: 101);
            var clients = new List<(int peer, Relay client)>(7);
            for (int peer = 1; peer <= 7; peer++)
                clients.Add((peer, StressAttach(h, peer, "P" + peer, 200)));

            StressCheck(h.roster.Count == 8 && h.roster.All(p => !p.bot), "expected 8 human pilots");
            foreach (var pair in clients)
                StressCheck(pair.client.roster.Count == 8, "client missing full 8-seat roster");

            const float dt = 1f / 60f;
            var hostGunsSeen = new bool[Weapons];
            var clientGunsSeen = new bool[Weapons];
            var movedDist = new float[Capacity];
            var prevPos = new Vector3[Capacity];
            prevPos[0] = h.me.Pos;
            for (int i = 0; i < 7; i++) prevPos[i + 1] = clients[i].client.me.Pos;
            int totalSnapshots = 0;

            for (int tick = 1; tick <= 1800; tick++)
            {
                Time.unscaledTime = 1f + tick * dt;
                Time.deltaTime = dt;
                UnityEngine.Random.testSpread = (tick % 5 == 0) ? new Vector2(0.4f, -0.3f) : Vector2.zero;

                // Step all 7 clients
                foreach (var pair in clients)
                {
                    var c = pair.client;
                    if (c.phase == Phase.Podium)
                    {
                        c.Update();
                    }
                    else if (tick <= 600)
                    {
                        c.driver = true;
                        c.Update();
                    }
                    else
                    {
                        c.driver = false;
                        var cmd = BuildChaoticIntent(c, tick, pair.peer);
                        clientGunsSeen[cmd.gun] = true;
                        StepClientWithIntent(c, cmd, dt);
                    }
                    FlushClientToHost(c, h, pair.peer);
                }

                // Step host (first 600 ticks via Update+Playcheck.Drive, remaining 1200 ticks via chaotic multi-weapon intent)
                if (h.phase == Phase.Podium)
                {
                    h.driver = false;
                    h.Update();
                }
                else if (tick <= 600)
                {
                    h.driver = true;
                    h.Update();
                }
                else
                {
                    h.driver = false;
                    var hostCmd = BuildChaoticIntent(h, tick, 0);
                    hostGunsSeen[hostCmd.gun] = true;
                    StepHostWithIntent(h, hostCmd, dt);
                }

                // Route host snapshots & events back to all 7 clients
                FlushHostToClients(h, clients);

                // Validate invariants on all 8 peers every tick
                AssertRelayInvariants(h, $"S1 host tick={tick}", requireFull: true);
                Vector3 hNow = h.me.Pos;
                float hd = (hNow - prevPos[0]).magnitude;
                if (hd < 4f) movedDist[0] += hd; // exclude instant respawn teleports
                prevPos[0] = hNow;
                for (int ci = 0; ci < clients.Count; ci++)
                {
                    var pair = clients[ci];
                    AssertRelayInvariants(pair.client, $"S1 client{pair.peer} tick={tick}", requireFull: true);
                    StressCheck(pair.client.client, $"S1 client{pair.peer} dropped at tick={tick}");
                    Vector3 cNow = pair.client.me.Pos;
                    float cd = (cNow - prevPos[ci + 1]).magnitude;
                    if (cd < 4f) movedDist[ci + 1] += cd;
                    prevPos[ci + 1] = cNow;
                }
            }

            // Final flush so all clients consume last host packets
            foreach (var pair in clients)
            {
                pair.client.NetworkTick();
                AssertRelayInvariants(pair.client, $"S1 final client{pair.peer}", requireFull: true);
                totalSnapshots += pair.client.snapshotCount;
            }

            StressCheck(movedDist.All(d => d > 20f), "some pilot barely moved: min=" + movedDist.Min());
            StressCheck(h.shotsSeen > 200, "insufficient host shotsSeen=" + h.shotsSeen);
            StressCheck(h.totalKills > 5, "insufficient combat kills=" + h.totalKills);
            StressCheck(h.contacts > 50, "insufficient damage contacts=" + h.contacts);
            StressCheck(hostGunsSeen.All(x => x) && clientGunsSeen.All(x => x), "not all 4 weapons exercised");
            StressCheck(totalSnapshots >= 7 * 700, "unexpectedly low snapshot count " + totalSnapshots);

            Console.WriteLine($"  S1 metrics: ticks=1800 shots={h.shotsSeen} contacts={h.contacts} kills={h.totalKills} totalClientSnaps={totalSnapshots}");
            foreach (var pair in clients) pair.client.Home();
            h.Home();
        }

        // Scenario 2: 20 waves of high-frequency churn (disconnect + bot backfill + newcomer displacement).
        static void Stress2_Churn20Waves()
        {
            var h = StressHost(bots: 7, goal: 100, seed: 202);
            h.driver = true;
            var active = new List<(int peer, Relay client)>();
            int nextPeer = 1;
            int totalJoins = 0, totalDrops = 0, rejectedOverCap = 0;
            const float dt = 1f / 60f;

            for (int wave = 1; wave <= 20; wave++)
            {
                // Target human count oscillates sharply across 1..7 including repeated 7/7 full displacement.
                int desiredHumans = (wave % 4 == 1) ? 7 : (wave % 4 == 2) ? 2 : (wave % 4 == 3) ? 6 : 0;

                // 1) Churn-in: join new clients, displacing bots one-by-one.
                while (active.Count < desiredHumans)
                {
                    int peer = nextPeer++;
                    string nickname = (peer % 5 == 0) ? "ROOK" : ("CHURN" + peer); // Test callsign collision with bot ROOK
                    var c = StressAttach(h, peer, nickname, 300 + wave);
                    active.Add((peer, c));
                    totalJoins++;
                    StressCheck(h.roster.Count == 8, $"W{wave} join seat count={h.roster.Count}");
                    StressCheck(h.roster.Count(p => p.bot) == 7 - active.Count,
                        $"W{wave} bot count mismatch after join");
                    AssertRelayInvariants(h, $"W{wave} post-join peer={peer}", requireFull: true);
                }

                // When room is completely full with 8 humans, verify 9th connection is rejected cleanly without breaking 8 seats.
                if (active.Count == 7)
                {
                    int overPeer = nextPeer++;
                    var extra = StressCreate("OVER" + overPeer, 999);
                    extra.Join();
                    extra.wire.incoming.Enqueue((0, Array.Empty<byte>()));
                    extra.NetworkTick();
                    DeliverHost(extra, h, overPeer);
                    StressCheck(h.wire.dropped.Contains(overPeer), $"W{wave} over-capacity peer not dropped");
                    extra.wire.incoming.Enqueue((0, null));
                    extra.NetworkTick();
                    StressCheck(extra.phase == Phase.Home && !extra.client, $"W{wave} rejected client not reset to Home");
                    StressCheck(h.roster.Count == 8 && h.roster.Count(p => p.bot) == 0, $"W{wave} over-cap corrupted roster");
                    rejectedOverCap++;
                }

                // 2) Active combat ticks so bots & clients acquire targets, shoot, hit, and score.
                for (int t = 0; t < 25; t++)
                {
                    Time.unscaledTime += dt;
                    Time.deltaTime = dt;
                    foreach (var pair in active)
                    {
                        var cmd = BuildChaoticIntent(pair.client, wave * 100 + t, pair.peer);
                        StepClientWithIntent(pair.client, cmd, dt);
                        FlushClientToHost(pair.client, h, pair.peer);
                    }
                    h.Update();
                    FlushHostToClients(h, active);
                    AssertRelayInvariants(h, $"W{wave} t={t} host", requireFull: true);
                    foreach (var pair in active)
                    {
                        pair.client.NetworkTick();
                        AssertRelayInvariants(pair.client, $"W{wave} t={t} client{pair.peer}", requireFull: true);
                    }
                }

                // 3) Churn-out: drop varying counts of clients (single, burst, or malformed kick), forcing bot backfill.
                int dropCount = (wave % 3 == 0) ? active.Count : Math.Min(active.Count, (wave % 5) + 1);
                for (int d = 0; d < dropCount; d++)
                {
                    var victim = active[0];
                    active.RemoveAt(0);
                    totalDrops++;

                    if (wave % 7 == 0 && d == 0)
                    {
                        // Malformed packet kick path
                        h.wire.incoming.Enqueue((victim.peer, new byte[] { 250 }));
                    }
                    else
                    {
                        // Standard socket disconnect path
                        h.wire.incoming.Enqueue((victim.peer, null));
                    }
                    victim.client.wire.incoming.Enqueue((0, null));
                    victim.client.NetworkTick();
                    StressCheck(victim.client.phase == Phase.Home && !victim.client.client && victim.client.roster.Count == 0,
                        $"W{wave} dropped client retained state");
                }

                // Single NetworkTick drains all simultaneous drops and refills bots back to 8 seats immediately.
                h.NetworkTick();
                StressCheck(h.roster.Count == 8, $"W{wave} post-drop seat count={h.roster.Count}");
                StressCheck(h.roster.Count(p => p.bot) == 7 - active.Count,
                    $"W{wave} post-drop bot backfill mismatch: bots={h.roster.Count(p => p.bot)} humans={active.Count}");
                AssertRelayInvariants(h, $"W{wave} post-drop host", requireFull: true);

                // Immediately exercise Think() on every bot to verify zero orphan target / removed body reads.
                foreach (var bot in h.roster.Where(p => p.bot).ToArray())
                    h.Think(bot, dt);

                Time.unscaledTime += dt;
                Time.deltaTime = dt;
                h.Update();
                FlushHostToClients(h, active);
                foreach (var pair in active)
                {
                    pair.client.NetworkTick();
                    AssertRelayInvariants(pair.client, $"W{wave} post-drop client{pair.peer}", requireFull: true);
                }
            }

            Console.WriteLine($"  S2 metrics: waves=20 joins={totalJoins} drops={totalDrops} overCapRejected={rejectedOverCap} totalKills={h.totalKills}");
            foreach (var pair in active) pair.client.Home();
            h.Home();
        }

        // Scenario 3: 5 consecutive round transitions including disconnects & reconnects during Podium countdown.
        static void Stress3_FiveRoundTransitionsWithPodiumReconnect()
        {
            var h = StressHost(bots: 4, goal: 2, seed: 303);
            int p1Peer = 1, p2Peer = 2, p3Peer = 3;
            var c1 = StressAttach(h, p1Peer, "ALPHA", 310);
            var c2 = StressAttach(h, p2Peer, "BRAVO", 320);
            var c3 = StressAttach(h, p3Peer, "CHARLIE", 330);
            int nextPeer = 4;
            const float dt = 1f / 60f;

            for (int r = 1; r <= 5; r++)
            {
                StressCheck(h.round == r && h.phase == Phase.Match, $"R{r} expected Match round {r}");
                StressCheck(h.roster.Count == 8, $"R{r} match start roster={h.roster.Count}");

                int hVicBefore = h.sound.cues.Count(k => k == "victory");
                int c1VicBefore = c1.sound.cues.Count(k => k == "victory");
                // Play until Finish() transitions to Podium (in round 2, force a true tie to cover "平局" round).
                if (r == 2)
                {
                    h.me.kills = 1;
                    h.ByPeer(p1Peer).kills = 1;
                    h.Finish();
                }
                else
                {
                    int safety = 0;
                    while (h.phase == Phase.Match && safety++ < 900)
                    {
                        Time.unscaledTime += dt;
                        Time.deltaTime = dt;
                        if (safety == 10 && h.phase == Phase.Match)
                        {
                            // Ensure a deterministic human duel finishes each round if bots haven't yet.
                            var p1 = h.ByPeer(p1Peer);
                            var p2 = h.ByPeer(p2Peer);
                            if (p1 != null && p2 != null && p1.Alive && p2.Alive)
                            {
                                p2.shield = 0;
                                p2.hp = 20;
                                p1.Place(Vector3.zero);
                                p2.Place(Vector3.forward * 4);
                                p1.yaw = p1.pitch = 0;
                                p1.gun = 0;
                                p1.cool = 0;
                                p1.kills = h.goal - 1;
                                h.Shoot(p1);
                            }
                        }
                        if (h.phase == Phase.Match)
                        {
                            h.driver = true;
                            h.Update();
                        }
                        foreach (var pair in new[] { (p1Peer, c1), (p2Peer, c2), (p3Peer, c3) })
                        {
                            if (pair.Item2 != null && pair.Item2.client)
                                pair.Item2.NetworkTick();
                        }
                        h.SendSnapshot();
                        foreach (var pair in new[] { (p1Peer, c1), (p2Peer, c2), (p3Peer, c3) })
                        {
                            if (pair.Item2 != null && pair.Item2.client)
                                DeliverClient(h, pair.Item2, pair.Item1);
                        }
                    }
                }

                StressCheck(h.phase == Phase.Podium, $"R{r} failed to reach Podium");
                h.SendSnapshot();
                if (c1.client) DeliverClient(h, c1, p1Peer);
                if (c2.client) DeliverClient(h, c2, p2Peer);
                if (c3.client) DeliverClient(h, c3, p3Peer);

                if (r == 2)
                {
                    StressCheck(h.winner == "平局" && c1.winner == "平局", "R2 tie winner mismatch: " + h.winner);
                    StressCheck(h.sound.cues.Count(k => k == "victory") == hVicBefore &&
                                c1.sound.cues.Count(k => k == "victory") == c1VicBefore,
                        "tie round emitted spurious victory cue");
                }

                // Exercise distinct Podium disconnect/reconnect chaos per round:
                if (r == 1)
                {
                    // Disconnect c1 mid-podium and reconnect on the same Relay instance BEFORE podium countdown ends.
                    int cuesBefore = c1.sound.cues.Count(k => k == "victory");
                    c1.wire.incoming.Enqueue((0, null));
                    c1.NetworkTick();
                    h.wire.incoming.Enqueue((p1Peer, null));
                    h.NetworkTick();
                    p1Peer = nextPeer++;
                    c1 = StressAttach(h, p1Peer, "ALPHA", 401, existing: c1);
                    StressCheck(c1.phase == Phase.Podium && c1.round == 1 && c1.winner == h.winner,
                        "R1 podium rejoin state mismatch");
                    StressCheck(c1.sound.cues.Count(k => k == "victory") == cuesBefore,
                        "R1 rejoin should not earn prior round victory cue");
                    // Pump countdown to Restart()
                    while (h.phase == Phase.Podium)
                    {
                        Time.unscaledTime += dt;
                        Time.deltaTime = dt;
                        h.Update();
                        DeliverClient(h, c1, p1Peer);
                        DeliverClient(h, c2, p2Peer);
                        DeliverClient(h, c3, p3Peer);
                    }
                }
                else if (r == 2)
                {
                    // Disconnect c2 during Podium and keep out across Restart(), reconnect in Round 3.
                    c2.wire.incoming.Enqueue((0, null));
                    c2.NetworkTick();
                    h.wire.incoming.Enqueue((p2Peer, null));
                    h.NetworkTick();
                    while (h.phase == Phase.Podium)
                    {
                        Time.unscaledTime += dt;
                        Time.deltaTime = dt;
                        h.Update();
                        DeliverClient(h, c1, p1Peer);
                        DeliverClient(h, c3, p3Peer);
                    }
                    p2Peer = nextPeer++;
                    c2 = StressAttach(h, p2Peer, "BRAVO", 402, existing: c2);
                    StressCheck(c2.phase == Phase.Match && c2.round == 3 && c2.winner == "" && c2.me.kills == 0,
                        "R2->R3 late rejoin mismatch");
                }
                else if (r == 3)
                {
                    // c1 sends Podium-epoch action right before countdown edge; stale packet arrives post-Restart.
                    var p1ObjBefore = h.ByPeer(p1Peer);
                    int gunBefore = p1ObjBefore.gun;
                    int otherGun = (gunBefore + 2) % Weapons;
                    c1.Submit(new Intent { gun = otherGun, attack = true, jump = true });
                    var latePacket = c1.wire.sent.Last().data;
                    c1.wire.sent.Clear();
                    h.remaining = 0.05f;
                    while (h.phase == Phase.Podium)
                    {
                        Time.unscaledTime += dt;
                        Time.deltaTime = dt;
                        h.Update();
                    }
                    // Deliver late old-life Input after Restart() bumped life & round
                    h.wire.incoming.Enqueue((p1Peer, latePacket));
                    h.NetworkTick();
                    var p1Obj = h.ByPeer(p1Peer);
                    StressCheck(p1Obj.gun == gunBefore && !p1Obj.command.attack && p1Obj.clip[gunBefore] == Mag[gunBefore],
                        "R3 stale podium input leaked into round 4");
                    DeliverClient(h, c1, p1Peer);
                    DeliverClient(h, c2, p2Peer);
                    DeliverClient(h, c3, p3Peer);
                    // Now drop & rejoin c1 in round 4
                    c1.wire.incoming.Enqueue((0, null));
                    c1.NetworkTick();
                    h.wire.incoming.Enqueue((p1Peer, null));
                    h.NetworkTick();
                    p1Peer = nextPeer++;
                    c1 = StressAttach(h, p1Peer, "ALPHA", 403, existing: c1);
                }
                else if (r == 4)
                {
                    // c3 drops; fresh client joins mid-podium; c2 gets both Podium and Restart in one Poll batch.
                    c3.wire.incoming.Enqueue((0, null));
                    c3.NetworkTick();
                    h.wire.incoming.Enqueue((p3Peer, null));
                    h.NetworkTick();
                    p3Peer = nextPeer++;
                    c3 = StressAttach(h, p3Peer, "DELTA", 404);
                    StressCheck(c3.phase == Phase.Podium && c3.round == 4, "R4 late podium join failed");
                    // Advance host to Restart() WITHOUT flushing c2 yet, so c2 gets Podium+Restart in one batch
                    while (h.phase == Phase.Podium)
                    {
                        Time.unscaledTime += dt;
                        Time.deltaTime = dt;
                        h.Update();
                    }
                    DeliverClient(h, c1, p1Peer);
                    DeliverClient(h, c2, p2Peer);
                    DeliverClient(h, c3, p3Peer);
                }
                else if (r == 5)
                {
                    // Host ticks Podium at 15 Hz across entire 9s countdown while c1 disconnects & rejoins and c2/c3 stay alive.
                    c1.wire.incoming.Enqueue((0, null));
                    c1.NetworkTick();
                    h.wire.incoming.Enqueue((p1Peer, null));
                    h.NetworkTick();
                    p1Peer = nextPeer++;
                    c1 = StressAttach(h, p1Peer, "ALPHA", 405, existing: c1);
                    const float slowDt = 1f / 15f;
                    int guard = 0;
                    while (h.phase == Phase.Podium && guard++ < 200)
                    {
                        Time.unscaledTime += slowDt;
                        Time.deltaTime = slowDt;
                        h.Update();
                        DeliverClient(h, c1, p1Peer);
                        DeliverClient(h, c2, p2Peer);
                        DeliverClient(h, c3, p3Peer);
                        StressCheck(c1.client && c2.client && c3.client, "R5 15 Hz podium dropped a live client");
                    }
                }

                // Trigger one host tick in new Match phase so bot backfill runs and syncs cleanly.
                Time.unscaledTime += dt;
                Time.deltaTime = dt;
                h.Update();
                DeliverClient(h, c1, p1Peer);
                DeliverClient(h, c2, p2Peer);
                DeliverClient(h, c3, p3Peer);

                StressCheck(h.phase == Phase.Match && h.round == r + 1, $"R{r} failed transition to round {r + 1}");
                StressCheck(h.roster.Count == 8, $"R{r}->R{r + 1} roster count={h.roster.Count} expected 8");
                foreach (var p in h.roster)
                {
                    StressCheck(p.kills == 0 && p.deaths == 0 && p.Alive && p.hp == 100 && p.motor.enabled,
                        $"R{r}->R{r + 1} stale pilot state on {p.name}");
                }
                foreach (var c in new[] { c1, c2, c3 })
                {
                    StressCheck(c.phase == Phase.Match && c.round == r + 1 && c.winner == "" &&
                                c.me.kills == 0 && c.me.deaths == 0 && c.me.Alive && c.me.motor.enabled,
                        $"R{r}->R{r + 1} client {c.playerName} out of sync");
                    AssertRelayInvariants(c, $"S3 R{r + 1} {c.playerName}", requireFull: true);
                }
                AssertRelayInvariants(h, $"S3 R{r + 1} host", requireFull: true);
            }

            Console.WriteLine($"  S3 metrics: roundsCompleted=5 finalRound={h.round} finalRoster={h.roster.Count}");
            c1.Home();
            c2.Home();
            c3.Home();
            h.Home();
        }

        // Scenario 4: 15/30/144/240 Hz violent jitter cadence & reload consistency.
        static void Stress4_ExtremeJitter15_30_144_240Hz()
        {
            int[] jitterRates = { 15, 240, 30, 144, 15, 144, 240, 30, 240, 15, 30, 240, 144, 15 };

            // 4A: Direct Simulate() across all ranged weapons under extreme 15/30/144/240 Hz jitter
            for (int w = 0; w < Weapons; w++)
            {
                if (IsMelee(w) || IsGrenade(w)) continue;
                var h = StressHost(bots: 0, goal: 100, seed: 400 + w);
                var p = h.me;
                p.Place(Vector3.zero);
                p.grounded = true;
                p.cool = 0;
                if (IsPrimary(w)) p.primaryGun = w;
                p.gun = w;

                // Full magazine + automatic empty reload + first shot of next magazine
                var shotTimes = new List<float>();
                float simTime = 0f;
                int prevShots = h.shotsSeen;
                float lastDt = 0f;

                for (int step = 0; step < 3000 && shotTimes.Count < Mag[w] + 1; step++)
                {
                    int hz = jitterRates[step % jitterRates.Length];
                    float dt = 1f / hz;
                    lastDt = dt;
                    if (step > 0) simTime += dt;
                    Time.unscaledTime = 1f + simTime;
                    Time.deltaTime = dt;

                    // Semi-auto weapons (MR-12, SR-9): release while cooling down or reloading, press on completion frame.
                    bool press = !IsSemiAuto(w) || (p.cool - dt <= 0.00001f && p.reload - dt <= 0.00001f);

                    h.Simulate(p, new Intent { gun = w, attack = press }, dt);
                    if (h.shotsSeen != prevShots)
                    {
                        StressCheck(h.shotsSeen == prevShots + 1, $"{Models[w]} fired multiple times in one frame");
                        shotTimes.Add(simTime);
                        prevShots = h.shotsSeen;
                    }
                    AssertRelayInvariants(h, $"S4A {Models[w]} step={step}");
                }

                StressCheck(shotTimes.Count == Mag[w] + 1, $"{Models[w]} missing shots under jitter: {shotTimes.Count}");
                for (int k = 0; k < Mag[w]; k++)
                {
                    float expected = k * Delay[w];
                    float err = shotTimes[k] - expected;
                    float bound = (1f / 15f) + 0.0002f;
                    StressCheck(err >= -0.00015f && err <= bound,
                        $"{Models[w]} shot {k + 1} jitter drift {err * 1000:F3} ms (expected {expected:F4}s got {shotTimes[k]:F4}s)");
                }
                float expectedPostReload = Mag[w] * Delay[w] + ReloadTime[w];
                float reloadErr = shotTimes[Mag[w]] - expectedPostReload;
                StressCheck(reloadErr >= -0.00015f && reloadErr <= (1f / 15f) + 0.0002f,
                    $"{Models[w]} empty reload jitter drift {reloadErr * 1000:F3} ms");
                StressCheck(p.clip[w] == Mag[w] - 1 && p.stock[w] == Mag[w] * (w == 1 ? 5 : 4) - Mag[w],
                    $"{Models[w]} wrong clip/stock after empty reload");

                // Manual reload timing under 15/30/144/240 Hz jitter
                var hm = StressHost(bots: 0, goal: 100, seed: 410 + w);
                var pm = hm.me;
                pm.Place(Vector3.zero);
                pm.grounded = true;
                pm.cool = 0;
                if (IsPrimary(w)) pm.primaryGun = w;
                pm.gun = w;
                pm.clip[w] = 1;
                float manualTime = 0f;
                int before = hm.shotsSeen;
                float manualShotAt = -1f;
                for (int step = 0; step < 1200; step++)
                {
                    float dt = 1f / jitterRates[(step + 3) % jitterRates.Length];
                    if (step > 0) manualTime += dt;
                    Time.unscaledTime = 1f + manualTime;
                    Time.deltaTime = dt;
                    bool manualPress = !IsSemiAuto(w) || (pm.reload - dt <= 0.00001f && pm.cool - dt <= 0.00001f);
                    hm.Simulate(pm, new Intent { gun = w, attack = manualPress, reload = step == 0 }, dt);
                    if (hm.shotsSeen > before)
                    {
                        manualShotAt = manualTime;
                        break;
                    }
                }
                float manErr = manualShotAt - ReloadTime[w];
                StressCheck(manualShotAt > 0 && manErr >= -0.00015f && manErr <= (1f / 15f) + 0.0002f,
                    $"{Models[w]} manual reload jitter drift {manErr * 1000:F3} ms");
                h.Home();
                hm.Home();
            }

            // 4B: Coupled Host/Client Relay.Update() path under mixed 15/30/144/240 Hz jitter
            // Measure Dt clamp behavior (0.055s cap at 15 Hz) vs simulated Dt consistency.
            Time.unscaledTime = 1f;
            var host = StressHost(bots: 0, goal: 100, seed: 450);
            var client = StressAttach(host, 1, "JITTER", 451);
            host.me.Place(Vector3.zero);
            host.me.grounded = true;
            host.me.cool = 0;
            client.me.Place(new Vector3(5, 0, 0));
            client.me.grounded = true;

            double simWall = 0.0;
            double hostAccumDt = 0.0;
            double nextHostAt = 0.0;
            double nextClientAt = 0.0;
            int hostIdx = 0, clientIdx = 0;
            int hostPrevShots = host.shotsSeen;
            var hostSimShotTimes = new List<double>();
            double hostWallR31 = 0;
            int maxClientBurst = 0;

            for (int tick = 0; tick < 6000 && simWall < 6.5; tick++)
            {
                double nextEvt = Math.Min(nextHostAt, nextClientAt);
                simWall = nextEvt;
                Time.unscaledTime = 1f + (float)simWall;

                if (nextClientAt <= nextHostAt)
                {
                    float cDt = 1f / jitterRates[(clientIdx++ * 3 + 1) % jitterRates.Length];
                    Time.deltaTime = cDt;
                    var cCmd = new Intent
                    {
                        axis = simWall < 2.5 ? new Vector2(0, 1) : new Vector2(0, -1),
                        sprint = simWall < 2.5,
                        yaw = 0,
                        pitch = 0,
                        gun = 0,
                        attack = false
                    };
                    int beforeSent = client.wire.sent.Count;
                    StepClientWithIntent(client, cCmd, cDt);
                    int burst = client.wire.sent.Count - beforeSent;
                    maxClientBurst = Math.Max(maxClientBurst, burst);
                    FlushClientToHost(client, host, 1);
                    nextClientAt += cDt;
                }
                else
                {
                    float hDt = 1f / jitterRates[hostIdx++ % jitterRates.Length];
                    Time.deltaTime = hDt;
                    float clampedDt = Mathf.Min(0.055f, hDt);
                    if (hostIdx > 1) hostAccumDt += clampedDt;
                    StepHostWithIntent(host, new Intent { gun = 0, attack = true }, clampedDt);
                    if (host.shotsSeen > hostPrevShots)
                    {
                        hostSimShotTimes.Add(hostAccumDt);
                        if (hostSimShotTimes.Count == 31) hostWallR31 = simWall;
                        hostPrevShots = host.shotsSeen;
                    }
                    FlushHostToClients(host, new[] { (1, client) });
                    nextHostAt += hDt;
                }

                AssertRelayInvariants(host, $"S4B host step={tick}");
                AssertRelayInvariants(client, $"S4B client step={tick}");
            }

            StressCheck(hostSimShotTimes.Count >= 31, "S4B host did not reach 31st shot");
            double expectedR31 = 30 * Delay[0] + ReloadTime[0];
            double simErr = hostSimShotTimes[30] - expectedR31;
            StressCheck(simErr >= -0.001 && simErr <= 0.056,
                $"S4B host Update() R31 simDt drift={simErr * 1000:F2}ms");
            StressCheck(maxClientBurst <= 2, $"S4B post-15Hz input burst={maxClientBurst} > 2");
            float posDelta = (client.me.Pos - host.ByPeer(1).Pos).magnitude;
            StressCheck(client.client && posDelta < 1.5f, $"S4B client diverged posDelta={posDelta:F3}m");
            double wallLagMs = (hostWallR31 - hostSimShotTimes[30]) * 1000.0;
            Console.WriteLine($"  S4 metrics: all 4 guns jitter OK; Update() R31 simDt={hostSimShotTimes[30]:F4}s (expected {expectedR31:F4}s) wallTime={hostWallR31:F4}s DtClampLag={wallLagMs:F1}ms maxClientBurst={maxClientBurst} clientPosDelta={posDelta:F3}m");

            client.Home();
            host.Home();
        }

        // Scenario 5: All 4 guns empty-mag reload instant swap + death/respawn combo boundaries.
        static void Stress5_EmptyReloadSwapAndDeathRespawnBoundaries()
        {
            for (int w = 0; w < Weapons; w++)
            {
                if (IsMelee(w) || IsGrenade(w)) continue;
                int nextW = IsPrimary(w) ? WeaponPistol : WeaponKnife;

                // 5.1 Swap immediately when auto-reload starts after firing last round
                {
                    var h = StressHost(bots: 0, goal: 100, seed: 500 + w);
                    var p = h.me;
                    p.Place(Vector3.zero);
                    p.grounded = true;
                    if (IsPrimary(w)) p.primaryGun = w;
                    p.gun = w;
                    p.clip[w] = 1;
                    p.cool = 0;
                    int origStock = p.stock[w];

                    h.Simulate(p, new Intent { gun = w, attack = true }, 1f / 60f);
                    StressCheck(p.clip[w] == 0 && p.cool > 0, $"S5.1 {Models[w]} last round failed");

                    int guard = 0;
                    while (p.reload <= 0 && guard++ < 200)
                        h.Simulate(p, new Intent { gun = w }, 1f / 60f);
                    StressCheck(p.reload > 0 && p.clip[w] == 0 && p.stock[w] == origStock,
                        $"S5.1 {Models[w]} auto-reload did not start");

                    h.Simulate(p, new Intent { gun = nextW, attack = true }, 1f / 60f);
                    StressCheck(p.gun == nextW && p.reload == 0 && p.clip[w] == 0 && p.stock[w] == origStock && p.cool >= 0.28f - 0.02f,
                        $"S5.1 {Models[w]} instant swap leaked ammo or failed to cancel reload");
                    h.Home();
                }

                // 5.2 Swap on exact completion boundary (0 < reload < dt): switch must cancel BEFORE reload finishes
                {
                    var h = StressHost(bots: 0, goal: 100, seed: 510 + w);
                    var p = h.me;
                    p.Place(Vector3.zero);
                    p.grounded = true;
                    if (IsPrimary(w)) p.primaryGun = w;
                    p.gun = w;
                    p.clip[w] = 0;
                    p.cool = 0;
                    int origStock = p.stock[w];

                    h.Simulate(p, new Intent { gun = w }, 1f / 60f);
                    StressCheck(p.reload > 0, $"S5.2 {Models[w]} auto-reload did not start");

                    // Advance until < 0.005s remains on reload
                    while (p.reload > 0.005f)
                        h.Simulate(p, new Intent { gun = w }, Mathf.Min(0.01f, p.reload - 0.003f));
                    StressCheck(p.reload > 0 && p.reload <= 0.0051f && p.clip[w] == 0,
                        $"S5.2 {Models[w]} setup boundary missed reload={p.reload}");

                    // Swap on the exact frame where dt (1/60) > p.reload
                    h.Simulate(p, new Intent { gun = nextW, attack = true }, 1f / 60f);
                    StressCheck(p.gun == nextW && p.reload == 0 && p.clip[w] == 0 && p.stock[w] == origStock,
                        $"S5.2 {Models[w]} boundary swap granted partial/full reload");

                    // Swap back to w: must serve full 0.28s switch delay + full ReloadTime[w] before shooting
                    h.Simulate(p, new Intent { gun = w }, 1f / 60f);
                    StressCheck(p.gun == w && p.clip[w] == 0 && p.reload == 0, $"S5.2 {Models[w]} swap-back pre-reload error");
                    for (int i = 0; i < 200; i++)
                        h.Simulate(p, new Intent { gun = w }, 1f / 60f);
                    StressCheck(p.clip[w] == Mag[w] && p.stock[w] == origStock - Mag[w] && p.reload == 0,
                        $"S5.2 {Models[w]} swap-back failed to complete full reload");
                    h.Home();
                }

                // 5.3 Empty clip + empty stock -> 1.3s resupply delay -> swap must keep >= 1.3s cool
                {
                    var h = StressHost(bots: 0, goal: 100, seed: 520 + w);
                    var p = h.me;
                    p.Place(Vector3.zero);
                    p.grounded = true;
                    if (IsPrimary(w)) p.primaryGun = w;
                    p.gun = w;
                    p.clip[w] = 0;
                    p.stock[w] = 0;
                    p.cool = 0;

                    h.Simulate(p, new Intent { gun = w }, 1f / 60f);
                    StressCheck(p.stock[w] == Mag[w] && p.cool > 1.25f, $"S5.3 {Models[w]} resupply missing");
                    h.Simulate(p, new Intent { gun = nextW, attack = true }, 1f / 60f);
                    StressCheck(p.gun == nextW && p.cool >= 0.25f && p.clip[nextW] == Mag[nextW],
                        $"S5.3 {Models[w]} swap to other weapon failed (cool={p.cool})");
                    h.Simulate(p, new Intent { gun = w, attack = true }, 1f / 60f);
                    StressCheck(p.gun == w && p.cool > 1.20f && p.clip[w] == 0,
                        $"S5.3 {Models[w]} swap-back bypassed 1.3s resupply cooldown (cool={p.cool})");
                    h.Home();
                }

                // 5.4 Networked Empty-Reload + Instant Swap + Death + Respawn + Immediate Combo
                {
                    var h = StressHost(bots: 0, goal: 100, seed: 530 + w);
                    var c = StressAttach(h, 1, "COMBO" + w, 540);
                    var p = h.ByPeer(1);
                    p.Place(Vector3.forward * 5);
                    h.me.Place(Vector3.zero);
                    h.me.yaw = h.me.pitch = 0;
                    p.shield = 0;

                    // Put client on gun w with empty mag reloading
                    if (IsPrimary(w)) p.primaryGun = w;
                    p.gun = w;
                    p.clip[w] = 0;
                    p.cool = 0;
                    h.Simulate(p, new Intent { gun = w }, 1f / 60f);
                    StressCheck(p.reload > 0, $"S5.4 {Models[w]} client reload did not start");
                    h.SendSnapshot();
                    DeliverClient(h, c, 1);
                    StressCheck(c.me.reload > 0 && c.me.gun == w, $"S5.4 {Models[w]} client missed reload snapshot");

                    // Client swaps to nextW + fires + reloads -> host simulates swap, THEN kills p!
                    int lifeBeforeDeath = p.life;
                    c.Submit(new Intent { gun = nextW, attack = true, reload = true });
                    var midDeathPacket = c.wire.sent.Last().data;
                    c.wire.sent.Clear();
                    h.wire.incoming.Enqueue((1, midDeathPacket));
                    Time.unscaledTime += 1f / 60f;
                    Time.deltaTime = 1f / 60f;
                    h.Update();
                    StressCheck(p.gun == nextW && p.reload == 0 && p.clip[w] == 0,
                        $"S5.4 {Models[w]} pre-death swap failed");

                    // Kill p with MR-12 headshot (108 dmg)
                    h.me.primaryGun = 3;
                    h.me.gun = 3;
                    h.me.cool = 0;
                    h.Shoot(h.me);
                    StressCheck(!p.Alive && p.hp == 0 && p.reload == 0 && !p.motor.enabled,
                        $"S5.4 {Models[w]} death did not clear reload/motor");

                    // Send another stale-in-death input with old life while dead
                    h.wire.incoming.Enqueue((1, midDeathPacket));
                    Time.unscaledTime += 1f / 60f;
                    Time.deltaTime = 1f / 60f;
                    h.Update();
                    h.SendSnapshot();
                    DeliverClient(h, c, 1);
                    StressCheck(!c.me.Alive && !c.me.motor.enabled, $"S5.4 {Models[w]} dead client motor enabled");

                    // Advance 2.6s until Respawn(p)
                    for (int t = 0; t < 160 && !p.Alive; t++)
                    {
                        Time.unscaledTime += 1f / 60f;
                        Time.deltaTime = 1f / 60f;
                        h.Update();
                    }
                    StressCheck(p.Alive && p.life == lifeBeforeDeath + 1 && p.shield > 2f && p.reload == 0 &&
                                !p.held && !p.tap && p.clip.Select((v, idx) => v == (IsGrenade(idx) ? 1 : Mag[idx])).All(ok => ok),
                        $"S5.4 {Models[w]} respawn state dirty");

                    // Late pre-respawn packet arrives right after respawn -> must be dropped by life check
                    int spawnGun = p.gun;
                    h.wire.incoming.Enqueue((1, midDeathPacket));
                    h.NetworkTick();
                    StressCheck(p.gun == spawnGun && p.clip[spawnGun] == Mag[spawnGun] && !p.command.attack,
                        $"S5.4 {Models[w]} pre-respawn packet affected new life");

                    h.SendSnapshot();
                    DeliverClient(h, c, 1);
                    StressCheck(c.me.life == p.life && c.selected == p.gun && c.predictedShot == 0 && c.me.motor.enabled,
                        $"S5.4 {Models[w]} client FreshLife mismatch");

                    // Immediate post-respawn combo: rapid swap + attack + reload via full client step
                    int comboTarget = IsPrimary(w) ? nextW : w;
                    int comboBack = w;
                    if (!IsPrimary(w))
                    {
                        StepClientWithIntent(c, new Intent { gun = comboTarget, attack = true, reload = true }, 1f / 60f);
                        StressCheck(c.predictedShot <= 0, $"S5.4 {Models[w]} client predicted shot during gun swap");
                        DeliverHost(c, h, 1);
                        Time.unscaledTime += 1f / 60f;
                        Time.deltaTime = 1f / 60f;
                        h.Update();
                        h.SendSnapshot();
                        DeliverClient(h, c, 1);
                        StressCheck(p.gun == w && p.clip[w] == Mag[w] && p.shield > 1.8f,
                            $"S5.4 {Models[w]} immediate post-respawn swap bypassed cooldown");
                    }
                    else
                    {
                        StepClientWithIntent(c, new Intent { gun = nextW, attack = true, reload = true }, 1f / 60f);
                        DeliverHost(c, h, 1);
                        Time.unscaledTime += 1f / 60f;
                        Time.deltaTime = 1f / 60f;
                        h.Update();
                        h.SendSnapshot();
                        DeliverClient(h, c, 1);
                        StressCheck(p.gun == nextW && p.shield > 1.8f,
                            $"S5.4 {Models[w]} immediate post-respawn swap bypassed cooldown");
                        StepClientWithIntent(c, new Intent { gun = comboBack, attack = true, reload = true }, 1f / 60f);
                        StressCheck(c.predictedShot <= 0, $"S5.4 {Models[w]} client predicted shot during gun swap");
                        DeliverHost(c, h, 1);
                        Time.unscaledTime += 1f / 60f;
                        Time.deltaTime = 1f / 60f;
                        h.Update();
                        h.SendSnapshot();
                        DeliverClient(h, c, 1);
                        StressCheck(p.gun == comboBack && p.clip[comboBack] == Mag[comboBack] && p.shield > 1.8f,
                            $"S5.4 {Models[w]} immediate post-respawn swap-back bypassed cooldown");
                    }

                    // Wait out 0.28s swap delay (releasing trigger while cooling for semi-auto MR-12) -> must fire cleanly and drop shield
                    for (int t = 0; t < 20; t++)
                    {
                        Time.unscaledTime += 1f / 60f;
                        Time.deltaTime = 1f / 60f;
                        bool fireNow = !IsSemiAuto(w) || (t >= 17);
                        StepClientWithIntent(c, new Intent { gun = w, attack = fireNow }, 1f / 60f);
                        DeliverHost(c, h, 1);
                        h.Update();
                        DeliverClient(h, c, 1);
                    }
                    StressCheck(p.clip[w] == Mag[w] - 1 && p.shield == 0,
                        $"S5.4 {Models[w]} post-respawn fire failed clip={p.clip[w]} shield={p.shield}");

                    AssertRelayInvariants(h, $"S5.4 {Models[w]} host");
                    AssertRelayInvariants(c, $"S5.4 {Models[w]} client");
                    c.Home();
                    h.Home();
                }

                // 5.5 Void fall death during empty reload + swap
                {
                    var h = StressHost(bots: 0, goal: 100, seed: 550 + w);
                    var c = StressAttach(h, 1, "VOID" + w, 560);
                    var p = h.ByPeer(1);
                    int lifeBefore = p.life;
                    if (IsPrimary(w)) p.primaryGun = w;
                    p.gun = w;
                    p.clip[w] = 0;
                    p.reload = 0.7f;
                    p.motor.testVoid = true;
                    p.Place(Vector3.up * -7f);
                    c.Submit(new Intent { gun = nextW, attack = true, reload = true });
                    DeliverHost(c, h, 1);
                    Time.unscaledTime += 1f / 60f;
                    Time.deltaTime = 1f / 60f;
                    h.Update();
                    StressCheck(p.life == lifeBefore + 1 && p.gun == p.primaryGun && p.clip[w] == Mag[w] && p.reload == 0 && !p.tap,
                        $"S5.5 {Models[w]} void fall respawn leaked swap/tap");
                    c.Home();
                    h.Home();
                }
            }

            Console.WriteLine("  S5 metrics: all 4 guns empty-reload swap + death/respawn + void boundaries passed");
        }

        // Helper: craft raw protocol bytes for malformed/hostile packet checks
        static byte[] BuildRawPacket(Action<BinaryWriter> write)
        {
            using var ms = new MemoryStream(64);
            using var bw = new BinaryWriter(ms, SafeUtf8, true);
            write(bw);
            bw.Flush();
            return ms.ToArray();
        }

        // Scenario 6: Hostile out-of-order / late / burst / malformed client input packet tolerance.
        static void Stress6_OutOfOrderAndLateClientInputTolerance()
        {
            var h = StressHost(bots: 7, goal: 100, seed: 600);
            var cChaos = StressAttach(h, 1, "CHAOS", 601);
            var healthy = new List<(int peer, Relay client)>();
            for (int peer = 2; peer <= 6; peer++)
                healthy.Add((peer, StressAttach(h, peer, "OK" + peer, 610)));
            var cExtra = StressAttach(h, 7, "EXTRA", 620);
            StressCheck(h.roster.Count == 8, "S6 setup expected 8 seats");

            // Record 60 real serialized Msg.Input packets from cChaos
            var recorded = new List<byte[]>(60);
            cChaos.wire.sent.Clear();
            for (int i = 0; i < 60; i++)
            {
                Time.unscaledTime += 1f / 60f;
                cChaos.Submit(new Intent
                {
                    axis = new Vector2(Mathf.Sin(i * 0.4f), Mathf.Cos(i * 0.3f)),
                    yaw = (i * 31f) % 360f,
                    pitch = Mathf.Sin(i * 0.5f) * 60f,
                    gun = i % Weapons,
                    sprint = i % 3 == 0,
                    focus = i % 4 == 0,
                    jump = i % 11 == 0,
                    attack = i % 2 == 0,
                    reload = i % 17 == 0
                });
            }
            foreach (var f in cChaos.wire.sent) recorded.Add(f.data);
            cChaos.wire.sent.Clear();
            StressCheck(recorded.Count >= 50, "expected >= 50 recorded packets");

            // 6A-1: Shuffled + reversed + duplicated delivery
            var rng = new System.Random(6060);
            var shuffled = new List<byte[]>(recorded);
            shuffled.Reverse();
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                var tmp = shuffled[i];
                shuffled[i] = shuffled[j];
                shuffled[j] = tmp;
            }
            for (int i = 0; i < shuffled.Count; i++)
            {
                h.wire.incoming.Enqueue((1, shuffled[i]));
                if (i % 5 == 0) h.wire.incoming.Enqueue((1, shuffled[i])); // duplicate
            }
            Time.unscaledTime += 1f / 60f;
            Time.deltaTime = 1f / 60f;
            h.Update();
            StressCheck(h.ByPeer(1) != null && h.roster.Count == 8, "S6A-1 shuffled valid packets dropped peer");
            AssertRelayInvariants(h, "S6A-1 shuffled host", requireFull: true);

            // 6A-2: > 0.32s late blackout must auto-clear held movement/attack, followed by 260-packet flood (> 200 cap)
            var pChaos = h.ByPeer(1);
            pChaos.command.attack = true;
            pChaos.command.axis = new Vector2(0, 1);
            for (int t = 0; t < 24; t++) // 0.40s > 0.32s
            {
                Time.unscaledTime += 1f / 60f;
                Time.deltaTime = 1f / 60f;
                h.Update();
            }
            StressCheck(!pChaos.command.attack && pChaos.command.axis.x == 0 && pChaos.command.axis.y == 0,
                "S6A-2 stale >0.32s timeout did not clear runaway client command");

            // Enqueue 260 delayed shuffled packets at once (exceeding NetworkTick's 200-message cap)
            for (int i = 0; i < 260; i++)
                h.wire.incoming.Enqueue((1, shuffled[i % shuffled.Count]));
            Time.unscaledTime += 1f / 60f;
            Time.deltaTime = 1f / 60f;
            h.Update(); // Drains first 200
            StressCheck(h.wire.incoming.Count == 60, "S6A-2 expected 60 remaining after 200-msg cap, got " + h.wire.incoming.Count);
            Time.unscaledTime += 1f / 60f;
            Time.deltaTime = 1f / 60f;
            h.Update(); // Drains remaining 60
            StressCheck(h.wire.incoming.Count == 0 && h.ByPeer(1) != null, "S6A-2 remaining flood not drained cleanly");
            AssertRelayInvariants(h, "S6A-2 flood host", requireFull: true);

            // 6A-3: Interleaved out-of-order tap+swap in the same tick must never fire the wrong gun
            pChaos.gun = pChaos.primaryGun;
            int tapGunA = pChaos.gun;
            int tapGunB = WeaponPistol;
            int clipBeforeA = pChaos.clip[tapGunA];
            int clipBeforeB = pChaos.clip[tapGunB];
            pChaos.cool = 0;
            pChaos.reload = 0;
            var tapA = BuildRawPacket(w =>
            {
                w.Write((byte)Msg.Input); w.Write(pChaos.life);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write((byte)tapGunA); w.Write(false); w.Write(false); w.Write(false); w.Write(true); w.Write(false); w.Write(false); w.Write((byte)0);
                w.Write(1);
            });
            var releaseSwapB = BuildRawPacket(w =>
            {
                w.Write((byte)Msg.Input); w.Write(pChaos.life);
                w.Write(0f); w.Write(0f); w.Write(15f); w.Write(0f);
                w.Write((byte)tapGunB); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write((byte)0);
                w.Write(0);
            });
            h.wire.incoming.Enqueue((1, tapA));
            h.wire.incoming.Enqueue((1, releaseSwapB));
            Time.unscaledTime += 1f / 60f;
            Time.deltaTime = 1f / 60f;
            h.Update();
            StressCheck(pChaos.gun == tapGunB && pChaos.clip[tapGunA] == clipBeforeA && pChaos.clip[tapGunB] == clipBeforeB,
                "S6A-3 out-of-order tap leaked across weapon swap");

            // 6B: Late life-1 & life-2 packets arriving after respawn + round restart (life-3)
            h.Respawn(pChaos); // life -> 2
            h.Finish();
            h.Restart();       // round -> 2, life -> 3
            pChaos = h.ByPeer(1);
            StressCheck(pChaos.life == 3, "S6B expected life=3, got " + pChaos.life);
            int gunBeforeStale = pChaos.gun;
            int staleOtherGun = WeaponKnife;
            int staleSwitchGun = WeaponPistol;
            var staleLife1Attack = BuildRawPacket(w =>
            {
                w.Write((byte)Msg.Input);
                w.Write(1); // stale life=1
                w.Write(1f); w.Write(1f); w.Write(90f); w.Write(10f);
                w.Write((byte)staleOtherGun); w.Write(true); w.Write(true); w.Write(true); w.Write(true); w.Write(true); w.Write(false); w.Write((byte)0);
                w.Write(2);
            });

            // Sync round 2 to clients
            h.SendSnapshot();
            DeliverClient(h, cChaos, 1);
            foreach (var pair in healthy) DeliverClient(h, pair.client, pair.peer);
            DeliverClient(h, cExtra, 7);

            for (int k = 0; k < 20; k++)
                h.wire.incoming.Enqueue((1, staleLife1Attack));
            Time.unscaledTime += 1f / 60f;
            Time.deltaTime = 1f / 60f;
            h.Update();
            StressCheck(h.ByPeer(1) != null && pChaos.life == 3 && pChaos.gun == gunBeforeStale &&
                        pChaos.clip[gunBeforeStale] == Mag[gunBeforeStale] && !pChaos.command.attack && pChaos.fall <= 0,
                "S6B stale-life packet leaked or dropped peer");

            // Fresh life=3 packet must still work right away
            cChaos.Submit(new Intent { gun = staleSwitchGun, yaw = 45f });
            DeliverHost(cChaos, h, 1);
            StressCheck(pChaos.command.gun == staleSwitchGun && pChaos.command.yaw == 45f, "S6B fresh packet failed after stale burst");

            // 6C: Corrupt / hostile / out-of-range packets drop only the offender while preserving healthy peers & 8 seats
            cExtra.Home();
            h.wire.incoming.Enqueue((7, null));
            h.NetworkTick();

            var hostilePayloads = new (string label, byte[] data)[]
            {
                ("NaN axis", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(float.NaN); w.Write(0f); w.Write(0f); w.Write(0f); w.Write((byte)0); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })),
                ("Inf yaw", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(0f); w.Write(0f); w.Write(float.PositiveInfinity); w.Write(0f); w.Write((byte)0); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })),
                ("NegInf pitch", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(float.NegativeInfinity); w.Write((byte)0); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })),
                ("Axis > 1.01", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(1.5f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write((byte)0); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })),
                ("Yaw > 10000", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(0f); w.Write(0f); w.Write(10001f); w.Write(0f); w.Write((byte)0); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })),
                ("Pitch > 90", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(91f); w.Write((byte)0); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })),
                ("Gun >= Weapons", BuildRawPacket(w => { w.Write((byte)Msg.Input); w.Write(1); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write((byte)Weapons); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); w.Write(false); })), 
                ("Truncated Input", new byte[] { (byte)Msg.Input, 1, 0 }),
                ("Forged Snapshot", new byte[] { (byte)Msg.Snapshot, 1, 2, 3 }),
                ("Duplicate Hello", BuildRawPacket(w => { w.Write((byte)Msg.Hello); w.Write("ROGUE"); }))
            };

            int badPeer = 20;
            foreach (var item in hostilePayloads)
            {
                int pId = badPeer++;
                var cBad = StressAttach(h, pId, "BAD" + pId, 700 + pId);
                byte[] payload = item.data;
                int curLife = h.ByPeer(pId).life;
                if (payload.Length >= 5 && payload[0] == (byte)Msg.Input)
                {
                    payload = (byte[])payload.Clone();
                    Buffer.BlockCopy(BitConverter.GetBytes(curLife), 0, payload, 1, 4);
                }
                h.wire.incoming.Enqueue((pId, payload));
                // Also append a follow-up packet to verify blocked peers are skipped after drop
                h.wire.incoming.Enqueue((pId, staleLife1Attack));
                h.NetworkTick();

                StressCheck(h.wire.dropped.Contains(pId), "S6C failed to drop on " + item.label);
                StressCheck(h.ByPeer(pId) == null, "S6C retained peer on " + item.label);
                StressCheck(h.roster.Count == 8, "S6C roster broken after " + item.label);
                AssertRelayInvariants(h, "S6C after " + item.label, requireFull: true);
                cBad.Home();
            }

            // 6D: Late Msg.Shot & Msg.Damage referencing departed pilot IDs on client side must be ignored cleanly
            var staleShotToClient = BuildRawPacket(w =>
            {
                w.Write((byte)Msg.Shot);
                w.Write(999999);
                Vec(w, Vector3.forward * 5);
                Vec(w, -Vector3.forward);
                w.Write(true);
                w.Write(true);
                w.Write(1); w.Write((byte)0); w.Write(1);
            });
            var staleDmgToClient = BuildRawPacket(w =>
            {
                w.Write((byte)Msg.Damage);
                w.Write(999999);
                w.Write(cChaos.me.id);
                w.Write(24);
                w.Write((byte)0);
                w.Write((byte)HitZone.Chest);
                w.Write(false);
            });
            cChaos.wire.incoming.Enqueue((0, staleShotToClient));
            cChaos.wire.incoming.Enqueue((0, staleDmgToClient));
            cChaos.NetworkTick();

            // Confirm healthy peers + cChaos stayed connected and receive round-2 snapshots cleanly
            h.SendSnapshot();
            DeliverClient(h, cChaos, 1);
            StressCheck(cChaos.client && cChaos.roster.Count == 8, "S6 cChaos lost connection");
            foreach (var pair in healthy)
            {
                DeliverClient(h, pair.client, pair.peer);
                StressCheck(pair.client.client && pair.client.roster.Count == 8, $"S6 healthy peer {pair.peer} lost connection");
                AssertRelayInvariants(pair.client, $"S6 end peer={pair.peer}", requireFull: true);
                pair.client.Home();
            }
            cChaos.Home();
            h.Home();
            Console.WriteLine($"  S6 metrics: hostileCases={hostilePayloads.Length} staleIgnored=20 floodBursts=260 healthyPreserved=6");
        }

        public static int RunStressSuite()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            StressCase("S1 8-seat full room 1800 ticks intense combat & invariants", Stress1_FullRoom1800Ticks);
            StressCase("S2 20-wave join/leave/bot backfill & displacement churn", Stress2_Churn20Waves);
            StressCase("S3 5 consecutive round transitions with podium disconnects", Stress3_FiveRoundTransitionsWithPodiumReconnect);
            StressCase("S4 15/30/144/240 Hz violent jitter cooldown & reload consistency", Stress4_ExtremeJitter15_30_144_240Hz);
            StressCase("S5 all 4 weapons empty-reload swap & death/respawn boundaries", Stress5_EmptyReloadSwapAndDeathRespawnBoundaries);
            StressCase("S6 hostile out-of-order/late/flood/corrupt client input tolerance", Stress6_OutOfOrderAndLateClientInputTolerance);
            sw.Stop();
            Console.WriteLine($"STRESS {stressRan} PASS {stressRan - stressFailed} FAIL {stressFailed} ({sw.ElapsedMilliseconds} ms)");
            return stressFailed == 0 ? 0 : 1;
        }
    }

    public static class StressSuiteMain
    {
        public static int Main() => Relay.RunStressSuite();
    }
}
