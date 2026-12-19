#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Skybreak.Editor
{
    public static class StageBaker
    {
        const int StageCount = 5, SpawnCount = 10;
        const string Prefabs = "Assets/Resources/Stages";
        const string Data = "Assets/GeneratedStages";
        const ImportAssetOptions Reload = ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport;

        static string Key(int id) => "Stages/Stage" + id;
        static string PrefabPath(int id) => Prefabs + "/Stage" + id + ".prefab";
        static string DataPath(int id) => Data + "/GeneratedStage" + id + ".asset";

        [MenuItem("Skybreak/Bake All Stages")]
        public static void BakeAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
                throw new InvalidOperationException("Bake stages in Edit Mode before starting a player build.");

            // Check the whole set first. Resources keys are shared across all Resources folders.
            var paths = AssetDatabase.GetAllAssetPaths();
            for (int id = 0; id < StageCount; ++id)
            {
                string suffix = "/Resources/" + Key(id);
                foreach (string path in paths)
                    if (path != PrefabPath(id) && Path.ChangeExtension(path, null).EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Duplicate stage Resources key at " + path);
                CheckOutput(PrefabPath(id));
                CheckOutput(DataPath(id));
            }

            EnsureFolder("Assets/Resources");
            EnsureFolder(Prefabs);
            EnsureFolder(Data);

            Scene previous = SceneManager.GetActiveScene();
            Scene scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                if (SceneManager.GetActiveScene() != scratch && !SceneManager.SetActiveScene(scratch))
                    throw new InvalidOperationException("Could not isolate the stage bake.");
                for (int id = 0; id < StageCount; ++id)
                    Bake(id);
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scratch, true);
            }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            if (Directory.Exists(path) || File.Exists(path) || File.Exists(path + ".meta") ||
                string.IsNullOrEmpty(AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1))) ||
                !AssetDatabase.IsValidFolder(path))
                throw new IOException("Cannot create stage directory " + path);
        }

        // Bind ownership to the exact path and GUID. No folder clearing or wildcard deletion.
        static string Owner(string path) => "Skybreak.StageBaker/1|" + path + "|" + AssetDatabase.AssetPathToGUID(path);

        static void CheckOutput(string path)
        {
            var importer = AssetImporter.GetAtPath(path);
            if (!importer && !File.Exists(path) && !Directory.Exists(path) && !File.Exists(path + ".meta")) return;
            if (!importer || !File.Exists(path) || importer.userData != Owner(path))
                throw new IOException("StageBaker will not overwrite an unowned path: " + path);
        }

        static void MarkOutput(string path)
        {
            var importer = AssetImporter.GetAtPath(path);
            if (!importer) throw new IOException("Missing stage importer at " + path);
            importer.userData = Owner(path);
            AssetDatabase.WriteImportSettingsIfDirty(path);
        }

        static void Bake(int id)
        {
            var stage = new GameObject("Stage" + id);
            var pending = new List<Object>();
            try
            {
                Vector3[] starts = Skybreak.Arena.Build(stage.transform, id);
                string before = Inspect(stage, pending);
                // The 2048-square deck and signage sheet ships compressed, including its mips.
                // Stored PNGs already use their own importer settings. Only generated RGBA is converted.
                foreach (Object part in pending)
                    if (part is Texture2D tex && tex.format == TextureFormat.RGBA32)
                    {
                        EditorUtility.CompressTexture(tex, TextureFormat.BC7, TextureCompressionQuality.Normal);
                        if (tex.format != TextureFormat.BC7) throw new IOException("Cannot compress " + tex.name);
                    }
                var renderers = stage.GetComponentsInChildren<MeshRenderer>(true);
                long triangles = 0;
                foreach(var f in stage.GetComponentsInChildren<MeshFilter>(true))
                    for(int m=0;m<f.sharedMesh.subMeshCount;m++)triangles+=f.sharedMesh.GetIndexCount(m)/3;
                Debug.Log($"[LAYOUT] stage={id} renderers={renderers.Length} triangles={triangles}");
                if (starts == null || starts.Length != SpawnCount)
                    throw new InvalidOperationException(stage.name + " must return ten world-space starts.");
                for (int i = 0; i < SpawnCount; ++i)
                {
                    string name = "Spawn" + i;
                    if (stage.transform.Find(name) || !float.IsFinite(starts[i].sqrMagnitude))
                        throw new InvalidOperationException(stage.name + " has an invalid or duplicate " + name);
                    Transform spawn = new GameObject(name).transform;
                    spawn.SetParent(stage.transform, false);
                    spawn.localPosition = stage.transform.InverseTransformPoint(starts[i]);
                }

                string data = DataPath(id), prefab = PrefabPath(id);
                SaveData(data, pending, stage.GetComponentsInChildren<MeshCollider>(true));
                CheckOutput(prefab);
                PrefabUtility.SaveAsPrefabAsset(stage, prefab, out bool saved);
                if (!saved) throw new IOException("Could not save " + prefab);
                MarkOutput(prefab);

                // Reimport both files before testing the same lookup used by the player.
                AssetDatabase.ImportAsset(data, Reload);
                AssetDatabase.ImportAsset(prefab, Reload);
                CheckOutput(data);
                CheckOutput(prefab);
                GameObject loaded = Resources.Load<GameObject>(Key(id));
                var after=loaded ? Inspect(loaded,null) : "";
                int savedCount=AssetDatabase.LoadAllAssetsAtPath(data).Length;
                if (!loaded || AssetDatabase.GetAssetPath(loaded) != prefab || before != after || savedCount < pending.Count){
                    int k=0;
                    while(k<before.Length && k<after.Length && before[k]==after[k])k++;
                    string Window(string s)=>s.Substring(Math.Max(0,k-30),Math.Min(125,s.Length-Math.Max(0,k-30)));
                    throw new InvalidOperationException($"Stage data did not round-trip: {prefab} objects={savedCount}/{pending.Count} mismatch@{k} before={Window(before)} after={Window(after)}");
                }
                for (int i = 0; i < SpawnCount; ++i)
                {
                    Transform spawn = loaded.transform.Find("Spawn" + i);
                    if (!spawn || spawn.childCount != 0 || spawn.position != starts[i])
                        throw new InvalidOperationException(prefab + " lost Spawn" + i);
                }
                Debug.Log($"[StageBaker] {prefab} verified, {pending.Count} generated assets, " +
                          $"{loaded.GetComponentsInChildren<Collider>(true).Length} colliders, {SpawnCount} spawns.");
            }
            finally
            {
                Object.DestroyImmediate(stage);
                foreach (Object obj in pending)
                    if (obj && !EditorUtility.IsPersistent(obj)) Object.DestroyImmediate(obj);
            }
        }

        static void SaveData(string path, List<Object> objects, MeshCollider[] colliders)
        {
            if (objects.Count == 0) throw new InvalidOperationException("Arena generated no stage geometry.");
            foreach (Object obj in objects)
            {
                if ((obj is Mesh mesh && !mesh.isReadable) || (obj is Texture2D tex && !tex.isReadable))
                    throw new InvalidOperationException(obj.name + " discarded its CPU data. In Arena.cs use " +
                        "UploadMeshData(!Application.isEditor) and Apply(updateMipmaps, !Application.isEditor).");
            }

            CheckOutput(path);
            // Persist the actual shared objects in dependency order. All renderer and collider
            // references remain intact, including multiple materials using the same palette.
            Object main = objects[0];
            AssetDatabase.CreateAsset(main, path);
            if (AssetDatabase.GetAssetPath(main) != path) throw new IOException("Could not create " + path);
            MarkOutput(path);
            for (int i = 1; i < objects.Count; ++i)
                AssetDatabase.AddObjectToAsset(objects[i], main);
            foreach (Object obj in objects)
            {
                if (AssetDatabase.GetAssetPath(obj) != path)
                    throw new IOException("Lost " + obj.name + " while saving " + path);
                EditorUtility.SetDirty(obj);
            }
            AssetDatabase.SaveAssetIfDirty(main);

            // Change only the serialized player read/write flag, after storing the data.
            // Never discard the editor buffers via UploadMeshData(true) / Apply(..., true).
            // Keep any physics meshes readable for non-default collider cooking.
            foreach (Object obj in objects)
            {
                if (obj is Mesh mesh && Array.Exists(colliders, c => c.sharedMesh == mesh)) continue;
                if (!(obj is Mesh) && !(obj is Texture2D)) continue;
                using (var serialized = new SerializedObject(obj))
                {
                    var readable = serialized.FindProperty("m_IsReadable");
                    if (readable == null || readable.propertyType != SerializedPropertyType.Boolean) continue;
                    readable.boolValue = false;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            AssetDatabase.SaveAssetIfDirty(main);
        }

        // Compare generated and reloaded geometry, colliders, shader bindings and texture slots.
        // A null output list means every reference must already be persistent.
        static string Inspect(GameObject root, List<Object> output)
        {
            var seen = new HashSet<Object>();
            var info = new StringBuilder();
            bool Collect(Object obj)
            {
                if (!obj) throw new InvalidOperationException(root.name + " has a missing asset.");
                if (!seen.Add(obj) || EditorUtility.IsPersistent(obj)) return false;
                if (output == null) throw new InvalidOperationException("Unsaved stage asset: " + obj.name);
                return true;
            }

            void CheckMesh(Mesh mesh)
            {
                if (Collect(mesh)) output.Add(mesh);
                if (mesh.vertexCount == 0 || mesh.subMeshCount == 0)
                    throw new InvalidOperationException("Empty mesh on " + root.name);
                info.Append("M").Append(mesh.vertexCount);
                for (int i = 0; i < mesh.subMeshCount; ++i) info.Append('/').Append(mesh.GetIndexCount(i));
            }

            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            var colliders = root.GetComponentsInChildren<Collider>(true);
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (filters.Length == 0 || colliders.Length == 0 || renderers.Length == 0)
                throw new InvalidOperationException("Incomplete stage hierarchy: " + root.name);
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                // The ten markers are appended after inspecting Arena, then verified separately.
                if (output == null && t.parent == root.transform && t.GetSiblingIndex() >= root.transform.childCount - SpawnCount)
                    continue;
                info.Append('|').Append(t.name).Append(t.childCount - (t == root.transform && output == null ? SpawnCount : 0));
                info.Append(t.gameObject.activeSelf).Append(t.gameObject.layer).Append(t.localPosition.ToString("F4"));
                info.Append(t.localRotation.ToString("F4")).Append(t.localScale.ToString("F4"));
            }
            foreach (MeshFilter filter in filters) CheckMesh(filter.sharedMesh);
            foreach (Collider c in colliders)
            {
                info.Append(c.GetType().Name).Append(c.enabled).Append(c.isTrigger).Append(c.gameObject.layer);
                info.Append(c.transform.GetSiblingIndex());
                if (c is BoxCollider box) info.Append(box.center.ToString("F4")).Append(box.size.ToString("F4"));
                if (c is MeshCollider mc) CheckMesh(mc.sharedMesh);
            }
            foreach (Renderer r in renderers)
            {
                if (r is SkinnedMeshRenderer skin) CheckMesh(skin.sharedMesh);
                info.Append(r.name).Append(r.enabled).Append(r.shadowCastingMode).Append(r.receiveShadows);
                Material[] materials = r.sharedMaterials;
                if (materials.Length == 0) throw new InvalidOperationException("No material on " + r.name);
                foreach (Material material in materials)
                {
                    bool generated = Collect(material);
                    if (!material.shader || material.shader.name == "Hidden/InternalErrorShader")
                        throw new InvalidOperationException("Missing shader on " + r.name);
                    // URP synchronizes the compatibility alias when the material is imported.
                    if(generated && material.HasProperty("_MainTex") && material.HasProperty("_BaseMap"))
                        material.SetTexture("_MainTex",material.GetTexture("_BaseMap"));
                    info.Append(material.name).Append('/').Append(material.shader.name);
                    foreach (string slot in material.GetTexturePropertyNames())
                    {
                        Texture texture = material.GetTexture(slot);
                        if (!texture) continue;
                        if (Collect(texture)) output.Add(texture);
                        info.Append(slot).Append(texture.name).Append(texture.width).Append('x').Append(texture.height);
                        info.Append(texture.mipmapCount).Append(texture.filterMode).Append(texture.wrapMode);
                    }
                    if (generated) output.Add(material);
                }
            }
            return info.ToString();
        }
    }
}
#endif
