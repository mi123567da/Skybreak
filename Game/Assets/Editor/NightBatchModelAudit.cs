using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Skybreak.Editor
{
    public static class NightBatchModelAudit
    {
        const int StageCount = 5;
        const float Epsilon = 0.001f;

        struct ColliderKey : IEquatable<ColliderKey>
        {
            readonly Vector3 center;
            readonly Vector3 size;
            readonly Quaternion rotation;
            public ColliderKey(Vector3 center, Vector3 size)
            {
                this.center = Quantize(center);
                this.size = Quantize(size);
                rotation = Quaternion.identity;
            }
            public ColliderKey(BoxCollider box)
            {
                center = Quantize(box.transform.TransformPoint(box.center));
                size = Quantize(box.size);
                rotation = Quantize(box.transform.rotation);
            }
            static Vector3 Quantize(Vector3 v) => new Vector3(
                Mathf.Round(v.x * 1000) / 1000f,
                Mathf.Round(v.y * 1000) / 1000f,
                Mathf.Round(v.z * 1000) / 1000f);
            static Quaternion Quantize(Quaternion q) => new Quaternion(
                Mathf.Round(q.x * 1000) / 1000f,
                Mathf.Round(q.y * 1000) / 1000f,
                Mathf.Round(q.z * 1000) / 1000f,
                Mathf.Round(q.w * 1000) / 1000f);
            public bool Equals(ColliderKey other) => center == other.center && size == other.size && rotation == other.rotation;
            public override bool Equals(object obj) => obj is ColliderKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(center, size, rotation);
            public override string ToString() => center.ToString("F3", CultureInfo.InvariantCulture) + " / " + size.ToString("F3", CultureInfo.InvariantCulture) +
                " / rot=" + rotation.eulerAngles.ToString("F1", CultureInfo.InvariantCulture);
        }

        [MenuItem("Skybreak/NightBatch Model Audit")]
        public static void Run()
        {
            string reportPath = "NightBatchArtifacts/reports/baseline-model-audit.txt";
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
            var output = new StringBuilder();
            output.AppendLine("SKYBREAK NIGHTBATCH MODEL AUDIT");
            output.AppendLine("UTC=" + DateTime.UtcNow.ToString("O"));
            output.AppendLine("Unity=" + Application.unityVersion);
            output.AppendLine();
            int totalSpawns = 0, blockedSpawns = 0, missingFloors = 0, duplicateColliders = 0;
            var previous = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                for (int id = 0; id < StageCount; id++)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Stages/Stage" + id + ".prefab");
                    if (!prefab)
                    {
                        output.AppendLine("stage=" + id + " MISSING_PREFAB");
                        continue;
                    }
                    var instance = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                    if (!instance)
                    {
                        output.AppendLine("stage=" + id + " INSTANTIATE_FAILED");
                        continue;
                    }
                    Physics.SyncTransforms();
                    var boxes = instance.GetComponentsInChildren<BoxCollider>(true);
                    var renderers = instance.GetComponentsInChildren<MeshRenderer>(true);
                    var filters = instance.GetComponentsInChildren<MeshFilter>(true);
                    var lods = instance.GetComponentsInChildren<LODGroup>(true);
                    var rotors = instance.GetComponentsInChildren<Skybreak.StageRotor>(true);
                    int shadowCasters = renderers.Count(r => r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off);
                    int shadowReceivers = renderers.Count(r => r.receiveShadows);
                    output.AppendLine("stage=" + id + " renderers=" + renderers.Length + " filters=" + filters.Length +
                        " boxColliders=" + boxes.Length + " lodGroups=" + lods.Length + " rotors=" + rotors.Length +
                        " shadowCasters=" + shadowCasters + " shadowReceivers=" + shadowReceivers);
                    var seen = new Dictionary<ColliderKey, List<string>>();
                    foreach (var box in boxes)
                    {
                        var key = new ColliderKey(box);
                        if (!seen.TryGetValue(key, out var names)) seen[key] = names = new List<string>();
                        names.Add(GetPath(box.transform, instance.transform));
                    }
                    foreach (var pair in seen.Where(p => p.Value.Count > 1))
                    {
                        duplicateColliders += pair.Value.Count - 1;
                        output.AppendLine("  duplicateCollider count=" + pair.Value.Count + " " + pair.Key);
                        foreach (var name in pair.Value) output.AppendLine("    " + name);
                    }
                    var stageBounds = new Bounds(instance.transform.position, Vector3.zero);
                    bool initialized = false;
                    foreach (var renderer in renderers)
                    {
                        if (!initialized) { stageBounds = renderer.bounds; initialized = true; }
                        else stageBounds.Encapsulate(renderer.bounds);
                    }
                    output.AppendLine("  bounds=" + stageBounds.center.ToString("F3", CultureInfo.InvariantCulture) +
                        " size=" + stageBounds.size.ToString("F3", CultureInfo.InvariantCulture));
                    foreach (var lod in lods)
                    {
                        var levels = lod.GetLODs();
                        for (int level = 0; level < levels.Length; level++)
                        {
                            long triangles = 0;
                            foreach (var renderer in levels[level].renderers)
                                triangles += MeshTriangles(renderer);
                            output.AppendLine("  lod=" + level + " threshold=" + levels[level].screenRelativeTransitionHeight.ToString("F3", CultureInfo.InvariantCulture) +
                                " renderers=" + levels[level].renderers.Length + " triangles=" + triangles);
                        }
                    }
                    for (int n = 0; n < 10; n++)
                    {
                        totalSpawns++;
                        var spawn = instance.transform.Find("Spawn" + n);
                        if (!spawn)
                        {
                            blockedSpawns++;
                            output.AppendLine("  spawn=" + n + " MISSING");
                            continue;
                        }
                        bool blocked = Physics.CheckCapsule(spawn.position + Vector3.up * .45f,
                            spawn.position + Vector3.up * 1.52f, .36f, 1, QueryTriggerInteraction.Ignore);
                        bool floor = Physics.Raycast(spawn.position + Vector3.up * .18f, Vector3.down, .42f, 1,
                            QueryTriggerInteraction.Ignore);
                        if (blocked) blockedSpawns++;
                        if (!floor) missingFloors++;
                        if (blocked || !floor)
                            output.AppendLine("  spawn=" + n + " blocked=" + blocked + " floor=" + floor +
                                " pos=" + spawn.position.ToString("F3", CultureInfo.InvariantCulture));
                    }
                    if (lods.Length == 0) output.AppendLine("  finding=NO_LOD_GROUP");
                    if (boxes.Length == 0) output.AppendLine("  finding=NO_COLLISION");
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded && !scene.isDirty)
                    EditorSceneManager.CloseScene(scene, true);
            }
            output.AppendLine();
            output.AppendLine("totals spawns=" + totalSpawns + " blockedSpawns=" + blockedSpawns +
                " missingFloors=" + missingFloors + " duplicateColliderExtra=" + duplicateColliders);
            File.WriteAllText(reportPath, output.ToString(), new UTF8Encoding(false));
            Debug.Log(output.ToString());
            AssetDatabase.Refresh();
        }

        static Bounds WorldBounds(BoxCollider box)
        {
            var center = box.transform.TransformPoint(box.center);
            var ext = Abs(box.transform.rotation * Vector3.Scale(box.size * .5f, box.transform.lossyScale));
            return new Bounds(center, ext * 2);
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        static long MeshTriangles(Renderer renderer)
        {
            var filter = renderer ? renderer.GetComponent<MeshFilter>() : null;
            if (!filter || !filter.sharedMesh) return 0;
            long triangles = 0;
            for (int i = 0; i < filter.sharedMesh.subMeshCount; i++)
                triangles += filter.sharedMesh.GetIndexCount(i) / 3;
            return triangles;
        }

        static string GetPath(Transform child, Transform root)
        {
            var names = new List<string>();
            for (var t = child; t && t != root; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }
    }
}
