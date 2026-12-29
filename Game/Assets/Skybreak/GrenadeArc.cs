using UnityEngine;

namespace Skybreak
{
    // 轻量化零 GC HE-1 手雷抛物线落点预览组件：
    // 与 Combat.cs 的投掷初速度与重力积分完全同源，遇墙体/地面射线截停并显示落点提示点。
    public sealed class GrenadeArc : MonoBehaviour
    {
        const int MaxPoints = 18;
        const float StepDt = 0.08f;
        const float RayPadding = 0.08f;
        const float MarkerOffset = 0.05f;
        const float MarkerScale = 0.18f;

        LineRenderer line;
        Transform marker;
        Material lineMat;
        Material markerMat;
        bool initialized;
        bool visible;

        public void Init()
        {
            if (initialized) return;
            initialized = true;

            Shader shader = RuntimeAssetCache.OptionalShader("Sprites/Default");
            if (shader == null) shader = RuntimeAssetCache.OptionalShader("Universal Render Pipeline/Unlit");
            if (shader == null) shader = RuntimeAssetCache.OptionalShader("Unlit/Color");

            var lineObj = new GameObject("HE-1 Arc Line");
            lineObj.transform.SetParent(transform, false);
            line = lineObj.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = MaxPoints;
            line.startWidth = 0.032f;
            line.endWidth = 0.018f;
            line.numCapVertices = 2;
            line.numCornerVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.startColor = new Color32(118, 224, 212, 195);
            line.endColor = new Color32(255, 204, 92, 155);
            if (shader != null)
            {
                lineMat = new Material(shader) { name = "HE-1 Arc Line" };
                lineMat.color = Color.white;
                line.sharedMaterial = lineMat;
            }
            line.enabled = false;

            var markerObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            markerObj.name = "HE-1 Arc Marker";
            markerObj.transform.SetParent(transform, false);
            var col = markerObj.GetComponent<Collider>();
            if (col != null) Destroy(col);
            markerObj.transform.localScale = new Vector3(MarkerScale, MarkerScale, MarkerScale);
            var renderer = markerObj.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (shader != null)
                {
                    markerMat = new Material(shader) { name = "HE-1 Arc Marker" };
                    markerMat.color = new Color32(255, 204, 88, 220);
                    renderer.sharedMaterial = markerMat;
                }
            }
            marker = markerObj.transform;
            marker.gameObject.SetActive(false);
        }

        public void Hide()
        {
            if (!visible) return;
            visible = false;
            if (line != null) line.enabled = false;
            if (marker != null) marker.gameObject.SetActive(false);
        }

        public void UpdatePreview(bool show, Vector3 start, Vector3 velocity)
        {
            if (!show)
            {
                Hide();
                return;
            }
            if (!initialized) Init();
            if (line == null || marker == null) return;

            visible = true;
            Vector3 pos = start;
            Vector3 vel = velocity;
            Vector3 hitPoint = start;
            Vector3 hitNormal = Vector3.up;
            bool impacted = false;

            line.SetPosition(0, pos);
            int count = 1;

            for (int i = 1; i < MaxPoints; i++)
            {
                vel.y -= Relay.GrenadeGravity * StepDt;
                Vector3 step = vel * StepDt;
                float len = step.magnitude;
                if (len > 0.001f && Physics.Raycast(pos, step / len, out RaycastHit hit, len + RayPadding, 1, QueryTriggerInteraction.Ignore))
                {
                    pos = hit.point + hit.normal * 0.09f;
                    hitPoint = hit.point;
                    hitNormal = hit.normal;
                    impacted = true;
                    vel = Vector3.Reflect(vel, hit.normal) * (hit.normal.y > 0.6f ? 0.42f : 0.52f);
                    line.SetPosition(count++, pos);
                    if (hit.normal.y > 0.6f && vel.sqrMagnitude < 0.6f) break;
                    continue;
                }
                pos += step;
                line.SetPosition(count++, pos);
            }

            line.positionCount = count;
            if (!line.enabled) line.enabled = true;

            Vector3 markPos = (impacted && vel.sqrMagnitude < 0.6f) ? hitPoint + hitNormal * MarkerOffset : pos;
            marker.position = markPos;
            if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
        }

        void OnDestroy()
        {
            if (lineMat != null) { Destroy(lineMat); lineMat = null; }
            if (markerMat != null) { Destroy(markerMat); markerMat = null; }
        }
    }
}
