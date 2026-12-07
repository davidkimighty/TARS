using System;
using UnityEngine;

namespace TARS.Limbs
{
    [Serializable]
    public class LimbMeshShape
    {
        private const int MinSides = 3;
        private const int MaxSides = 64;
        private const int MaxRings = 32;
        private const float MinRadius = 0.001f;

        [SerializeField, Min(MinRadius)] private float _radius = 0.05f;
        [SerializeField, Min(MinRadius)] private float _tipRadius = 0.065f;
        [SerializeField, Min(0f)] private float _tipBlend = 0.02f;
        [SerializeField, Range(MinSides, MaxSides)] private int _sides = 16;
        [SerializeField, Range(1, MaxRings)] private int _ringsPerBone = 6;
        [SerializeField, Range(1, MaxRings)] private int _capRings = 6;
        [SerializeField, Range(0f, 1f)] private float _weightBlend = 0.3f;

        public float Radius => _radius;
        public float TipRadius => _tipRadius;
        public float TipBlend => _tipBlend;
        public int Sides => _sides;
        public int RingsPerBone => _ringsPerBone;
        public int CapRings => _capRings;
        public float WeightBlend => _weightBlend;
    }
}
