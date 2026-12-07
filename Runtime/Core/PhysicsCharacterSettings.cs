using UnityEngine;

namespace TARS.Core
{
    [CreateAssetMenu(menuName = "TARS/Core/Character Settings", fileName = "PhysicsCharacterSettings")]
    public class PhysicsCharacterSettings : ScriptableObject
    {
        private const float MinFrequency = 0.1f;
        private const float MinProbeRadius = 0.01f;
        private const float MaxSlopeAngle = 89f;

        [Header("Upright")]
        [Min(MinFrequency)] public float Frequency = 4f;
        [Range(0f, 2f)] public float DampingRatio = 1f;
        [Min(0f)] public float MaxAngularAcceleration = 200f;
        [Range(0f, 1f)] public float AirStrength = 1f;

        [Header("Ride")]
        [Min(0f)] public float RideHeight = 0.3f;
        [Min(MinFrequency)] public float RideFrequency = 5f;
        [Range(0f, 2f)] public float RideDampingRatio = 1f;
        [Min(1f)] public float MaxSupport = 4f;
        [Min(MinProbeRadius)] public float ProbeRadius = 0.2f;
        [Min(0f)] public float ProbeReach = 0.3f;
        [Range(0f, MaxSlopeAngle)] public float MaxSlope = 50f;
        public LayerMask GroundMask = ~0;

        [Header("Rest")]
        public bool AllowRest = true;
        [Min(0f)] public float RestSpeed = 0.05f;
        [Min(0f)] public float RestDelay = 0.5f;
    }
}
