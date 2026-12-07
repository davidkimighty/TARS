using UnityEngine;

namespace TARS.Core
{
    public readonly struct GravityFrame
    {
        private const float MinStrength = 1e-3f;

        public readonly Vector3 Gravity;
        public readonly Vector3 Up;
        public readonly float Strength;

        private GravityFrame(Vector3 gravity, Vector3 up, float strength)
        {
            Gravity = gravity;
            Up = up;
            Strength = strength;
        }

        public static GravityFrame World => From(Physics.gravity, Vector3.up);
        public bool IsWeightless => Strength < MinStrength;

        public static GravityFrame From(Vector3 gravity, Vector3 fallbackUp)
        {
            float strength = gravity.magnitude;
            return new GravityFrame(gravity, strength >= MinStrength ? gravity / -strength : fallbackUp, strength);
        }
    }
}
