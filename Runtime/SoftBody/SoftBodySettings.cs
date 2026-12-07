using UnityEngine;

namespace TARS.SoftBody
{
    [CreateAssetMenu(menuName = "TARS/Soft Body/Settings", fileName = "SoftBodySettings")]
    public class SoftBodySettings : ScriptableObject
    {
        private const float MinMass = 0.01f;
        private const float MinFrequency = 0.1f;
        private const int MaxIterations = 32;
        private const int MaxContactIterations = 255;

        [Min(MinMass)] public float Mass = 26f;
        [Min(MinFrequency)] public float Frequency = 4f;
        [Range(0f, 2f)] public float DampingRatio = 1f;
        [Min(0f)] public float AngularDamping = 4f;
        [Min(0f)] public float AirAngularDamping;
        [Min(0f)] public float Stiffening = 10f;
        [Range(0f, 1f)] public float MinVolume = 0.5f;
        [Min(0f)] public float SleepSpeed = 0.03f;
        [Min(0f)] public float SleepDelay = 0.5f;
        [Range(1, MaxIterations)] public int Iterations = 8;
        [Range(1, MaxContactIterations)] public int ContactIterations = 12;
        [Range(1, MaxContactIterations)] public int ContactVelocityIterations = 4;
        public PhysicsMaterial Surface;
    }
}
