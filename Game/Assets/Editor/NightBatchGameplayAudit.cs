#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Skybreak.Editor
{
    public static class NightBatchGameplayAudit
    {
        const int StageCount = 5;
        const float SpawnEyeHeight = 1.45f;
        const float MinimumFirstSpawnEdge = 2.4f;

        [MenuItem("Skybreak/Night Batch Gameplay Audit")]
        public static void Run()
        {
            var report = new StringBuilder();
            report.AppendLine("SKYBREAK NIGHT BATCH GAMEPLAY AUDIT");
            report.AppendLine("Generated from Arena.Build in the isolated gameplay worktree.");
            report.AppendLine("Metrics are geometry and navigation probes, not player preference claims.");

            for (int stage = 0; stage < StageCount; ++stage)
            {
                var root = new GameObject("NightBatchAuditStage" + stage);
                try
                {
                    Vector3[] starts = Arena.Build(root.transform, stage);
                    Physics.SyncTransforms();
                    Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
                    Bounds bounds = colliders.Length == 0
                        ? new Bounds(Vector3.zero, Vector3.zero)
                        : colliders[0].bounds;
                    for (int i = 1; i < colliders.Length; ++i) bounds.Encapsulate(colliders[i].bounds);

                    int badSpawn = 0;
                    float nearestPair = float.PositiveInfinity;
                    int visiblePairs = 0;
                    int pairCount = 0;
                    float minEdge = float.PositiveInfinity;
                    float forcedPlayerEdge = float.PositiveInfinity;
                    for (int i = 0; i < starts.Length; ++i)
                    {
                        Vector3 spawn = starts[i];
                        bool blocked = Physics.CheckCapsule(
                            spawn + Vector3.up * .45f, spawn + Vector3.up * 1.52f,
                            .36f, 1, QueryTriggerInteraction.Ignore);
                        bool grounded = Physics.Raycast(
                            spawn + Vector3.up * .18f, Vector3.down, .42f, 1,
                            QueryTriggerInteraction.Ignore);
                        if (blocked || !grounded) ++badSpawn;
                        minEdge = Mathf.Min(minEdge,
                            spawn.x - bounds.min.x, bounds.max.x - spawn.x,
                            spawn.z - bounds.min.z, bounds.max.z - spawn.z);
                        if (i == 6)
                            forcedPlayerEdge = Mathf.Min(
                                spawn.x - bounds.min.x, bounds.max.x - spawn.x,
                                spawn.z - bounds.min.z, bounds.max.z - spawn.z);

                        for (int j = i + 1; j < starts.Length; ++j)
                        {
                            float distance = Vector3.Distance(starts[i], starts[j]);
                            nearestPair = Mathf.Min(nearestPair, distance);
                            ++pairCount;
                            bool visible = !Physics.Linecast(
                                starts[i] + Vector3.up * SpawnEyeHeight,
                                starts[j] + Vector3.up * SpawnEyeHeight,
                                1, QueryTriggerInteraction.Ignore);
                            if (visible) ++visiblePairs;
                            if (visible)
                                report.AppendLine(string.Format("  VISIBLE {0}-{1} distance={2:F2}",
                                    i, j, distance));
                        }
                    }

                    var nav = new ArenaNav();
                    nav.Bake(starts);
                    int unreachable = 0;
                    float shortestRouteProbe = float.PositiveInfinity;
                    for (int i = 0; i < starts.Length; ++i)
                    {
                        for (int j = 0; j < starts.Length; ++j)
                        {
                            if (i == j) continue;
                            float distance = Vector3.Distance(starts[i], starts[j]);
                            Vector3 steer = nav.Steer(i * 100 + j + 1, starts[i], starts[j]);
                            if (steer.sqrMagnitude < .0001f && distance > .5f) ++unreachable;
                            else shortestRouteProbe = Mathf.Min(shortestRouteProbe, distance);
                        }
                    }

                    report.AppendLine(string.Format(
                        "STAGE {0} colliders={1} spawns={2} badSpawn={3} nearestPair={4:F2} visiblePairs={5}/{6} " +
                        "unreachableSteer={7} edgeMargin={8:F2} forcedPlayerEdge={9:F2} " +
                        "bounds=({10:F2},{11:F2})-({12:F2},{13:F2})",
                        stage, colliders.Length, starts.Length, badSpawn, nearestPair, visiblePairs, pairCount,
                        unreachable, minEdge, forcedPlayerEdge, bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z));
                    if (badSpawn != 0 || unreachable != 0 || forcedPlayerEdge < MinimumFirstSpawnEdge)
                        throw new InvalidOperationException(string.Format(
                            "Gameplay gate failed on stage {0}: badSpawn={1}, unreachableSteer={2}, " +
                            "forcedPlayerEdge={3:F2} < {4:F2}", stage, badSpawn, unreachable,
                            forcedPlayerEdge, MinimumFirstSpawnEdge));
                    for (int i = 0; i < starts.Length; ++i)
                        report.AppendLine(string.Format("  SPAWN {0} {1:F2},{2:F2},{3:F2}",
                            i, starts[i].x, starts[i].y, starts[i].z));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }

            string folder = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "NightBatch");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "gameplay-audit-baseline.txt");
            File.WriteAllText(path, report.ToString(), Encoding.UTF8);
            Debug.Log("Night batch gameplay audit written to " + path);
        }
    }
}
#endif
