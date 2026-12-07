using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public struct GroundHit
    {
        public Vector3 Point;
        public Vector3 Normal;
        public float Distance;
        public Collider Surface;
        public bool Blocked;
    }

    public abstract class GroundQuery : MonoBehaviour
    {
        public abstract bool Cast(Vector3 origin, Vector3 direction, float radius, float distance, out GroundHit hit);
    }
}
