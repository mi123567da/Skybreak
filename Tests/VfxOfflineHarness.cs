using System;
using System.Diagnostics;
using System.Reflection;
using UnityEngine;
using Skybreak;

public static class VfxOfflineHarness
{
    struct PoolSnapshot
    {
        public int traces, hits, bits, waves;
    }

    static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Type effectsType;
    static object effects;
    static MethodInfo clear, shot, pulse, build;
    static FieldInfo vertices;
    static readonly FieldInfo[] pools = new FieldInfo[4];

    static void Fail(string message)
    {
        throw new InvalidOperationException(message);
    }

    static void Require(bool value, string message)
    {
        if (!value) Fail(message);
    }

    static int PoolCount(FieldInfo poolField)
    {
        object pool = poolField.GetValue(effects);
        return (int)pool.GetType().GetField("count", Any).GetValue(pool);
    }

    static int PoolCapacity(FieldInfo poolField)
    {
        object pool = poolField.GetValue(effects);
        Array items = (Array)pool.GetType().GetField("items", Any).GetValue(pool);
        return items.Length;
    }

    static PoolSnapshot Snapshot()
    {
        return new PoolSnapshot
        {
            traces = PoolCount(pools[0]),
            hits = PoolCount(pools[1]),
            bits = PoolCount(pools[2]),
            waves = PoolCount(pools[3])
        };
    }

    static int Build(float now)
    {
        return (int)build.Invoke(effects, new object[]
        {
            now,
            new Vector3(0f, 1.5f, -2f),
            Vector3.right,
            Vector3.up,
            Mathf.Tan(35f * Mathf.Deg2Rad),
            16f / 9f
        });
    }

    static void Shot(Vector3 muzzle, Vector3 end, Vector3 normal, bool flesh, int weapon, float now, bool trace, bool stamp)
    {
        shot.Invoke(effects, new object[]
        {
            muzzle, end, normal, flesh, weapon, true, now, trace, stamp
        });
    }

    static void Reset()
    {
        clear.Invoke(effects, null);
    }

    static void Initialize()
    {
        effectsType = typeof(ImpactFX).GetNestedType("Effects", BindingFlags.NonPublic);
        Require(effectsType != null, "ImpactFX.Effects missing");
        effects = Activator.CreateInstance(effectsType, true);
        clear = effectsType.GetMethod("Clear", Any);
        shot = effectsType.GetMethod("Shot", Any);
        pulse = effectsType.GetMethod("Pulse", Any);
        build = effectsType.GetMethod("Build", Any);
        vertices = effectsType.GetField("vertices", Any);
        pools[0] = effectsType.GetField("traces", Any);
        pools[1] = effectsType.GetField("hits", Any);
        pools[2] = effectsType.GetField("bits", Any);
        pools[3] = effectsType.GetField("waves", Any);
        Require(clear != null && shot != null && pulse != null && build != null, "ImpactFX.Effects API missing");
        Require(vertices != null && pools[0] != null && pools[1] != null && pools[2] != null && pools[3] != null,
            "ImpactFX pool fields missing");
    }

    static void TestEveryWeapon()
    {
        Console.WriteLine("[WEAPONS]");
        for (int weapon = 0; weapon < 4; ++weapon)
        {
            Reset();
            Shot(new Vector3(.35f, 1.35f, 0f), new Vector3(0f, 1.5f, 30f), Vector3.zero, false,
                weapon, 0f, true, false);
            PoolSnapshot miss = Snapshot();
            int missVertices = Build(.016f);
            Require(miss.traces == 1, "weapon " + weapon + " miss did not enqueue one trace");
            Require(missVertices > 0, "weapon " + weapon + " trace produced no geometry");

            Reset();
            Shot(new Vector3(.35f, 1.35f, 0f), new Vector3(0f, 1.5f, 10f), Vector3.back, true,
                weapon, 0f, false, false);
            PoolSnapshot hit = Snapshot();
            int hitVertices = Build(.016f);
            Require(hit.hits == 1 && hit.bits > 0, "weapon " + weapon + " flesh hit feedback missing");
            Require(hitVertices > 0, "weapon " + weapon + " flesh hit produced no geometry");

            Console.WriteLine(string.Format(
                "weapon={0} missTrace={1} missVertices={2} fleshHits={3} fleshBits={4} fleshVertices={5}",
                weapon, miss.traces, missVertices, hit.hits, hit.bits, hitVertices));
        }
    }

    static void TestUnsupportedSurfaceDoesNotChurnContact()
    {
        Reset();
        Shot(new Vector3(.35f, 1.35f, 0f), new Vector3(0f, 1.5f, 10f), Vector3.back, false,
            0, 0f, false, false);
        PoolSnapshot before = Snapshot();
        int verticesBefore = Build(.016f);
        bool optimized = Environment.GetEnvironmentVariable("SKYBREAK_VFX_EXPECT_OPTIMIZED") == "1";
        Require(before.hits == (optimized ? 0 : 1), optimized
            ? "unsupported hard hit retained an invisible contact"
            : "baseline unsupported hard hit did not retain its reference contact");
        Require(before.bits > 0 && verticesBefore > 0, "unsupported hard hit lost sparks");
        Console.WriteLine(string.Format("[UNSUPPORTED_SURFACE] hits={0} bits={1} vertices={2}",
            before.hits, before.bits, verticesBefore));
    }

    static void TestRecycle()
    {
        Reset();
        pulse.Invoke(effects, new object[] { new Vector3(0f, 0f, 12f), false, 0f });
        for (int i = 0; i < 240; ++i) Build(i / 60f);
        PoolSnapshot afterPulse = Snapshot();
        Require(afterPulse.traces == 0 && afterPulse.hits == 0 && afterPulse.bits == 0 && afterPulse.waves == 0,
            "elimination effects did not fully recycle");

        Reset();
        for (int i = 0; i < 400; ++i)
        {
            float now = i / 60f;
            for (int player = 0; player < 8; ++player)
            {
                float x = (player - 3.5f) * .7f;
                Vector3 muzzle = new Vector3(x, 1.5f, 0f);
                Vector3 end = new Vector3(x, 1.5f, 10f + player * .15f);
                shot.Invoke(effects, new object[] { muzzle, end, Vector3.back, true, player % 4, true, now, false, false });
            }
            if (i % 36 == 0)
                for (int pellet = 0; pellet < 9; ++pellet)
                    shot.Invoke(effects, new object[]
                    {
                        new Vector3(0f, 1.5f, 0f), new Vector3(.02f * pellet, 1.5f, 10f), Vector3.back,
                        true, 1, true, now, false, false
                    });
            Build(now);
        }
        PoolSnapshot peak = Snapshot();
        for (int i = 400; i < 640; ++i) Build(i / 60f);
        PoolSnapshot after = Snapshot();
        Require(after.traces == 0 && after.hits == 0 && after.bits == 0 && after.waves == 0,
            "mixed burst effects leaked after their lifetime");
        Require(peak.traces <= PoolCapacity(pools[0]) && peak.hits <= PoolCapacity(pools[1]) &&
            peak.bits <= PoolCapacity(pools[2]) && peak.waves <= PoolCapacity(pools[3]),
            "pool count exceeded capacity");
        Console.WriteLine(string.Format("[RECYCLE] peak traces={0} hits={1} bits={2} waves={3} after={4}/{5}/{6}/{7}",
            peak.traces, peak.hits, peak.bits, peak.waves, after.traces, after.hits, after.bits, after.waves));
    }

    static void TestFrameCost()
    {
        Reset();
        Stopwatch timer = Stopwatch.StartNew();
        long[] samples = new long[600];
        int maxVertices = 0;
        for (int frame = 0; frame < samples.Length; ++frame)
        {
            float now = frame / 60f;
            if (frame % 6 == 0)
                for (int player = 0; player < 8; ++player)
                    shot.Invoke(effects, new object[]
                    {
                        new Vector3((player - 3.5f) * .7f, 1.5f, 0f),
                        new Vector3((player - 3.5f) * .7f, 1.5f, 10f),
                        Vector3.back, true, player % 4, true, now, false, false
                    });
            if (frame % 36 == 0)
                for (int pellet = 0; pellet < 9; ++pellet)
                    Shot(new Vector3(.35f + .01f * pellet, 1.35f, 0f), new Vector3(0f, 1.5f, 10f),
                        Vector3.back, true, 1, now, false, false);
            timer.Restart();
            int count = Build(now);
            timer.Stop();
            samples[frame] = timer.ElapsedTicks;
            if (count > maxVertices) maxVertices = count;
        }
        Array.Sort(samples);
        double tickMs = 1000.0 / Stopwatch.Frequency;
        long sum = 0;
        for (int i = 0; i < samples.Length; ++i) sum += samples[i];
        Console.WriteLine(string.Format("[FRAME] avgMs={0:F4} p95Ms={1:F4} worstMs={2:F4} maxVertices={3}",
            sum * tickMs / samples.Length, samples[(int)(samples.Length * .95)] * tickMs,
            samples[samples.Length - 1] * tickMs, maxVertices));
    }

    public static void Main()
    {
        Initialize();
        TestEveryWeapon();
        TestUnsupportedSurfaceDoesNotChurnContact();
        TestRecycle();
        TestFrameCost();
        Console.WriteLine("VFX_OFFLINE PASS");
    }
}
