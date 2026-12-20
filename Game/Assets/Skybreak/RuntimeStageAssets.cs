using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Skybreak
{
    // Procedural stages create native Mesh, Material and Texture objects at runtime.
    // Unity does not destroy those shared assets when their GameObject hierarchy is
    // destroyed, so keep ownership beside the generated root and release it together.
    internal sealed class RuntimeStageAssets : MonoBehaviour
    {
        readonly List<Object> owned = new List<Object>(16);

        internal void Own(Object asset)
        {
            if (asset && !owned.Contains(asset)) owned.Add(asset);
        }

        void OnDestroy()
        {
            for (int i = owned.Count - 1; i >= 0; --i)
            {
                Object asset = owned[i];
                if (!asset) continue;
                if (Application.isEditor && !Application.isPlaying) DestroyImmediate(asset);
                else Destroy(asset);
            }
            owned.Clear();
        }
    }
}
