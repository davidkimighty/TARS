using UnityEngine;

namespace TARS.Core
{
    public struct GroundInfo
    {
        public bool IsWalkable;
        public float Distance;
        public Vector3 Point;
        public Vector3 Normal;
        public Vector3 Velocity;
        public Vector3 AngularVelocity;
        public Collider Collider;
        public Rigidbody Body;

        public bool HasHit => Collider != null;
    }
}
