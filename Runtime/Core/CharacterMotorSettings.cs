using UnityEngine;

namespace TARS.Core
{
    [CreateAssetMenu(menuName = "TARS/Core/Motor Settings", fileName = "CharacterMotorSettings")]
    public class CharacterMotorSettings : ScriptableObject
    {
        private const float MaxLeanAngle = 45f;
        private const float MinTime = 0.01f;
        private const float MinCrouchHeight = 0.2f;

        [Header("Drive")]
        [Min(0f)] public float MaxSpeed = 5f;
        [Min(0f)] public float Acceleration = 40f;
        [Range(0f, 1f)] public float AirControl = 0.3f;
        [Range(0f, 1f)] public float RunRide = 1f;

        [Header("Steps")]
        [Min(0f)] public float StepHeight = 0.5f;
        [Min(0f)] public float StepReach = 0.15f;
        [Min(0f)] public float StepClearance = 0.03f;

        [Header("Crouch")]
        [Range(MinCrouchHeight, 1f)] public float CrouchHeight = 0.6f;
        [Range(0f, 1f)] public float CrouchSpeed = 0.5f;

        [Header("Facing")]
        public bool FaceMovement = true;
        [Min(0f)] public float TurnSpeed = 720f;

        [Header("Lean")]
        [Min(0f)] public float Lean = 1f;
        [Range(0f, MaxLeanAngle)] public float MaxLean = 15f;
        [Min(MinTime)] public float LeanTime = 0.1f;

        [Header("Jump")]
        [Min(0f)] public float JumpSpeed = 5f;
        [Range(0f, 1f)] public float JumpCrouch = 0.5f;
        [Min(0f)] public float CrouchTime;
        [Min(0f)] public float JumpBuffer = 0.15f;
        [Min(0f)] public float CoyoteTime = 0.1f;
        [Range(0f, 1f)] public float JumpCut = 0.5f;
    }
}
