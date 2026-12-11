using UnityEngine;

namespace TARS.Ropes
{
    [CreateAssetMenu(menuName = "TARS/Rope/Settings", fileName = "RopeSettings")]
    public class RopeSettings : ScriptableObject
    {
        private const float MinRadius = 0.001f;
        private const float MinSpacing = 0.005f;
        private const float MinDensity = 0.001f;
        private const float MaxSpacingRatio = 2f;
        private const int MaxSubsteps = 32;

        [Min(MinRadius)] public float Radius = 0.03f;
        [Min(MinSpacing)] public float Spacing = 0.06f;
        [Min(MinDensity)] public float LinearDensity = 0.5f;
        [Range(1, MaxSubsteps)] public int Substeps = 8;
        [Min(0f)] public float StretchCompliance;
        [Min(0f)] public float BendStiffness;
        [Min(0f)] public float Drag = 0.2f;
        [Range(0f, 2f)] public float Friction = 0.5f;
        public LayerMask CollisionMask = ~0;
        [Min(0f)] public float ContactMargin = 0.01f;
        [Min(0f)] public float BreakForce;
        [Range(0f, 1f)] public float BreakPoint = 0.5f;
        [Min(0f)] public float SleepSpeed = 0.03f;
        [Min(0f)] public float SleepDelay = 0.5f;
        public bool SleepLoadedBodies = true;

        private void OnValidate()
        {
            Spacing = Mathf.Clamp(Spacing, MinSpacing, Mathf.Max(MinSpacing, Radius * MaxSpacingRatio));
        }
    }
}
