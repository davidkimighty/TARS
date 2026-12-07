using UnityEngine;

namespace TARS.Core
{
    public interface ILocomotion
    {
        Vector3 Position { get; }
        Vector3 Velocity { get; }
        Vector3 Up { get; }
        bool IsGrounded { get; }
        float MaxSpeed { get; }

        void Move(Vector3 velocity);
        void Jump();
        void ReleaseJump();
        void Crouch(bool crouch);
    }
}
