using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Skybreak
{
    // Resources keeps its own native cache, but each lookup still has to resolve a
    // string and a type. Keep the small set of runtime assets behind one entry point
    // so repeated map and rig setup cannot silently diverge.
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    internal static class RuntimeAssetCache
    {
        static readonly Dictionary<string, Object> assets = new Dictionary<string, Object>(32);
        static readonly Dictionary<string, ResourceRequest> pending = new Dictionary<string, ResourceRequest>(8);
        static readonly HashSet<string> missing = new HashSet<string>();
        static readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>(8);
        static int synchronousLoads, asynchronousLoads, cacheHits, failures;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            assets.Clear();
            pending.Clear();
            missing.Clear();
            shaders.Clear();
            synchronousLoads = asynchronousLoads = cacheHits = failures = 0;
        }

        internal static string StageKey(int index) => "Stages/Stage" + index;
        internal static string HullKey(int index) => "HullFinish" + (index == 0 ? "" : index.ToString());

        static string Key<T>(string path) where T : Object => typeof(T).FullName + "|" + path;

        internal static T Required<T>(string path, string owner) where T : Object
        {
            return Load<T>(path, true, owner);
        }

        internal static T Optional<T>(string path, string owner) where T : Object
        {
            return Load<T>(path, false, owner);
        }

        static T Load<T>(string path, bool required, string owner) where T : Object
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Resource path is empty.", nameof(path));

            string key = Key<T>(path);
            if (assets.TryGetValue(key, out var cached))
            {
                if (cached)
                {
                    ++cacheHits;
                    return cached as T;
                }
                assets.Remove(key);
            }

            ++synchronousLoads;
            T asset = Resources.Load<T>(path);
            if (asset)
            {
                assets[key] = asset;
                return asset;
            }

            if (required) ReportMissing<T>(path, owner);
            return null;
        }

        internal static Shader RequiredShader(string name, string owner)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Shader name is empty.", nameof(name));
            if (shaders.TryGetValue(name, out var cached) && cached)
            {
                ++cacheHits;
                return cached;
            }

            ++synchronousLoads;
            var shader = Shader.Find(name);
            if (shader)
            {
                shaders[name] = shader;
                return shader;
            }

            ReportMissingShader(name, owner);
            return null;
        }

        internal static Shader OptionalShader(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (shaders.TryGetValue(name, out var cached) && cached)
            {
                ++cacheHits;
                return cached;
            }

            ++synchronousLoads;
            var shader = Shader.Find(name);
            if (shader)
            {
                shaders[name] = shader;
                return shader;
            }

            return null;
        }

        // Preload one asset at a time from a coroutine. The caller decides the
        // memory budget, and only one next-stage prefab is ever requested here.
        static readonly Dictionary<string, int> generations = new Dictionary<string, int>();

        internal static IEnumerator Preload<T>(string path, bool required, string owner) where T : Object
        {
            string key = Key<T>(path);
            PrunePending(key);
            int gen = generations.TryGetValue(key, out var g) ? g : 0;
            if (assets.TryGetValue(key, out var cached) && cached)
            {
                if (pending.TryGetValue(key, out var done) && (done == null || done.isDone))
                    pending.Remove(key);
                ++cacheHits;
                yield break;
            }

            if (pending.TryGetValue(key, out var request))
            {
                if (request == null)
                {
                    pending.Remove(key);
                }
                else if (request.isDone)
                {
                    pending.Remove(key);
                    var loaded = request.asset as T;
                    if (loaded)
                    {
                        assets[key] = loaded;
                        yield break;
                    }
                    if (required)
                        ReportMissing<T>(path, owner);
                    yield break;
                }
            }

            if (!pending.TryGetValue(key, out request))
            {
                request = Resources.LoadAsync<T>(path);
                pending[key] = request;
                ++asynchronousLoads;
            }
            yield return request;

            if (pending.TryGetValue(key, out var current) && current == request)
                pending.Remove(key);

            int curGen = generations.TryGetValue(key, out var latestGen) ? latestGen : 0;
            if (curGen != gen) yield break;

            var asset = request.asset as T;
            if (asset)
            {
                assets[key] = asset;
                yield break;
            }

            if (required)
                ReportMissing<T>(path, owner);
        }

        internal static bool IsCached<T>(string path) where T : Object
        {
            return assets.TryGetValue(Key<T>(path), out var asset) && asset;
        }

        // Used only when a texture was deliberately replaced by a safe runtime copy.
        // It prevents a later lookup from returning an unloaded native object.
        internal static void Forget<T>(string path) where T : Object
        {
            string key = Key<T>(path);
            assets.Remove(key);
            pending.Remove(key);
            generations[key] = (generations.TryGetValue(key, out var g) ? g : 0) + 1;
            PrunePending();
        }

        static void PrunePending(string skipKey = null)
        {
            if (pending.Count == 0) return;
            List<string> stale = null;
            foreach (var pair in pending)
            {
                if (pair.Key == skipKey) continue;
                if (pair.Value == null || pair.Value.isDone)
                {
                    if (stale == null) stale = new List<string>(pending.Count);
                    stale.Add(pair.Key);
                }
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; ++i)
                pending.Remove(stale[i]);
        }

        internal static void LogStats(string reason)
        {
            Debug.Log($"[ASSETS] {reason} sync={synchronousLoads} async={asynchronousLoads} " +
                $"cacheHits={cacheHits} missing={failures} retained={assets.Count}");
        }

        static void ReportMissing<T>(string path, string owner) where T : Object
        {
            string key = Key<T>(path);
            ++failures;
            if (missing.Add(key))
                Debug.LogError($"[ASSETS][MISSING] {typeof(T).Name} Resources/{path} required by {owner}. " +
                    "Check the generated Resources asset and its import settings.");
            throw new InvalidOperationException($"Missing {typeof(T).Name} Resources/{path} required by {owner}.");
        }

        static void ReportMissingShader(string name, string owner)
        {
            ++failures;
            string key = "shader|" + name;
            if (missing.Add(key))
                Debug.LogError($"[ASSETS][MISSING] Shader {name} required by {owner}. " +
                    "Check URP shader inclusion and stripping settings.");
            throw new InvalidOperationException($"Missing shader {name} required by {owner}.");
        }
    }
}
