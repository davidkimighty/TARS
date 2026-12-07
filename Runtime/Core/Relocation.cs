using UnityEngine;

namespace TARS.Core
{
    public readonly struct Relocation
    {
        public readonly Vector3 FromPosition;
        public readonly Quaternion FromRotation;
        public readonly Vector3 ToPosition;
        public readonly Quaternion ToRotation;

        public Relocation(Vector3 fromPosition, Quaternion fromRotation, Vector3 toPosition, Quaternion toRotation)
        {
            FromPosition = fromPosition;
            FromRotation = fromRotation;
            ToPosition = toPosition;
            ToRotation = toRotation;
        }

        public Quaternion Turn => ToRotation * Quaternion.Inverse(FromRotation);

        public Vector3 Move(Vector3 point)
        {
            return ToPosition + Turn * (point - FromPosition);
        }

        public Quaternion Rotate(Quaternion rotation)
        {
            return Turn * rotation;
        }
    }
}
