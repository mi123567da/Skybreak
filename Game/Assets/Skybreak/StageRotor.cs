using UnityEngine;

namespace Skybreak
{
    // Visual mechanisms are isolated from simulation, hit tests and the static navigation map.
    [DisallowMultipleComponent]
    public sealed class StageRotor : MonoBehaviour
    {
        public float rpm;
        Quaternion mount;
        void Awake() => mount = transform.localRotation;
        void Update()
        {
            float degrees = (float)((Time.timeAsDouble * rpm * 6.0) % 360.0);
            transform.localRotation = mount * Quaternion.AngleAxis(degrees, Vector3.up);
        }
    }
}
