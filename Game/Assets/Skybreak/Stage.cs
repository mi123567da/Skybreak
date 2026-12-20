using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Skybreak
{
    public sealed partial class Relay
    {
        GameObject terrain;
        static readonly Vector3[] Eyes={
            new Vector3(17.6f,9.18f,-16),new Vector3(-5.7f,4.25f,-13.55f),
            new Vector3(-17.4f,11.4f,-19.2f),new Vector3(3.2f,3.1f,-17.45f),new Vector3(6,5.6f,-9.4f)};
        static readonly Vector3[] Centers={
            new Vector3(-4,3.55f,-1),new Vector3(-4.82f,6.08f,1.6f),
            new Vector3(-4.1f,4.95f,1.1f),new Vector3(-5.8f,5.2f,-1),new Vector3(-4.3f,5.15f,7.15f)};
        static readonly float[] Views={52,62,49,55,58};
        Coroutine stagePreload;

        void QueueStagePreload(int loaded)
        {
            if (stagePreload != null) StopCoroutine(stagePreload);
            stagePreload = StartCoroutine(PreloadNextStage(loaded));
        }

        IEnumerator PreloadNextStage(int loaded)
        {
            // Let the current frame present the selected map before touching the
            // next prefab. A single adjacent stage keeps the warm cache bounded.
            yield return null;
            int next = (loaded + 1) % StageCount;
            string key = RuntimeAssetCache.StageKey(next);
            yield return RuntimeAssetCache.Preload<GameObject>(key, false, "next-stage preloader");
            if (!RuntimeAssetCache.IsCached<GameObject>(key))
                yield return RuntimeAssetCache.Preload<Texture2D>(RuntimeAssetCache.HullKey(next), true,
                    "next-stage fallback preloader");
            RuntimeAssetCache.LogStats("stage-preload " + next);
            stagePreload = null;
        }

        partial void LoadStage(int index)
        {
            var start=Time.realtimeSinceStartup;
            if (stagePreload != null) StopCoroutine(stagePreload);
            var prefab=RuntimeAssetCache.Optional<GameObject>(RuntimeAssetCache.StageKey(index),
                "stage loader");
            if(terrain){terrain.SetActive(false);Destroy(terrain);}
            if(prefab){
                terrain=Instantiate(prefab,map,false);
                // The clone owns the scene objects now. Do not retain every visited
                // prefab in the managed cache when the player cycles through maps.
                RuntimeAssetCache.Forget<GameObject>(RuntimeAssetCache.StageKey(index));
                starts=new Vector3[10];
                for(int n=0;n<starts.Length;n++)
                {
                    var spawn=terrain.transform.Find("Spawn"+n);
                    if(!spawn) throw new System.InvalidOperationException(
                        $"Stage {index} is missing required Spawn{n} in Resources/{RuntimeAssetCache.StageKey(index)}.");
                    starts[n]=spawn.position;
                }
            }else{
                terrain=new GameObject("Runtime "+Sectors[index]);
                terrain.transform.SetParent(map,false);
                starts=Arena.Build(terrain.transform,index);
            }
            Skyline.SetDaylight(map, index);
            Physics.SyncTransforms();
            for(int i=0;i<starts.Length;i++){
                var s=starts[i];
                if(Physics.CheckCapsule(s+Vector3.up*.45f,s+Vector3.up*1.52f,.36f,1,QueryTriggerInteraction.Ignore) ||
                    !Physics.Raycast(s+Vector3.up*.18f,Vector3.down,.42f,1)){
                    Debug.LogError($"[STAGE] invalid spawn {i} at {s} in {index}");
                }
            }
            Debug.Log($"[STAGE] id={index} baked={prefab!=null} spawns={starts.Length} setup={(Time.realtimeSinceStartup-start)*1000:F1}ms");
            QueueStagePreload(index);
        }
        // Player-only visual regression pass. ScreenCapture samples the facade from eye
        // height, above the parapet and from an oblique close-up. No HUD or extra cameras.
        static readonly Vector3[] DetailTarget={
            new Vector3(12.6f,3.98f,14.44f),new Vector3(14.1f,3.1f,11.1f),
            new Vector3(9.55f,2.63f,-4.02f),new Vector3(5.12f,3.81f,14.36f),
            new Vector3(10.65f,4.78f,5.1f)};
        static readonly Vector3[] DetailEye={
            new Vector3(16.3f,1.6f,10.12f),new Vector3(10,1.6f,6.55f),
            new Vector3(13.36f,1.6f,-8.37f),new Vector3(9.38f,1.6f,10.15f),
            new Vector3(5.25f,1.6f,2.35f)};
        partial void StageCamera()
        {
            if(scenario=="detail"){
                float t=Time.realtimeSinceStartup-boot;
                Vector3 aim=DetailTarget[stage],eye=DetailEye[stage];
                if(t>=1.6f && t<4)eye+=Vector3.up*(stage==4?5.5f:6.3f);
                if(t>=4)eye=Vector3.Lerp(aim,eye,.54f)+Vector3.up*2.45f;
                view.transform.position=eye;view.transform.LookAt(aim);
                view.fieldOfView=t<4 ? 55 : 46;
                return;
            }
            view.transform.position=Eyes[stage];
            view.transform.LookAt(Centers[stage]);
            view.fieldOfView=Views[stage];
        }
        partial void MapShortcut()
        {
            var keyboard=Keyboard.current;
            if(testing || keyboard==null || panel!=Panel.Main && panel!=Panel.Maps)return;
            if(keyboard.mKey.wasPressedThisFrame){panel=panel==Panel.Maps?Panel.Main:Panel.Maps;sound.Cue("click");return;}
            int dir=keyboard.leftArrowKey.wasPressedThisFrame?-1:keyboard.rightArrowKey.wasPressedThisFrame?1:0;
            if(dir!=0){choice=(choice+dir+StageCount)%StageCount;sound.Cue("click");Save();}
            if(panel==Panel.Maps && enter.WasPressedThisFrame())panel=Panel.Main;
        }
    }
}
