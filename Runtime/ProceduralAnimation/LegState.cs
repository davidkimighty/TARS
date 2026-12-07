using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public struct LegState
    {
        internal float PhaseOffset;
        public float DutyFactor;
        internal float PreviousLegPhase;
        public float HipHeight;
        public float ChainLength;
        public float MaxReach;
        public Vector3 RestHipLocal;
        public Vector3 RestUpperLocal;
        public Vector3 RestFootLocal;
        internal Vector3 RestForwardLocal;
        internal Vector3 ProbeOrigin;
        public Vector3 FootPosition;
        public Quaternion FootRotation;
        internal bool ReachExhausted;
        internal bool Overstretched;
        internal float StanceTime;
        internal Vector3 AnklePosition;
        public Vector3 SupportAnkle;
        public Collider Surface;
        public Rigidbody GroundBody;
        internal Transform Ground;
        internal Vector3 GroundPosition;
        internal Quaternion GroundRotation;
        internal Vector3 LiftOffPosition;
        internal Vector3 LiftOffAnklePosition;
        internal Quaternion LiftOffRotation;
        internal Vector3 LiftOffAnkleOffset;
        internal float SwingClearance;
        internal float ClearanceGoal;
        internal Vector3 ClearanceTarget;
        internal Quaternion RestAnkle;
        internal Vector3 LandingAnklePosition;
        internal Vector3 TuckUpperLocal;
        internal Vector3 TuckFootLocal;
        internal Vector3 Placement;
        internal Vector3 PlacementVelocity;
        internal Vector3 FreeLocal;
        internal Vector3 FreeVelocity;
        internal Vector3 FootholdOffset;
        internal Vector3 TargetPosition;
        internal Quaternion TargetRotation;
        internal bool TargetOnGround;
        internal bool TargetInReach;
        internal Collider TargetSurface;
        public bool OnGround;
        internal float SwingStartPhase;
        public float SwingProgress;
        internal float SwingDuration;
        public bool IsSwinging;
        public bool IsFree;
        internal bool WasInSwingWindow;

        public readonly float StanceProgress => PreviousLegPhase / DutyFactor;

        public readonly float ReachHeight(Vector3 ankleBodyPoint, Vector3 upperBodyPoint)
        {
            float horizontalSqr = (ankleBodyPoint.x - upperBodyPoint.x) * (ankleBodyPoint.x - upperBodyPoint.x) + (ankleBodyPoint.z - upperBodyPoint.z) * (ankleBodyPoint.z - upperBodyPoint.z);
            return ankleBodyPoint.y + Mathf.Sqrt(Mathf.Max(MaxReach * MaxReach - horizontalSqr, 0f)) - upperBodyPoint.y;
        }
    }
}
