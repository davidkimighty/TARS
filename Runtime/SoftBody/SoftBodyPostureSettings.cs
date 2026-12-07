using UnityEngine;

namespace TARS.SoftBody
{
    [CreateAssetMenu(menuName = "TARS/Soft Body/Posture Settings", fileName = "SoftBodyPostureSettings")]
    public class SoftBodyPostureSettings : ScriptableObject
    {
        private const float MinFrequency = 0.1f;
        private const float MinHeight = 0.3f;
        private const float MinTime = 0.01f;
        private const int MaxProbes = 16;

        [Header("Posture")]
        [Min(MinFrequency)] public float Frequency = 3f;
        [Range(0f, 2f)] public float DampingRatio = 1.5f;
        [Min(0f)] public float MaxAcceleration = 60f;

        [Header("Getting Up")]
        public bool Reorganize = true;
        [Range(MinHeight, 1f)] public float CrouchHeight = 0.78f;
        [Min(0f)] public float FallError = 0.8f;
        [Min(MinTime)] public float FallTime = 0.4f;
        [Min(MinTime)] public float RiseTime = 1f;
        [Min(0f)] public float CalmSpeed = 1f;
        [Min(0f)] public float RoleBlendTime = 1f;
        [Min(0f)] public float RoleCooldown = 1.5f;
        [Range(0f, 1f)] public float MinRoleGain = 0.25f;
        [Min(0f)] public float ReseatError;

        [Header("Support")]
        [Min(0f)] public float RideHeight;
        [Min(MinFrequency)] public float SupportFrequency = 3f;
        [Range(0f, 2f)] public float SupportDampingRatio = 1f;
        [Min(1f)] public float MaxSupport = 4f;
        [Range(1, MaxProbes)] public int SupportProbes = 6;
        public LayerMask GroundMask = ~0;
    }
}
