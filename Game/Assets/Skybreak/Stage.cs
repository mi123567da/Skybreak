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

        partial void LoadStage(int index)
        {
            var start=Time.realtimeSinceStartup;
            var prefab=Resources.Load<GameObject>("Stages/Stage"+index);
            if(terrain){terrain.SetActive(false);Destroy(terrain);}
            if(prefab){
                terrain=Instantiate(prefab,map,false);
                starts=new Vector3[10];
                for(int n=0;n<starts.Length;n++)starts[n]=terrain.transform.Find("Spawn"+n).position;
            }else{
                terrain=new GameObject("Runtime "+Sectors[index]);
                terrain.transform.SetParent(map,false);
                starts=Arena.Build(terrain.transform,index);
            }
            Physics.SyncTransforms();
            for(int i=0;i<starts.Length;i++){
                var s=starts[i];
                if(Physics.CheckCapsule(s+Vector3.up*.45f,s+Vector3.up*1.52f,.36f,1,QueryTriggerInteraction.Ignore) ||
                    !Physics.Raycast(s+Vector3.up*.18f,Vector3.down,.42f,1)){
                    Debug.LogError($"[STAGE] invalid spawn {i} at {s} in {index}");
                }
            }
            Debug.Log($"[STAGE] id={index} baked={prefab!=null} spawns={starts.Length} setup={(Time.realtimeSinceStartup-start)*1000:F1}ms");
        }
        partial void StageCamera()
        {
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
