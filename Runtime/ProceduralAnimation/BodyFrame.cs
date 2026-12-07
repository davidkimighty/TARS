using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal readonly struct BodyFrame
    {
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly Vector3 Up;

        public BodyFrame(Vector3 position, Quaternion rotation, Vector3 up)
        {
            Position = position;
            Rotation = rotation;
            Up = up;
        }

        public Vector3 ToBodyPoint(Vector3 worldPoint)
        {
            return Quaternion.Inverse(Rotation) * (worldPoint - Position);
        }

        public Vector3 ToBodyDirection(Vector3 worldDirection)
        {
            return Quaternion.Inverse(Rotation) * worldDirection;
        }

        public Vector3 ToWorldPoint(Vector3 bodyPoint)
        {
            return Position + Rotation * bodyPoint;
        }
    }
}
