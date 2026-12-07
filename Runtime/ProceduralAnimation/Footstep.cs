using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public readonly struct Footstep
    {
        public readonly int Leg;
        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly Collider Surface;
        public readonly float Speed;

        public Footstep(int leg, Vector3 position, Vector3 normal, Collider surface, float speed)
        {
            Leg = leg;
            Position = position;
            Normal = normal;
            Surface = surface;
            Speed = speed;
        }
    }
}
