using UnityEngine;

namespace TARS.SoftBody
{
    [CreateAssetMenu(menuName = "TARS/Soft Body/Motor Settings", fileName = "SoftBodyMotorSettings")]
    public class SoftBodyMotorSettings : ScriptableObject
    {
        private const float MinShape = 0.2f;
        private const float MaxLeanAngle = 60f;
        private const float MinTime = 0.01f;

        [Header("Drive")]
        [Min(0f)] public float MaxSpeed = 3f;
        [Min(0f)] public float Acceleration = 10f;
        [Range(0f, 1f)] public float AirControl = 0.2f;
        [Range(-1f, 1f)] public float TopBias;
        [Min(0f)] public float Climb = 1f;
        [Min(0f)] public float ClimbSpeed = 1.5f;
        [Min(0f)] public float StepHeight = 0.35f;

        [Header("Crouch")]
        [Range(MinShape, 1f)] public float CrouchHeight = 0.6f;
        [Range(0f, 1f)] public float CrouchSpeed = 0.5f;

        [Header("Lean")]
        [Min(0f)] public float Lean = 1f;
        [Range(0f, MaxLeanAngle)] public float MaxLean = 20f;
        [Min(MinTime)] public float LeanTime = 0.15f;

        [Header("Clearance")]
        [Range(MinShape, 1f)] public float MinHeight = 0.4f;
        [Range(MinShape, 1f)] public float MinSqueeze = 0.25f;
        [Min(0f)] public float ShapeRate = 1.5f;
        [Min(0f)] public float Recovery = 1f;
        [Min(0f)] public float Centering = 2f;

        [Header("Jump")]
        [Min(0f)] public float JumpSpeed = 5f;
        [Range(MinShape, 1f)] public float JumpCrouch = 0.7f;
        [Min(MinTime)] public float CrouchTime = 0.15f;
        [Min(0f)] public float JumpBuffer = 0.15f;
        [Min(0f)] public float CoyoteTime = 0.1f;
        [Range(0f, 1f)] public float JumpCut = 0.5f;
    }
}
