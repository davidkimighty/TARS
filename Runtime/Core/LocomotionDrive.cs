using UnityEngine;

namespace TARS.Core
{
    public static class LocomotionDrive
    {
        private const float MinLengthSqr = 1e-4f;

        public static Vector3 Ground(Vector3 velocity, Vector3 desired, float maxChange)
        {
            return Vector3.ClampMagnitude(desired - velocity, maxChange);
        }

        public static Vector3 Air(Vector3 velocity, Vector3 desired, float maxChange, Vector3 steepNormal, Vector3 up)
        {
            if (desired.sqrMagnitude < MinLengthSqr) return Vector3.zero;
            Vector3 direction = desired.normalized;
            float along = Vector3.Dot(velocity, direction);
            if (along > desired.magnitude)
                desired = direction * along;
            Vector3 change = Vector3.ClampMagnitude(desired - velocity, maxChange);
            Vector3 downhill = Vector3.ProjectOnPlane(steepNormal, up);
            if (downhill.sqrMagnitude < MinLengthSqr) return change;
            downhill.Normalize();
            float uphill = -Vector3.Dot(change, downhill);
            return uphill > 0f ? change + downhill * uphill : change;
        }
    }
}
