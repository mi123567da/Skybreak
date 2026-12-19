using UnityEngine;
using UnityEngine.InputSystem;

namespace Skybreak
{
    public sealed partial class Relay
    {
        GameObject terrain;
        static readonly Vector3[] Eyes={
            new Vector3(17.6f,9.18f,-16),new Vector3(-11.3f,6.6f,-15.8f),
            new Vector3(16,9.2f,-16),new Vector3(8.7f,3.6f,-11.8f),new Vector3(5.5f,5.1f,-7.6f)};
        static readonly Vector3[] Centers={
            new Vector3(-4,3.55f,-1),new Vector3(-5,5.15f,2),
            new Vector3(-5,4,1),new Vector3(-5.6f,4.5f,-1),new Vector3(-5,4.8f,7.4f)};
        static readonly float[] Views={52,52,55,58,56};

        partial void LoadStage(int index)
        {
            var prefab=Resources.Load<GameObject>("Stages/Stage"+index);
            var start=Time.realtimeSinceStartup;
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
